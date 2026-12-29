using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Interfaces;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

/// <summary>
/// Indicadores de producción (T-798 2.10, etapa 5). Arma, por cada turno de producción, sus tramos con el objetivo
/// prorrateado (snapshot), el real (<see cref="ProduccionOficialReglas.RealParaIndicadores"/>; parcial al vuelo si el
/// tramo está abierto) y la velocidad, y los agrega sumando (nunca promediando %) con
/// <see cref="IndicadoresProduccionCalculador"/>. Los minutos de parada son los de las detenciones que cuentan
/// (<see cref="DetencionIndicadores"/>) y los programados, los del turno (<see cref="MinutosProgramadosTurnos"/>).
/// <para>Decisiones (no estaban especificadas):</para>
/// <list type="bullet">
/// <item>El % de un grupo se calcula sólo con los tramos que tienen objetivo y real; los que tienen objetivo sin real se
/// informan en TramosSinDatos (el objetivo total igual los suma).</item>
/// <item>Si los tramos de un turno suman más minutos que los programados (turno cortado por excepción, cierre tarde),
/// el objetivo se prorratea sobre los programados. Fuera de programación (0) se usa la duración del tramo.</item>
/// <item>T-805 · El objetivo sale de <see cref="ObjetivoTurnoReglas"/> (una sola regla para todas las pantallas): los minutos
/// del turno sin producto van al tramo más cercano, y el objetivo "a la hora" de un turno abierto es la misma repartición
/// cortada en "ahora" (un solo "ahora" por respuesta). <c>Objetivo</c> es el de a la hora (abierto) o el del turno
/// (cerrado); <c>ObjetivoTurno</c>, siempre el del turno completo.</item>
/// <item>Al agrupar o filtrar por producto no se informan paradas ni indisponibilidad (son del turno, no del tramo).</item>
/// <item>T-803 · Microcortes (paradas de cámara que no llegaron al umbral de detención, <see cref="DetencionCamaraReglas.SuperaUmbral(ParadaCamara)"/>,
/// por su <c>TurnoProduccionId</c>): por turno, día, línea y en el total, todos los del turno; al agrupar o filtrar por
/// producto, los que EMPEZARON dentro de un tramo de ese producto (las paradas tienen hora, a diferencia de las
/// detenciones); "Sin producto (a completar)" lleva los de los turnos sin tramos. Null (no 0) si ninguna línea de la fila
/// tiene cámara de conteo. Turno automático (D.14): la clasificación es por la duración total de la parada; la que cruza el
/// cambio de turno reparte sus segundos entre los dos turnos y cuenta 1 sólo en el turno donde empezó.</item>
/// <item>T-1143 (punto 4 / N5) · Producción por LISTA de magnitudes: las de las cámaras oficiales de la línea (Activo +
/// Habilitada + Cuenta + CuentaProduccionOficial), igual para todas (sin cámara oficial de mangas, MANGAS no aparece). El
/// objetivo es sólo de MANGAS y BOLSONES (<see cref="IndicadoresProduccionCalculador.ObjetivoTurnoMagnitud"/>). Una fila
/// que junta varias líneas suma cada magnitud sólo con los turnos de las líneas que la tienen. La eficiencia sigue siendo
/// de MANGAS: sin cámara oficial de mangas, SIN_DATOS con SinCamaraOficial.</item>
/// <item>T-1143 (P4) · La producción se ve aunque no haya operador ni producto: el real del turno son TODOS los minutos de la
/// cámara oficial dentro de la ventana del turno. Los minutos fuera de los tramos de producto van al tramo más cercano con la
/// regla del objetivo (<see cref="ObjetivoTurnoReglas.VentanasEfectivas"/>; tramo abierto: parcial de su ventana; cerrado:
/// la fila oficial, que se grabó con la misma ventana, más el hueco del final de un turno abierto como parcial). Un turno
/// SIN tramos muestra lo que contó cada cámara oficial, sin objetivo y marcado "sin producto"
/// (<see cref="EstadoRealProduccion.SinProducto"/>, <c>SinProducto</c>/<c>RealSinProducto</c> en la comparación); la
/// eficiencia queda SIN_DATOS con SinProducto.</item>
/// </list>
/// </summary>
public class IndicadoresService : IIndicadoresService
{
    /// <summary>Período máximo de una consulta de presupuesto vs. real (días).</summary>
    public const int DiasMaximos = 366;

    /// <summary>
    /// T-1143 (N6d) · Tope de turnos por impresión ("Imprimir PDF"): 42 = dos semanas de una línea (14 días × 3 turnos) o
    /// el día de ayer de hasta 14 líneas. Cada turno es al menos una hoja: más de ~40 hojas por vez hacen lento el diálogo
    /// de impresión del navegador en las PC de planta y el cálculo (todos los turnos de una vez) crece con el período.
    /// Si el filtro tiene más, se imprimen los primeros 42 en el orden de la grilla y la pantalla avisa.
    /// </summary>
    public const int TopeTurnosImpresion = 42;

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeZoneInfo _zonaPlanta;
    private readonly Func<DateTimeOffset> _ahora;

    public IndicadoresService(IUnitOfWork unitOfWork, TimeZoneInfo zonaPlanta)
        : this(unitOfWork, zonaPlanta, () => DateTimeOffset.UtcNow)
    {
    }

    /// <summary>Con reloj inyectable, para los tests.</summary>
    public IndicadoresService(IUnitOfWork unitOfWork, TimeZoneInfo zonaPlanta, Func<DateTimeOffset> ahora)
    {
        _unitOfWork = unitOfWork;
        _zonaPlanta = zonaPlanta;
        _ahora = ahora;
    }

    // ===================== Modelo de cálculo =====================

    /// <summary>Objetivo = a la hora (turno abierto) o del turno (cerrado); ObjetivoTurno = del turno completo (T-805).</summary>
    private sealed record MagnitudCalculada(string Magnitud, decimal? Objetivo, decimal? ObjetivoTurno, RealProduccion Real, ProduccionTurno? Vigente, bool TieneCamara);

    private sealed record TramoCalculado(
        TurnoProduccionProducto Tramo, bool Abierto, decimal MinutosTramo, decimal MinutosObjetivo, decimal MinutosObjetivoTurno,
        IReadOnlyDictionary<string, MagnitudCalculada> Magnitudes, VelocidadTramo? Velocidad, DateTimeOffset Fin)
    {
        public bool Contiene(DateTimeOffset momento) => momento >= Tramo.Desde && momento < Fin;
    }

