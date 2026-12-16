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
/// </list>
/// </summary>
public class IndicadoresService : IIndicadoresService
{
    /// <summary>Período máximo de una consulta de presupuesto vs. real (días).</summary>
    public const int DiasMaximos = 366;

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
    private sealed record TurnoCalculado(
        TurnoProduccion Turno, int MinutosProgramados, int MinutosParada, IReadOnlyList<TramoCalculado> Tramos,
        bool ConCamara, IReadOnlyList<ParadaEnTurno> Microcortes);

    private async Task<List<TurnoCalculado>> CalcularAsync(IReadOnlyList<TurnoProduccion> turnos, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        if (turnos.Count == 0)
            return [];
        var lineas = turnos.Select(t => t.LineaId).ToHashSet();
        var camaras = (await _unitOfWork.Camaras.GetOficialesAsync(cancellationToken))
            .Where(c => lineas.Contains(c.LineaId) && c.Magnitud != null)
            .GroupBy(c => (c.LineaId, c.Magnitud!))
            .ToDictionary(g => g.Key, g => g.First());

        var tramosVivos = turnos.SelectMany(t => t.Productos.Where(p => !p.Anulado).Select(p => (Turno: t, Tramo: p))).ToList();
        IReadOnlyList<MinutoConteo> minutos = [];
        if (tramosVivos.Count > 0 && camaras.Count > 0)
        {
            minutos = await _unitOfWork.ConteosCamaraMinuto.GetMinutosAsync(
                camaras.Values.Select(c => c.CamaraId).ToList(),
                tramosVivos.Min(x => x.Tramo.Desde), tramosVivos.Max(x => FinTramo(x.Turno, x.Tramo, ahora)), cancellationToken);
        }
        var paradas = await _unitOfWork.Detenciones.GetMinutosQueCuentanPorTurnoAsync(turnos.Select(t => t.TurnoProduccionId).ToList(), cancellationToken);
        var programados = await MinutosProgramadosTurnos.CalcularAsync(_unitOfWork, turnos, cancellationToken);
        var lineasConCamara = (await _unitOfWork.Camaras.GetListadoAsync(null, incluirInactivas: true, cancellationToken))
            .Where(c => c.LaAnalizaElServicio).Select(c => c.LineaId).ToHashSet();
        // Turno automático (D.14): microcorte = parada cuya duración TOTAL no llegó al umbral. Cada turno se queda con sus
        // segundos (la que cruza el cambio de turno se reparte) y la cantidad cuenta 1 en el turno donde empezó.
        var propias = (await _unitOfWork.ParadasCamara.GetPorTurnosAsync(turnos.Select(t => t.TurnoProduccionId).ToList(), cancellationToken))
            .Where(p => !DetencionCamaraReglas.SuperaUmbral(p))
            .ToList();
        var cruzan = (await _unitOfWork.ParadasCamara.GetRangoAsync(
                turnos.Min(t => t.InicioProgramado).AddSeconds(-DetencionCamaraReglas.SegundosUmbralMaximo),
                turnos.Max(t => t.InicioProgramado), null, cancellationToken))
            .Where(p => !DetencionCamaraReglas.SuperaUmbral(p))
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
            var vivos = tp.Productos.Where(p => !p.Anulado).OrderBy(p => p.Desde).ToList();
            var duraciones = vivos.Select(p => ProduccionOficialReglas.MinutosTramo(p.Desde, FinTramo(tp, p, ahora))).ToList();
            // T-1115: la velocidad del turno, en rangos de 3 min de corrida (una sola regla con el tablero); cada tramo se
            // queda con sus rangos (el cambio de producto corta el rango).
            var camaraVelocidad = camaras.GetValueOrDefault((tp.LineaId, MagnitudProduccion.Mangas));
            var velocidadTurno = camaraVelocidad == null || vivos.Count == 0
                ? VelocidadCorrida.Vacia
                : VelocidadDelTurno(tp, vivos, minutosPorCamara.GetValueOrDefault(camaraVelocidad.CamaraId) ?? [], camaraVelocidad.CamaraId, ahora);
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
                foreach (var magnitud in IndicadoresProduccionCalculador.MagnitudesConPresupuesto)
                {
                    var objetivoTurno = magnitud == MagnitudProduccion.Mangas ? tramo.MangasObjetivoTurno : tramo.BolsonesObjetivoTurno;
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
                            var (cantidad, conDatos) = ProduccionOficialReglas.ConteoDelTramo(minutos, camara.CamaraId, tramo.Desde, fin);
                            real = ProduccionOficialReglas.Parcial(cantidad, conDatos);
                        }
                    }
                    else
                    {
                        vigente = ProduccionOficialReglas.Vigente(tramo.Producciones, magnitud);
                        real = ProduccionOficialReglas.RealParaIndicadores(vigente);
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
            resultado.Add(new TurnoCalculado(tp, minutosProgramados, paradas.GetValueOrDefault(tp.TurnoProduccionId), tramos,
                lineasConCamara.Contains(tp.LineaId), microcortes.GetValueOrDefault(tp.TurnoProduccionId) ?? []));
        }
        return resultado;
    }

    /// <summary>
    /// T-1115 · Velocidad del turno (<see cref="VelocidadCorridaReglas"/>) con sus tramos vivos ordenados: la misma llamada que
    /// arma el gráfico del tablero. <paramref name="ordenados"/>: minutos de la cámara de mangas ordenados por minuto.
    /// </summary>
    public static VelocidadCorrida VelocidadDelTurno(
        TurnoProduccion tp, IReadOnlyList<TurnoProduccionProducto> vivosOrdenados, IReadOnlyList<MinutoConteo> ordenados, int camaraId, DateTimeOffset ahora)
    {
        if (vivosOrdenados.Count == 0)
            return VelocidadCorrida.Vacia;
        var tramos = vivosOrdenados.Select(p => new TramoMetraje(p.Desde, FinTramo(tp, p, ahora), p.MetrosPorManga)).ToList();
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
    private static DateTimeOffset FinTramo(TurnoProduccion tp, TurnoProduccionProducto tramo, DateTimeOffset ahora)
    {
        var fin = tramo.Hasta ?? tp.FinReal ?? ahora;
        return fin > tramo.Desde ? fin : tramo.Desde;
    }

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
                if (incluirSinTramos)
                    items.Add((null, RealProduccion.SinDatos));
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
        IReadOnlyCollection<TurnoCalculado> turnos, string magnitud, Func<TramoCalculado, bool> tramoIncluido, bool incluirSinTramos) =>
        Dto(magnitud, Comparar(turnos, magnitud, tramoIncluido, incluirSinTramos), ObjetivoTurno(turnos, magnitud, tramoIncluido));

    private static FilaPresupuestoRealDto Fila(
        string clave, string etiqueta, IReadOnlyCollection<TurnoCalculado> turnos, Func<TramoCalculado, bool> tramoIncluido,
        bool incluirSinTramos, bool incluirParadas)
    {
        var mangas = Comparacion(turnos, MagnitudProduccion.Mangas, tramoIncluido, incluirSinTramos);
        var fila = new FilaPresupuestoRealDto
        {
            Clave = clave,
            Etiqueta = etiqueta,
            Turnos = turnos.Count,
            IncluyeAbiertos = turnos.Any(t => t.Turno.EstaAbierto),
            Mangas = mangas,
            Bolsones = Comparacion(turnos, MagnitudProduccion.Bolsones, tramoIncluido, incluirSinTramos),
            Eficiencia = mangas,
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

    public async Task<Result<IndicadoresTurnoDto>> ObtenerTurnoAsync(long turnoProduccionId, DateTimeOffset? ahora, CancellationToken cancellationToken = default)
    {
        var momento = ahora ?? _ahora();
        var tp = await _unitOfWork.TurnosProduccion.GetConDetalleAsync(turnoProduccionId, cancellationToken);
        if (tp == null)
            return Result<IndicadoresTurnoDto>.Failure("NOT_FOUND", "El turno de producción no existe.");

        var calculado = (await CalcularAsync([tp], momento, cancellationToken)).Single();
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
            Mangas = fila.Mangas,
            Bolsones = fila.Bolsones,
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
                Mangas = MagnitudDto(t.Magnitudes[MagnitudProduccion.Mangas]),
                Bolsones = MagnitudDto(t.Magnitudes[MagnitudProduccion.Bolsones]),
                Eficiencia = Dto(MagnitudProduccion.Mangas, IndicadoresProduccionCalculador.Comparar(
                    [(t.Magnitudes[MagnitudProduccion.Mangas].Objetivo, t.Magnitudes[MagnitudProduccion.Mangas].Real)]),
                    Redondear1(t.Magnitudes[MagnitudProduccion.Mangas].ObjetivoTurno)),
                VelocidadMetrosMinuto = t.Velocidad?.MetrosPorMinuto,
                MinutosMarcha = (int)Math.Round(t.Velocidad?.MinutosCorrida ?? 0, MidpointRounding.AwayFromZero),
                MinutosCorrida = Math.Round(t.Velocidad?.MinutosCorrida ?? 0, 1, MidpointRounding.AwayFromZero),
                Producciones = tramo.Producciones
                    .OrderBy(p => p.FechaHoraRegistro).ThenBy(p => p.ProduccionTurnoId)
                    .Select(p => ProduccionTurnoDto.De(p, _zonaPlanta))
                    .ToList()
            });
        }
        // T-1143 (N6b): las detenciones largas del turno (las de DET_Detenciones; los microcortes no están ahí).
        var detenciones = await _unitOfWork.Detenciones.GetPorTurnoProduccionAsync(tp.TurnoProduccionId, cancellationToken);
        dto.Detenciones = detenciones.Select(d =>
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
        }).ToList();
        return Result<IndicadoresTurnoDto>.Success(dto);
    }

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
        if (filtro.Desde == default || filtro.Hasta == default)
            return Result<PresupuestoRealDto>.Failure("VALIDATION", "Indicá desde y hasta (fecha de producción).");
        if (filtro.Hasta < filtro.Desde)
            return Result<PresupuestoRealDto>.Failure("VALIDATION", "La fecha hasta no puede ser anterior a la fecha desde.");
        if (filtro.Hasta.DayNumber - filtro.Desde.DayNumber + 1 > DiasMaximos)
            return Result<PresupuestoRealDto>.Failure("VALIDATION", $"El período no puede pasar de {DiasMaximos} días.");

        var turnos = await _unitOfWork.TurnosProduccion.GetPorFechasAsync(
            filtro.Desde, filtro.Hasta, filtro.LineaId is { } l ? [l] : null, cancellationToken);
        var productoId = filtro.ProductoMaestroId;
        if (productoId != null)
            turnos = turnos.Where(t => t.Productos.Any(p => !p.Anulado && p.ProductoMaestroId == productoId)).ToList();
        var ordenados = turnos
            .OrderBy(t => t.FechaProduccion).ThenBy(t => t.Linea?.Orden).ThenBy(t => t.Linea?.Nombre)
            .ThenBy(t => t.Turno?.Orden).ThenBy(t => t.Turno?.HoraInicio)
            .ToList();
        var ahora = _ahora();
        var calculados = await CalcularAsync(ordenados, ahora, cancellationToken);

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
            CalculadoEn = HoraPlanta.En(ahora, _zonaPlanta)!.Value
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
        return Result<PresupuestoRealDto>.Success(dto);
    }
}