    /// <summary>Microcortes: inicio y duración de cada parada de cámara del turno que no llegó al umbral.</summary>
    /// <summary>T-1143 (punto 4): <c>Magnitudes</c> = las de las cámaras oficiales de la línea, en orden.</summary>
    /// <summary>T-1143 (P4): <c>SinProducto</c> = real por magnitud de un turno SIN tramos (conteo de la cámara en su ventana).</summary>
    private sealed record TurnoCalculado(
        TurnoProduccion Turno, int MinutosProgramados, int MinutosParada, IReadOnlyList<TramoCalculado> Tramos,
        bool ConCamara, IReadOnlyList<ParadaEnTurno> Microcortes, IReadOnlyList<string> Magnitudes,
        IReadOnlyDictionary<string, RealProduccion> SinProducto);

    private async Task<List<TurnoCalculado>> CalcularAsync(IReadOnlyList<TurnoProduccion> turnos, DateTimeOffset ahora, CancellationToken cancellationToken,
        ParcialesConteo? parciales = null)
    {
        if (turnos.Count == 0)
            return [];
        var lineas = turnos.Select(t => t.LineaId).ToHashSet();
        var camaras = (await _unitOfWork.Camaras.GetOficialesAsync(cancellationToken))
            .Where(c => lineas.Contains(c.LineaId) && c.Magnitud != null)
            .GroupBy(c => (c.LineaId, c.Magnitud!))
            .ToDictionary(g => g.Key, g => g.First());
        // T-1143 (punto 4): las magnitudes de cada línea son las de sus cámaras oficiales (la misma regla para todas).
        var magnitudesPorLinea = lineas.ToDictionary(l => l, l => IndicadoresProduccionCalculador.MagnitudesVisibles(
            camaras.Keys.Where(k => k.LineaId == l).Select(k => k.Item2)));

        // T-1143 (P4): los minutos de TODA la ventana de cada turno (con o sin producto), no sólo los de los tramos.
        var ventanas = turnos.ToDictionary(t => t.TurnoProduccionId, t => (
            EnVivo: ProduccionOficialReglas.VentanasDelTurno(t, ahora, oficial: false),
            Oficial: ProduccionOficialReglas.VentanasDelTurno(t, ahora, oficial: true),
            Desde: ProduccionOficialReglas.InicioVentanaTurno(t.InicioProgramado, t.InicioReal),
            Hasta: ProduccionOficialReglas.FinVentanaTurno(t.FinProgramado, t.FinReal, t.EstaAbierto, ahora)));
        IReadOnlyList<MinutoConteo> minutos = [];
        if (camaras.Count > 0)
        {
            var desde = ventanas.Values.Min(v => v.EnVivo.Select(x => x.Ventana.Desde).Append(v.Desde).Min());
            var hasta = ventanas.Values.Max(v => v.EnVivo.Select(x => x.Ventana.Hasta).Append(v.Hasta).Max());
            if (hasta > desde)
                minutos = await _unitOfWork.ConteosCamaraMinuto.GetMinutosAsync(camaras.Values.Select(c => c.CamaraId).ToList(), desde, hasta, cancellationToken);
        }
        // T-1218: la CANTIDAD de un turno abierto (sólo el tablero) suma el conteo provisional de lo que todavía no está en la
        // base. La velocidad (minutosPorCamara, T-1115) sigue con los minutos cerrados.
        var minutosCantidad = parciales != null && turnos.Count == 1 && turnos[0].EstaAbierto && camaras.Count > 0
            ? parciales.Completar(minutos, camaras.Values.Select(c => c.CamaraId),
                ventanas.Values.Min(v => v.EnVivo.Select(x => x.Ventana.Desde).Append(v.Desde).Min()), ahora.AddMinutes(1))
            : minutos;
        var paradas = await _unitOfWork.Detenciones.GetMinutosQueCuentanPorTurnoAsync(turnos.Select(t => t.TurnoProduccionId).ToList(), cancellationToken);
        var programados = await MinutosProgramadosTurnos.CalcularAsync(_unitOfWork, turnos, cancellationToken);
        var lineasConCamara = (await _unitOfWork.Camaras.GetListadoAsync(null, incluirInactivas: true, cancellationToken))
            .Where(c => c.LaAnalizaElServicio).Select(c => c.LineaId).ToHashSet();
        // T-1253: no son microcorte las de rodillo girando en una línea "solo rodillo" (DetencionSoloRodilloReglas.EsMicrocorte).
        // Turno automático (D.14): microcorte = parada cuya duración TOTAL no llegó al umbral. Cada turno se queda con sus
        // segundos (la que cruza el cambio de turno se reparte) y la cantidad cuenta 1 en el turno donde empezó.
        var propias = (await _unitOfWork.ParadasCamara.GetPorTurnosAsync(turnos.Select(t => t.TurnoProduccionId).ToList(), cancellationToken))
            .Where(DetencionSoloRodilloReglas.EsMicrocorte)
            .ToList();
        var cruzan = (await _unitOfWork.ParadasCamara.GetRangoAsync(
                turnos.Min(t => t.InicioProgramado).AddSeconds(-DetencionCamaraReglas.SegundosUmbralMaximo),
                turnos.Max(t => t.InicioProgramado), null, cancellationToken))
            .Where(DetencionSoloRodilloReglas.EsMicrocorte)
            .ToList();
        var microcortes = turnos.ToDictionary(t => t.TurnoProduccionId, t => ParadasTurnoReglas.DelTurno(
            t.TurnoProduccionId, t.InicioProgramado, t.FinProgramado,
            propias.Where(p => p.TurnoProduccionId == t.TurnoProduccionId)
                .Concat(cruzan.Where(p => p.Camara.LineaId == t.LineaId && p.TurnoProduccionId != t.TurnoProduccionId))
                .Select(p => (p.TurnoProduccionId, p.FechaHoraInicio, p.FechaHoraFin, p.DuracionSegundos))));

        // T-1115: minutos de cada cámara ordenados, para cortar los del turno sin recorrer todo el período por turno.
        var minutosPorCamara = minutos.GroupBy(m => m.CamaraId).ToDictionary(g => g.Key, g => g.OrderBy(m => m.Minuto).ToArray());

        var resultado = new List<TurnoCalculado>();
        foreach (var tp in turnos)
        {
            var minutosProgramados = programados.GetValueOrDefault(tp.TurnoProduccionId);
            var ventana = ventanas[tp.TurnoProduccionId];
            var vivos = ventana.EnVivo.Select(x => x.Tramo).ToList();
            var duraciones = vivos.Select(p => ProduccionOficialReglas.MinutosTramo(p.Desde, FinTramo(tp, p, ahora))).ToList();
            // T-1115: la velocidad del turno, por minuto de corrida (T-779 hija; antes rangos de 3 min) (una sola regla con el tablero); cada tramo se
            // queda con sus rangos (el cambio de producto corta el rango). T-1143 (P4): sobre las ventanas efectivas.
            var camaraVelocidad = camaras.GetValueOrDefault((tp.LineaId, MagnitudProduccion.Mangas));
            var velocidadTurno = camaraVelocidad == null || vivos.Count == 0
                ? VelocidadCorrida.Vacia
                : VelocidadDelTurno(tp, minutosPorCamara.GetValueOrDefault(camaraVelocidad.CamaraId) ?? [], camaraVelocidad.CamaraId, ahora);
            // T-805: una sola regla de objetivo (huecos sin producto al tramo más cercano, sobre los minutos programados);
            // a la hora = la misma repartición cortada en "ahora" (turno abierto).
            var reparticion = Reparticion(tp, vivos, minutosProgramados, ahora);
            DateTimeOffset? corte = tp.EstaAbierto ? ahora : null;

            var tramos = new List<TramoCalculado>();
            for (var i = 0; i < vivos.Count; i++)
            {
                var tramo = vivos[i];
                var abierto = tramo.Hasta == null;
                var fin = FinTramo(tp, tramo, ahora);
                var magnitudes = new Dictionary<string, MagnitudCalculada>();
                foreach (var magnitud in magnitudesPorLinea[tp.LineaId])
                {
                    // T-1143 (punto 4): MANGAS y BOLSONES con su objetivo; cualquier otra, sin (antes tomaba el de bolsones).
                    var objetivoTurno = IndicadoresProduccionCalculador.ObjetivoTurnoMagnitud(magnitud, tramo.MangasObjetivoTurno, tramo.BolsonesObjetivoTurno);
                    var objetivo = IndicadoresProduccionCalculador.ObjetivoTramo(objetivoTurno, tramo.MinutosTurnoReferencia, reparticion.MinutosHasta(i, corte));
                    var objetivoDelTurno = IndicadoresProduccionCalculador.ObjetivoTramo(objetivoTurno, tramo.MinutosTurnoReferencia, reparticion.MinutosTurno(i));
                    var camara = camaras.GetValueOrDefault((tp.LineaId, magnitud));
                    ProduccionTurno? vigente = null;
                    RealProduccion real;
                    if (abierto)
                    {
                        if (camara == null)
                        {
                            real = RealProduccion.SinDatos;
                        }
                        else
                        {
                            // T-1143 (P4): la ventana efectiva (con los minutos sin producto que le tocan).
                            var (cantidad, conDatos) = ProduccionOficialReglas.ConteoDelTramo(minutosCantidad, camara.CamaraId, ventana.EnVivo[i].Ventana);
                            real = ProduccionOficialReglas.Parcial(cantidad, conDatos);
                        }
                    }
                    else
                    {
                        vigente = ProduccionOficialReglas.Vigente(tramo.Producciones, magnitud);
                        real = ProduccionOficialReglas.RealParaIndicadores(vigente);
                        // T-1143 (P4): turno abierto con el último tramo ya cerrado: el hueco del final (todavía sin fila
                        // oficial, se adjudica al cerrar el turno) se suma como parcial.
                        if (camara != null)
                            real = SumarExtension(real, minutosCantidad, camara.CamaraId, ventana.EnVivo[i].Ventana, ventana.Oficial[i].Ventana);
                    }
                    magnitudes[magnitud] = new MagnitudCalculada(magnitud, objetivo, objetivoDelTurno, real, vigente, camara != null);
                }

                VelocidadTramo? velocidad = null;
                if (camaraVelocidad != null)
                {
                    var (mangasCorrida, minutosCorrida) = velocidadTurno.DelTramo(i);
                    velocidad = new VelocidadTramo(mangasCorrida, minutosCorrida, tramo.MetrosPorManga);
                }
                tramos.Add(new TramoCalculado(tramo, abierto, duraciones[i], reparticion.MinutosHasta(i, corte), reparticion.MinutosTurno(i), magnitudes, velocidad, fin));
            }
            // T-1143 (P4): turno SIN tramos: lo que contó cada cámara oficial en la ventana del turno (sin objetivo, no oficial).
            var sinProducto = new Dictionary<string, RealProduccion>();
            if (vivos.Count == 0)
            {
                foreach (var magnitud in magnitudesPorLinea[tp.LineaId])
                {
                    var camara = camaras.GetValueOrDefault((tp.LineaId, magnitud));
                    if (camara == null)
                        continue;
                    var (cantidad, conDatos) = ProduccionOficialReglas.ConteoDelTramo(minutosCantidad, camara.CamaraId, ventana.Desde, ventana.Hasta);
                    sinProducto[magnitud] = ProduccionOficialReglas.RealSinProducto(cantidad, conDatos);
                }
            }
            resultado.Add(new TurnoCalculado(tp, minutosProgramados, paradas.GetValueOrDefault(tp.TurnoProduccionId), tramos,
                lineasConCamara.Contains(tp.LineaId), microcortes.GetValueOrDefault(tp.TurnoProduccionId) ?? [], magnitudesPorLinea[tp.LineaId],
                sinProducto));
        }
        return resultado;
    }

    /// <summary>
    /// T-1143 (P4): real de un tramo cerrado + lo que la ventana en vivo tiene de más sobre la oficial (el hueco del final
    /// de un turno abierto), como parcial. Sin minutos extra, el real tal cual.
    /// </summary>
    private static RealProduccion SumarExtension(RealProduccion real, IReadOnlyList<MinutoConteo> minutos, int camaraId,
        TramoParaObjetivo enVivo, TramoParaObjetivo oficial)
    {
        var (antes, conDatosAntes) = enVivo.Desde < oficial.Desde
            ? ProduccionOficialReglas.ConteoDelTramo(minutos, camaraId, enVivo.Desde, oficial.Desde) : (0m, 0);
        var (despues, conDatosDespues) = enVivo.Hasta > oficial.Hasta
            ? ProduccionOficialReglas.ConteoDelTramo(minutos, camaraId, oficial.Hasta, enVivo.Hasta) : (0m, 0);
        if (conDatosAntes + conDatosDespues == 0)
            return real;
        return new RealProduccion((real.Cantidad ?? 0m) + antes + despues, EstadoRealProduccion.Parcial, true);
    }

    /// <summary>
    /// T-1115 · Velocidad del turno (<see cref="VelocidadCorridaReglas"/>) con sus tramos vivos ordenados: la misma llamada que
    /// arma el gráfico del tablero. <paramref name="ordenados"/>: minutos de la cámara de mangas ordenados por minuto.
    /// </summary>
    public static VelocidadCorrida VelocidadDelTurno(
        TurnoProduccion tp, IReadOnlyList<MinutoConteo> ordenados, int camaraId, DateTimeOffset ahora)
    {
        // T-1143 (P4): cada tramo con su ventana efectiva (los minutos sin producto van al tramo más cercano); los índices
        // de los rangos son los de ProduccionOficialReglas.VentanasDelTurno (los tramos vivos en orden).
        var ventanas = ProduccionOficialReglas.VentanasDelTurno(tp, ahora, oficial: false);
        if (ventanas.Count == 0)
            return VelocidadCorrida.Vacia;
        var tramos = ventanas.Select(x => new TramoMetraje(x.Ventana.Desde, x.Ventana.Hasta, x.Tramo.MetrosPorManga)).ToList();
        return Calcular(ordenados, camaraId, tramos);
    }

    /// <summary>
    /// T-1143 (P4) · Turno SIN producto: no hay metros por manga, así que la "velocidad" es de MANGAS por minuto de corrida
    /// (la misma regla T-1115 con factor 1, sobre la ventana del turno). Sólo la usa el gráfico del tablero, con su unidad;
    /// las columnas m/min (Presupuesto vs. real, detalle, Excel, PDF) quedan sin dato ("sin producto").
    /// </summary>
    public static VelocidadCorrida VelocidadSinProducto(TurnoProduccion tp, IReadOnlyList<MinutoConteo> ordenados, int camaraId, DateTimeOffset ahora)
    {
        var desde = ProduccionOficialReglas.InicioVentanaTurno(tp.InicioProgramado, tp.InicioReal);
        var hasta = ProduccionOficialReglas.FinVentanaTurno(tp.FinProgramado, tp.FinReal, tp.EstaAbierto, ahora);
        return hasta <= desde ? VelocidadCorrida.Vacia : Calcular(ordenados, camaraId, [new TramoMetraje(desde, hasta, 1m)]);
    }

    private static VelocidadCorrida Calcular(IReadOnlyList<MinutoConteo> ordenados, int camaraId, IReadOnlyList<TramoMetraje> tramos)
    {
        var desde = tramos.Min(t => t.Desde);
        var hasta = tramos.Max(t => t.Hasta);
        return VelocidadCorridaReglas.Calcular(Cortar(ordenados, TableroIndicadoresReglas.Minuto(desde), hasta), camaraId, tramos, desde, hasta);
    }

    /// <summary>Los minutos de [desde, hasta) de una lista ordenada por minuto (búsqueda binaria del primero).</summary>
    private static IEnumerable<MinutoConteo> Cortar(IReadOnlyList<MinutoConteo> ordenados, DateTimeOffset desde, DateTimeOffset hasta)
    {
        int lo = 0, hi = ordenados.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (ordenados[mid].Minuto < desde) lo = mid + 1; else hi = mid;
        }
        for (var i = lo; i < ordenados.Count && ordenados[i].Minuto < hasta; i++)
            yield return ordenados[i];
    }

    /// <summary>
    /// T-805 · Repartición de los minutos del turno entre sus tramos vivos (<see cref="ObjetivoTurnoReglas"/>): la usan los
    /// indicadores y el objetivo por hora del tablero, con los mismos datos de entrada.
    /// </summary>
    public static ReparticionObjetivo Reparticion(TurnoProduccion tp, IReadOnlyList<TurnoProduccionProducto> vivosOrdenados, int minutosProgramados, DateTimeOffset ahora) =>
        ObjetivoTurnoReglas.Repartir(
            vivosOrdenados.Select(p => new TramoParaObjetivo(p.Desde, ObjetivoTurnoReglas.FinTramo(p.Desde, p.Hasta, tp.FinReal, tp.FinProgramado, ahora))).ToList(),
            tp.InicioProgramado, tp.FinProgramado, minutosProgramados);

    /// <summary>Fin del tramo para el cálculo: su Hasta; abierto, ahora (o el fin real del turno si ya cerró).</summary>
    private static DateTimeOffset FinTramo(TurnoProduccion tp, TurnoProduccionProducto tramo, DateTimeOffset ahora) =>
        ProduccionOficialReglas.FinTramo(tp, tramo, ahora);

    private static ComparacionProduccionDto Dto(string magnitud, ComparacionProduccion c, decimal? objetivoTurno) => new()
    {
        Magnitud = magnitud,
        Objetivo = c.Objetivo,
        ObjetivoTurno = objetivoTurno,
        Real = c.Real,
        Porcentaje = c.Porcentaje,
        Estado = c.Estado,
        Provisorio = c.Provisorio,
        TramosSinDatos = c.TramosSinDatos,
        TramosSinObjetivo = c.TramosSinObjetivo
    };

    /// <summary>
    /// Real vs. objetivo de una magnitud sobre los tramos elegidos de los turnos. Un turno sin tramos ("a completar")
    /// entra como un ítem sin objetivo, salvo que se pida sólo un producto.
    /// </summary>
    private static ComparacionProduccion Comparar(
        IEnumerable<TurnoCalculado> turnos, string magnitud, Func<TramoCalculado, bool> tramoIncluido, bool incluirSinTramos)
    {
        var items = new List<(decimal? Objetivo, RealProduccion Real)>();
        foreach (var t in turnos)
        {
            if (t.Tramos.Count == 0)
            {
                // T-1143 (P4): el turno sin producto suma su conteo de cámara al real (sin objetivo).
                if (incluirSinTramos)
                    items.Add((null, t.SinProducto.GetValueOrDefault(magnitud) ?? RealProduccion.SinDatos));
                continue;
            }
            items.AddRange(t.Tramos.Where(tramoIncluido).Select(x => (x.Magnitudes[magnitud].Objetivo, x.Magnitudes[magnitud].Real)));
        }
        return IndicadoresProduccionCalculador.Comparar(items);
    }

    /// <summary>T-805 · Σ objetivo del TURNO COMPLETO de la magnitud sobre los tramos elegidos (null si ninguno tiene).</summary>
    private static decimal? ObjetivoTurno(IEnumerable<TurnoCalculado> turnos, string magnitud, Func<TramoCalculado, bool> tramoIncluido)
    {
        var objetivos = turnos.SelectMany(t => t.Tramos.Where(tramoIncluido))
            .Select(x => x.Magnitudes[magnitud].ObjetivoTurno).Where(o => o != null).ToList();
        return objetivos.Count == 0 ? null : Math.Round(objetivos.Sum(o => o!.Value), 1, MidpointRounding.AwayFromZero);
    }

    private static ComparacionProduccionDto Comparacion(
        IReadOnlyCollection<TurnoCalculado> turnos, string magnitud, Func<TramoCalculado, bool> tramoIncluido, bool incluirSinTramos)
    {
        var dto = Dto(magnitud, Comparar(turnos, magnitud, tramoIncluido, incluirSinTramos), ObjetivoTurno(turnos, magnitud, tramoIncluido));
        // T-1143 (P4): cuánto del real es de turnos sin producto (conteo de cámara, sin objetivo, no oficial).
        var sinTramos = incluirSinTramos ? turnos.Where(t => t.Tramos.Count == 0).ToList() : [];
        var reales = sinTramos.Select(t => t.SinProducto.GetValueOrDefault(magnitud)).Where(r => r?.TieneDato == true).ToList();
        dto.RealSinProducto = reales.Count == 0 ? null : reales.Sum(r => r!.Cantidad!.Value);
        dto.SinProducto = turnos.Count > 0 && sinTramos.Count == turnos.Count;
        return dto;
    }

    /// <summary>
    /// T-1143 (P4): eficiencia de un grupo sin ningún producto: SIN_DATOS ("sin producto declarado"), con el real de la
    /// cámara a la vista. Con algún producto, la de mangas tal cual.
    /// </summary>
    private static ComparacionProduccionDto EficienciaDe(ComparacionProduccionDto mangas) => !mangas.SinProducto ? mangas : new ComparacionProduccionDto
    {
        Magnitud = mangas.Magnitud,
        Real = mangas.Real,
        Estado = EstadoIndicador.SinDatos,
        Provisorio = mangas.Provisorio,
        TramosSinObjetivo = mangas.TramosSinObjetivo,
        SinCamaraOficial = mangas.SinCamaraOficial,
        SinProducto = true,
        RealSinProducto = mangas.RealSinProducto
    };

    /// <summary>T-1143 (punto 4): magnitudes de un grupo de turnos (las de sus líneas, sin repetir, en orden).</summary>
    private static IReadOnlyList<string> MagnitudesDe(IEnumerable<TurnoCalculado> turnos) =>
        IndicadoresProduccionCalculador.MagnitudesVisibles(turnos.SelectMany(t => t.Magnitudes));

    /// <summary>
    /// T-1143 (punto 4): producción por magnitud del grupo; cada magnitud, sólo con los turnos de las líneas que tienen su
    /// cámara oficial (una línea sin esa cámara no suma objetivo ni "sin datos").
    /// </summary>
    private static List<ComparacionProduccionDto> Produccion(
        IReadOnlyCollection<TurnoCalculado> turnos, Func<TramoCalculado, bool> tramoIncluido, bool incluirSinTramos) =>
        MagnitudesDe(turnos)
            .Select(m => Comparacion(turnos.Where(t => t.Magnitudes.Contains(m)).ToList(), m, tramoIncluido, incluirSinTramos))
            .ToList();

    /// <summary>La de MANGAS de la lista, o SIN_DATOS "sin cámara oficial" (T-1143).</summary>
    private static ComparacionProduccionDto DeLaLista(List<ComparacionProduccionDto> produccion, string magnitud) =>
        produccion.FirstOrDefault(p => p.Magnitud == magnitud) ?? ComparacionProduccionDto.SinCamara(magnitud);

    private static FilaPresupuestoRealDto Fila(
        string clave, string etiqueta, IReadOnlyCollection<TurnoCalculado> turnos, Func<TramoCalculado, bool> tramoIncluido,
        bool incluirSinTramos, bool incluirParadas)
    {
        var produccion = Produccion(turnos, tramoIncluido, incluirSinTramos);
        var mangas = DeLaLista(produccion, MagnitudProduccion.Mangas);
        var fila = new FilaPresupuestoRealDto
        {
            Clave = clave,
            Etiqueta = etiqueta,
            Turnos = turnos.Count,
            IncluyeAbiertos = turnos.Any(t => t.Turno.EstaAbierto),
            Produccion = produccion,
#pragma warning disable CS0618 // T-1143: los campos obsoletos se siguen llenando durante una versión
            Mangas = mangas,
            Bolsones = DeLaLista(produccion, MagnitudProduccion.Bolsones),
#pragma warning restore CS0618
            Eficiencia = EficienciaDe(mangas),
            VelocidadMetrosMinuto = IndicadoresProduccionCalculador.Velocidad(
                turnos.SelectMany(t => t.Tramos.Where(tramoIncluido)).Where(x => x.Velocidad != null).Select(x => x.Velocidad!))
        };
        if (incluirParadas)
        {
            fila.MinutosProgramados = turnos.Sum(t => t.MinutosProgramados);
            fila.MinutosParadaQueCuentan = turnos.Sum(t => t.MinutosParada);
            fila.Indisponibilidad = IndicadoresProduccionCalculador.Indisponibilidad(fila.MinutosParadaQueCuentan.Value, fila.MinutosProgramados.Value);
        }
        if (turnos.Any(t => t.ConCamara))
        {
            // Todo el turno, o (por producto) los que empezaron en un tramo incluido; los turnos sin tramos, si se piden.
            var lista = turnos.SelectMany(t =>
                incluirParadas || (t.Tramos.Count == 0 && incluirSinTramos)
                    ? t.Microcortes
                    : t.Microcortes.Where(m => t.Tramos.Where(tramoIncluido).Any(x => x.Contiene(m.Inicio)))).ToList();
            fila.Microcortes = lista.Count(m => m.Cuenta);
            fila.SegundosMicrocortes = lista.Sum(m => m.Segundos);
            fila.MinutosMicrocortes = (int)Math.Round(fila.SegundosMicrocortes.Value / 60m, MidpointRounding.AwayFromZero);
            if (fila.MinutosProgramados is { } programados)
                fila.PorcentajeMicrocortes = IndicadoresProduccionCalculador.PorcentajeMicrocortes(fila.MinutosMicrocortes, programados);
        }
        return fila;
    }

    // ===================== Detalle del turno =====================

    public Task<Result<IndicadoresTurnoDto>> ObtenerTurnoAsync(long turnoProduccionId, CancellationToken cancellationToken = default) =>
        ObtenerTurnoAsync(turnoProduccionId, null, cancellationToken);

    public Task<Result<IndicadoresTurnoDto>> ObtenerTurnoAsync(long turnoProduccionId, DateTimeOffset? ahora, CancellationToken cancellationToken = default) =>
        ObtenerTurnoAsync(turnoProduccionId, ahora, null, cancellationToken);

    public async Task<Result<IndicadoresTurnoDto>> ObtenerTurnoAsync(long turnoProduccionId, DateTimeOffset? ahora, ParcialesConteo? parciales,
        CancellationToken cancellationToken = default)
    {
        var momento = ahora ?? _ahora();
        var tp = await _unitOfWork.TurnosProduccion.GetConDetalleAsync(turnoProduccionId, cancellationToken);
        if (tp == null)
            return Result<IndicadoresTurnoDto>.Failure("NOT_FOUND", "El turno de producción no existe.");

        var calculado = (await CalcularAsync([tp], momento, cancellationToken, parciales)).Single();
        // T-1143 (N6b): las detenciones largas del turno (las de DET_Detenciones; los microcortes no están ahí).
        var detenciones = await _unitOfWork.Detenciones.GetPorTurnoProduccionAsync(tp.TurnoProduccionId, cancellationToken);
        return Result<IndicadoresTurnoDto>.Success(ArmarTurno(calculado, detenciones, momento));
    }

    /// <summary>
    /// T-1143 (N6d) · El DETALLE de cada turno del filtro de Presupuesto vs. real (mismo orden que la grilla por turno),
    /// calculado de una vez con un solo "ahora": los mismos números que <see cref="ObtenerTurnoAsync(long, CancellationToken)"/>
    /// y que la fila del turno. Devuelve hasta <paramref name="maximo"/> turnos y cuántos había.
    /// </summary>
    public async Task<Result<TurnosIndicadoresDto>> ObtenerTurnosAsync(IndicadoresProduccionFiltro filtro, int maximo, CancellationToken cancellationToken = default)
    {
        var error = ValidarPeriodo(filtro);
        if (error != null)
            return Result<TurnosIndicadoresDto>.Failure("VALIDATION", error);
        var ordenados = await TurnosDelFiltroAsync(filtro, cancellationToken);
        var ahora = _ahora();
        var elegidos = ordenados.Take(Math.Max(0, maximo)).ToList();
        var calculados = await CalcularAsync(elegidos, ahora, cancellationToken);
        var detenciones = await DetencionesPorTurnoAsync(elegidos.Select(t => t.TurnoProduccionId).ToList(), cancellationToken);
        return Result<TurnosIndicadoresDto>.Success(new TurnosIndicadoresDto
        {
            Desde = filtro.Desde,
            Hasta = filtro.Hasta,
            LineaId = filtro.LineaId,
            LineaNombre = await NombreLineaAsync(filtro.LineaId, cancellationToken),
            CalculadoEn = HoraPlanta.En(ahora, _zonaPlanta)!.Value,
            TotalTurnos = ordenados.Count,
            Maximo = maximo,
            Turnos = calculados.Select(c => ArmarTurno(c, detenciones.GetValueOrDefault(c.Turno.TurnoProduccionId) ?? [], ahora)).ToList()
        });
    }

    private async Task<Dictionary<long, List<Detencion>>> DetencionesPorTurnoAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken) =>
        (await _unitOfWork.Detenciones.GetPorTurnosProduccionAsync(ids, cancellationToken))
            .GroupBy(d => d.TurnoProduccionId)
            .ToDictionary(g => g.Key, g => g.ToList());

    private async Task<string?> NombreLineaAsync(int? lineaId, CancellationToken cancellationToken) =>
        lineaId is { } id ? (await _unitOfWork.Lineas.GetByIdAsync(id, cancellationToken))?.Nombre : null;

    /// <summary>Arma el DTO del detalle de un turno ya calculado (un solo armado para el detalle, la impresión y el Excel).</summary>
    private IndicadoresTurnoDto ArmarTurno(TurnoCalculado calculado, IReadOnlyList<Detencion> detenciones, DateTimeOffset momento)
    {
        var tp = calculado.Turno;
        var fila = Fila(tp.TurnoProduccionId.ToString(), string.Empty, [calculado], _ => true, incluirSinTramos: true, incluirParadas: true);

        var dto = new IndicadoresTurnoDto
        {
            TurnoProduccionId = tp.TurnoProduccionId,
            LineaId = tp.LineaId,
            LineaNombre = tp.Linea?.Nombre ?? string.Empty,
            TurnoId = tp.TurnoId,
            TurnoCodigo = tp.Turno?.Codigo ?? string.Empty,
            TurnoNombre = tp.Turno?.Nombre ?? string.Empty,
            FechaProduccion = tp.FechaProduccion,
            Estado = tp.Estado.ToString(),
            Abierto = tp.EstaAbierto,
            CalculadoEn = HoraPlanta.En(momento, _zonaPlanta)!.Value,
            InicioProgramado = HoraPlanta.En(tp.InicioProgramado, _zonaPlanta)!.Value,
            FinProgramado = HoraPlanta.En(tp.FinProgramado, _zonaPlanta)!.Value,
            MinutosProgramados = calculado.MinutosProgramados,
            MinutosParadaQueCuentan = calculado.MinutosParada,
            Indisponibilidad = fila.Indisponibilidad,
            ACompletar = calculado.Tramos.Count == 0,
            Produccion = fila.Produccion,
#pragma warning disable CS0618 // T-1143: los campos obsoletos se siguen llenando durante una versión
            Mangas = fila.Mangas,
            Bolsones = fila.Bolsones,
#pragma warning restore CS0618
            Eficiencia = fila.Eficiencia,
            VelocidadMetrosMinuto = fila.VelocidadMetrosMinuto,
            // T-1143 (N3): antes se calculaban en la fila y no se copiaban.
            Microcortes = fila.Microcortes,
            SegundosMicrocortes = fila.SegundosMicrocortes,
            MinutosMicrocortes = fila.MinutosMicrocortes,
            PorcentajeMicrocortes = fila.PorcentajeMicrocortes
        };
        foreach (var t in calculado.Tramos)
        {
            var tramo = t.Tramo;
            var mangas = t.Magnitudes.GetValueOrDefault(MagnitudProduccion.Mangas);
            var magnitudes = calculado.Magnitudes.Select(m => MagnitudDto(t.Magnitudes[m])).ToList();
            dto.Tramos.Add(new TramoIndicadorDto
            {
                TurnoProduccionProductoId = tramo.TurnoProduccionProductoId,
                ProductoMaestroId = tramo.ProductoMaestroId,
                ProductoCodigo = tramo.ProductoMaestro?.Codigo ?? string.Empty,
                ProductoNombre = tramo.ProductoMaestro?.Nombre ?? string.Empty,
                Desde = HoraPlanta.En(tramo.Desde, _zonaPlanta)!.Value,
                Hasta = HoraPlanta.En(tramo.Hasta, _zonaPlanta),
                Abierto = t.Abierto,
                MinutosTramo = Math.Round(t.MinutosTramo, 1),
                MinutosObjetivo = Math.Round(t.MinutosObjetivo, 1),
                MinutosObjetivoTurno = Math.Round(t.MinutosObjetivoTurno, 1),
                MangasObjetivoTurno = tramo.MangasObjetivoTurno,
                BolsonesObjetivoTurno = tramo.BolsonesObjetivoTurno,
                MinutosTurnoReferencia = tramo.MinutosTurnoReferencia,
                MetrosPorManga = tramo.MetrosPorManga,
                Magnitudes = magnitudes,
#pragma warning disable CS0618 // T-1143: los campos obsoletos se siguen llenando durante una versión
                Mangas = magnitudes.FirstOrDefault(m => m.Magnitud == MagnitudProduccion.Mangas) ?? MagnitudSinCamara(MagnitudProduccion.Mangas),
                Bolsones = magnitudes.FirstOrDefault(m => m.Magnitud == MagnitudProduccion.Bolsones) ?? MagnitudSinCamara(MagnitudProduccion.Bolsones),
#pragma warning restore CS0618
                Eficiencia = mangas == null
                    ? ComparacionProduccionDto.SinCamara(MagnitudProduccion.Mangas)
                    : Dto(MagnitudProduccion.Mangas, IndicadoresProduccionCalculador.Comparar([(mangas.Objetivo, mangas.Real)]), Redondear1(mangas.ObjetivoTurno)),
                VelocidadMetrosMinuto = t.Velocidad?.MetrosPorMinuto,
                MinutosMarcha = (int)Math.Round(t.Velocidad?.MinutosCorrida ?? 0, MidpointRounding.AwayFromZero),
                MinutosCorrida = Math.Round(t.Velocidad?.MinutosCorrida ?? 0, 1, MidpointRounding.AwayFromZero),
                Producciones = tramo.Producciones
                    .OrderBy(p => p.FechaHoraRegistro).ThenBy(p => p.ProduccionTurnoId)
                    .Select(p => ProduccionTurnoDto.De(p, _zonaPlanta))
                    .ToList()
            });
        }
        // T-1143 (N6b): las detenciones largas del turno, por hora de parada.
        dto.Detenciones = detenciones
            .OrderBy(d => d.FechaHoraParada ?? d.FechaHoraCreacion)
            .Select(d => DetencionDto(d, tp, momento))
            .ToList();
        return dto;
    }

    private DetencionTurnoDto DetencionDto(Detencion d, TurnoProduccion tp, DateTimeOffset momento)
    {
        var cuenta = DetencionIndicadores.Cuenta(d);
        return new DetencionTurnoDto
        {
            DetencionId = d.DetencionId,
            Codigo = d.Codigo,
            FechaHoraParada = HoraPlanta.En(d.FechaHoraParada, _zonaPlanta),
            FechaHoraArranque = HoraPlanta.En(d.FechaHoraArranque ?? d.FechaHoraArranqueDetectada, _zonaPlanta),
            MinutosEfectivos = d.MinutosEfectivos,
            SegundosDetectados = DetencionCamaraReglas.SegundosDetectados(d, tp, momento),
            TipoFallaNombre = d.TipoFalla?.Nombre,
            EquipoNombre = d.Equipo?.Nombre,
            DetalleFallaNombre = d.DetalleFalla?.Nombre,
            Descripcion = d.Descripcion,
            EstadoActual = d.EstadoActual.ToString(),
            EstadoActualDescripcion = d.EstadoActual.ObtenerDescripcion(),
            OrigenRegistro = d.OrigenRegistro.ToString(),
            PendienteDeclaracion = d.EsPendienteDeclaracion,
            Cuenta = cuenta,
            Programada = !cuenta && !d.EsPendienteDeclaracion,
            VieneDelTurnoAnterior = d.VieneDelTurnoAnterior
        };
    }

    /// <summary>T-1143 (punto 4): campo obsoleto de una magnitud que la línea no tiene (sin cámara oficial).</summary>
    private static MagnitudTramoDto MagnitudSinCamara(string magnitud) => new()
    {
        Magnitud = magnitud,
        EstadoReal = EstadoIndicador.SinDatos,
        TieneCamaraOficial = false
    };

    private MagnitudTramoDto MagnitudDto(MagnitudCalculada m) => new()
    {
        Magnitud = m.Magnitud,
        Objetivo = Redondear1(m.Objetivo),
        ObjetivoTurno = Redondear1(m.ObjetivoTurno),
        Real = m.Real.Cantidad,
        EstadoReal = m.Real.Estado,
        Provisorio = m.Real.Provisorio,
        TieneCamaraOficial = m.TieneCamara,
        Vigente = m.Vigente == null ? null : ProduccionTurnoDto.De(m.Vigente, _zonaPlanta)
    };

    private static decimal? Redondear1(decimal? valor) => valor is { } v ? Math.Round(v, 1, MidpointRounding.AwayFromZero) : null;

    // ===================== Presupuesto vs. real =====================

    public async Task<Result<PresupuestoRealDto>> ObtenerProduccionAsync(IndicadoresProduccionFiltro filtro, CancellationToken cancellationToken = default)
    {
        var agrupar = string.IsNullOrWhiteSpace(filtro.Agrupar) ? AgrupacionIndicadores.Turno : filtro.Agrupar.Trim().ToLowerInvariant();
        if (!AgrupacionIndicadores.Todas.Contains(agrupar))
            return Result<PresupuestoRealDto>.Failure("VALIDATION", "agrupar tiene que ser turno, dia, producto o linea.");
        if (ValidarPeriodo(filtro) is { } error)
            return Result<PresupuestoRealDto>.Failure("VALIDATION", error);

        var ordenados = await TurnosDelFiltroAsync(filtro, cancellationToken);
        var ahora = _ahora();
        var calculados = await CalcularAsync(ordenados, ahora, cancellationToken);
        return Result<PresupuestoRealDto>.Success(ArmarPresupuesto(filtro, agrupar, calculados, ahora));
    }

    /// <summary>Arma el presupuesto vs. real de turnos ya calculados (lo usan la pantalla y el Excel, N6c).</summary>
    private PresupuestoRealDto ArmarPresupuesto(IndicadoresProduccionFiltro filtro, string agrupar, List<TurnoCalculado> calculados, DateTimeOffset ahora)
    {
        var productoId = filtro.ProductoMaestroId;
        Func<TramoCalculado, bool> delProducto = productoId == null ? _ => true : x => x.Tramo.ProductoMaestroId == productoId;
        var sinProducto = productoId == null;
        var conParadas = productoId == null && agrupar != AgrupacionIndicadores.Producto;

        var dto = new PresupuestoRealDto
        {
            Desde = filtro.Desde,
            Hasta = filtro.Hasta,
            LineaId = filtro.LineaId,
            ProductoMaestroId = productoId,
            Agrupar = agrupar,
            CalculadoEn = HoraPlanta.En(ahora, _zonaPlanta)!.Value,
            Magnitudes = MagnitudesDe(calculados).ToList()
        };

        switch (agrupar)
        {
            case AgrupacionIndicadores.Turno:
                foreach (var t in calculados)
                {
                    var tp = t.Turno;
                    var fila = Fila(tp.TurnoProduccionId.ToString(), $"{tp.FechaProduccion:dd/MM/yyyy} · {tp.Linea?.Nombre} · {tp.Turno?.Nombre}",
                        [t], delProducto, sinProducto, conParadas);
                    fila.TurnoProduccionId = tp.TurnoProduccionId;
                    fila.LineaId = tp.LineaId;
                    fila.LineaNombre = tp.Linea?.Nombre;
                    fila.FechaProduccion = tp.FechaProduccion;
                    fila.TurnoCodigo = tp.Turno?.Codigo;
                    fila.TurnoNombre = tp.Turno?.Nombre;
                    dto.Filas.Add(fila);
                }
                break;
            case AgrupacionIndicadores.Dia:
                foreach (var g in calculados.GroupBy(t => t.Turno.FechaProduccion).OrderBy(g => g.Key))
                {
                    var fila = Fila(g.Key.ToString("yyyy-MM-dd"), g.Key.ToString("dd/MM/yyyy"), g.ToList(), delProducto, sinProducto, conParadas);
                    fila.FechaProduccion = g.Key;
                    dto.Filas.Add(fila);
                }
                break;
            case AgrupacionIndicadores.Linea:
                foreach (var g in calculados.GroupBy(t => t.Turno.LineaId)
                             .OrderBy(g => g.First().Turno.Linea?.Orden).ThenBy(g => g.First().Turno.Linea?.Nombre))
                {
                    var linea = g.First().Turno.Linea;
                    var fila = Fila(g.Key.ToString(), linea?.Nombre ?? $"Línea {g.Key}", g.ToList(), delProducto, sinProducto, conParadas);
                    fila.LineaId = g.Key;
                    fila.LineaNombre = linea?.Nombre;
                    dto.Filas.Add(fila);
                }
                break;
            default:
                var productos = calculados
                    .SelectMany(t => t.Tramos.Select(x => x.Tramo))
                    .Where(p => productoId == null || p.ProductoMaestroId == productoId)
                    .GroupBy(p => p.ProductoMaestroId)
                    .Select(g => g.First().ProductoMaestro)
                    .OrderBy(p => p?.Orden).ThenBy(p => p?.Nombre)
                    .ToList();
                foreach (var producto in productos)
                {
                    var id = producto.ProductoMaestroId;
                    var conProducto = calculados.Where(t => t.Tramos.Any(x => x.Tramo.ProductoMaestroId == id)).ToList();
                    var fila = Fila(id.ToString(), producto.Nombre, conProducto, x => x.Tramo.ProductoMaestroId == id, false, false);
                    fila.ProductoMaestroId = id;
                    fila.ProductoNombre = producto.Nombre;
                    dto.Filas.Add(fila);
                }
                var aCompletar = calculados.Where(t => t.Tramos.Count == 0).ToList();
                if (sinProducto && aCompletar.Count > 0)
                    dto.Filas.Add(Fila("0", "Sin producto (a completar)", aCompletar, _ => true, true, false));
                break;
        }

        dto.Total = Fila("total", "Total", calculados, delProducto, sinProducto, productoId == null);
        return dto;
    }

    // ===================== T-1143 (N6c): Excel de Presupuesto vs. real =====================

    /// <summary>
    /// T-1143 (N6c) · Libro de Presupuesto vs. real del filtro (desde, hasta, línea), siempre por turno: hoja "Turnos" (la
    /// grilla, con la clave del turno y columnas por magnitud) y hoja "Detenciones" (las del DETALLE, N6b, con clave, fecha,
    /// línea y turno repetidos). Los números salen del mismo cálculo que la pantalla (un solo "ahora").
    /// </summary>
    public async Task<Result<byte[]>> ExportarProduccionXlsxAsync(IndicadoresProduccionFiltro filtro, CancellationToken cancellationToken = default)
    {
        if (ValidarPeriodo(filtro) is { } error)
            return Result<byte[]>.Failure("VALIDATION", error);
        var porTurno = new IndicadoresProduccionFiltro { Desde = filtro.Desde, Hasta = filtro.Hasta, LineaId = filtro.LineaId, Agrupar = AgrupacionIndicadores.Turno };
        var ordenados = await TurnosDelFiltroAsync(porTurno, cancellationToken);
        var ahora = _ahora();
        var calculados = await CalcularAsync(ordenados, ahora, cancellationToken);
        var presupuesto = ArmarPresupuesto(porTurno, AgrupacionIndicadores.Turno, calculados, ahora);
        var detenciones = (await _unitOfWork.Detenciones.GetPorTurnosProduccionAsync(ordenados.Select(t => t.TurnoProduccionId).ToList(), cancellationToken))
            .GroupBy(d => d.TurnoProduccionId)
            .ToDictionary(g => g.Key, g => g
                .OrderBy(d => d.FechaHoraParada ?? d.FechaHoraCreacion)
                .Select(d => DetencionDto(d, ordenados.First(t => t.TurnoProduccionId == g.Key), ahora))
                .ToList());
        var linea = filtro.LineaId is { } id ? (await _unitOfWork.Lineas.GetByIdAsync(id, cancellationToken))?.Nombre ?? $"Línea {id}" : "Todas";
        return Result<byte[]>.Success(PresupuestoRealXlsx.Generar(presupuesto, detenciones, linea));
    }

    /// <summary>Motivo por el que el período no sirve (o null).</summary>
    private static string? ValidarPeriodo(IndicadoresProduccionFiltro filtro)
    {
        if (filtro.Desde == default || filtro.Hasta == default)
            return "Indicá desde y hasta (fecha de producción).";
        if (filtro.Hasta < filtro.Desde)
            return "La fecha hasta no puede ser anterior a la fecha desde.";
        if (filtro.Hasta.DayNumber - filtro.Desde.DayNumber + 1 > DiasMaximos)
            return $"El período no puede pasar de {DiasMaximos} días.";
        return null;
    }

    /// <summary>Los turnos del filtro (con su producto, si se pide), en el orden de la grilla: fecha, línea, turno.</summary>
    private async Task<List<TurnoProduccion>> TurnosDelFiltroAsync(IndicadoresProduccionFiltro filtro, CancellationToken cancellationToken)
    {
        var turnos = await _unitOfWork.TurnosProduccion.GetPorFechasAsync(
            filtro.Desde, filtro.Hasta, filtro.LineaId is { } l ? [l] : null, cancellationToken);
        var productoId = filtro.ProductoMaestroId;
        if (productoId != null)
            turnos = turnos.Where(t => t.Productos.Any(p => !p.Anulado && p.ProductoMaestroId == productoId)).ToList();
        return turnos
            .OrderBy(t => t.FechaProduccion).ThenBy(t => t.Linea?.Orden).ThenBy(t => t.Linea?.Nombre)
            .ThenBy(t => t.Turno?.Orden).ThenBy(t => t.Turno?.HoraInicio)
            .ToList();
    }
}
