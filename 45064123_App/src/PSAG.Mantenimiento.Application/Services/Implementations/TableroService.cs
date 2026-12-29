using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.Analisis;
using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Interfaces;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

/// <summary>
/// T-770 · Arma el tablero del turno. Los números de presupuesto vs. real son los de <see cref="IIndicadoresService"/>
/// (no se recalculan); las paradas de cámara se separan por la marca <c>SuperaUmbral</c> (T-784): las que llegaron al
/// umbral son "detenciones reales" y las demás, microcortes. Las detenciones del turno se leen por TurnoProduccionId.
/// </summary>
public class TableroService : ITableroService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ParcialesConteo? _parciales;
    private readonly IIndicadoresService _indicadores;
    private readonly TimeZoneInfo _zonaPlanta;
    private readonly Func<DateTimeOffset> _ahora;
    private readonly TableroOpciones _opciones;

    /// <summary>
    /// El que usa la API (DI): T-1218 conteo provisional (lo registra la API; sin él, el tablero sólo ve los minutos de la base)
    /// y T-1251 ajuste / T-1253 opciones del tablero (tope de velocidad, histéresis de SIN_VIDEO).
    /// </summary>
    public TableroService(IUnitOfWork unitOfWork, IIndicadoresService indicadores, TimeZoneInfo zonaPlanta, ParcialesConteo parciales,
        TableroOpciones opciones)
        : this(unitOfWork, indicadores, zonaPlanta, () => DateTimeOffset.UtcNow, parciales, opciones)
    {
    }

    /// <summary>T-1253: con opciones y sin conteo provisional (pruebas).</summary>
    public TableroService(IUnitOfWork unitOfWork, IIndicadoresService indicadores, TimeZoneInfo zonaPlanta, Func<DateTimeOffset> ahora,
        TableroOpciones opciones)
        : this(unitOfWork, indicadores, zonaPlanta, ahora, null, opciones)
    {
    }

    public TableroService(IUnitOfWork unitOfWork, IIndicadoresService indicadores, TimeZoneInfo zonaPlanta, Func<DateTimeOffset> ahora,
        ParcialesConteo? parciales = null, TableroOpciones? opciones = null)
    {
        _parciales = parciales;
        _unitOfWork = unitOfWork;
        _indicadores = indicadores;
        _zonaPlanta = zonaPlanta;
        _ahora = ahora;
        _opciones = opciones ?? new TableroOpciones();
    }

    public async Task<Result<TableroTurnoDto>> ObtenerAsync(long turnoProduccionId, bool soloLectura, CancellationToken cancellationToken = default)
    {
        // T-805: un solo "ahora" para todos los números del tablero (los de indicadores incluidos).
        var ahora = _ahora();
        var indicadores = await _indicadores.ObtenerTurnoAsync(turnoProduccionId, ahora, _parciales, cancellationToken);
        if (indicadores.IsFailure)
            return Result<TableroTurnoDto>.Failure(indicadores.ErrorCode ?? "NOT_FOUND", indicadores.ErrorMessage ?? "El turno de producción no existe.");
        var tp = await _unitOfWork.TurnosProduccion.GetConDetalleAsync(turnoProduccionId, cancellationToken);
        if (tp == null)
            return Result<TableroTurnoDto>.Failure("NOT_FOUND", "El turno de producción no existe.");

        var ind = indicadores.Value!;
        var finTurno = tp.FinReal ?? (tp.EstaAbierto ? ahora : tp.FinProgramado);
        var inicioTurno = tp.InicioReal is { } ir && ir < tp.InicioProgramado ? ir : tp.InicioProgramado;

        var tramoAbierto = ind.Tramos.LastOrDefault(t => t.Abierto);
        var operador = tp.Operadores.Where(o => !o.Anulado).OrderBy(o => o.Desde).LastOrDefault(o => o.Hasta == null);

        var dto = new TableroTurnoDto
        {
            TurnoProduccionId = tp.TurnoProduccionId,
            LineaId = tp.LineaId,
            LineaNombre = ind.LineaNombre,
            TurnoCodigo = ind.TurnoCodigo,
            TurnoNombre = ind.TurnoNombre,
            FechaProduccion = ind.FechaProduccion,
            Estado = ind.Estado,
            Abierto = ind.Abierto,
            InicioProgramado = ind.InicioProgramado,
            FinProgramado = ind.FinProgramado,
            ProductoNombre = tramoAbierto?.ProductoNombre,
            ProductoDesde = tramoAbierto?.Desde,
            OperadorUsuarioId = operador?.OperadorUsuarioId,
            SoloLectura = soloLectura,
            SinOperador = tp.EstaAbierto && operador == null,
            ProductoSinConfirmar = TurnoProduccionReglas.ProductoVigente(tp.Productos)?.SinConfirmar == true,
            GeneradoEn = HoraPlanta.En(ahora, _zonaPlanta)!.Value,
            Indicadores = ind
        };

        // Turno automático: avisos para el supervisor (tablero gerencial).
        var vivos = tp.Productos.Where(p => !p.Anulado).ToList();
        if (vivos.Count == 0)
            dto.Alertas.Add("Turno sin producto: corregilo en Turnos de producción (Corregir producto).");
        foreach (var p in vivos.Where(p => p.SinConfirmar))
            dto.Alertas.Add($"Producto supuesto sin confirmar: {p.ProductoMaestro?.Nombre ?? "producto"} (heredado del turno anterior).");
        var parametros = await _unitOfWork.ProductosMaestro.GetParametrosLineaAsync(tp.LineaId, cancellationToken);
        if (!ParametroLineaProductoVigencia.Vigentes(parametros, tp.FechaProduccion).Any(p => p.Habilitado && p.ProductoMaestro is { Activo: true }))
            dto.Alertas.Add(TurnoProduccionReglas.MensajeSinObjetivos(ind.LineaNombre));

        // Detenciones del turno (el filtro global ya saca las eliminadas)
        var detenciones = await _unitOfWork.Detenciones.GetPorTurnoProduccionAsync(turnoProduccionId, cancellationToken);
        // Pendiente que sigue parada: hasta ahora con el turno abierto; hasta el fin del turno si ya cerró (una sola regla).
        var hastaSiSigue = DetencionCamaraReglas.HastaSiSigueParada(tp, ahora);
        dto.Detenciones = detenciones.Select(d => new DetencionTableroDto
        {
            DetencionId = d.DetencionId,
            Codigo = d.Codigo,
            FechaHoraParada = HoraPlanta.En(d.FechaHoraParada, _zonaPlanta),
            FechaHoraArranque = HoraPlanta.En(d.FechaHoraArranque, _zonaPlanta),
            MinutosEfectivos = d.MinutosEfectivos,
            EstadoActual = d.EstadoActual.ToString(),
            EstadoActualDescripcion = d.EstadoActual.ObtenerDescripcion(),
            EquipoNombre = d.Equipo?.Nombre,
            TipoFallaNombre = d.TipoFalla?.Nombre,
            DetalleFallaNombre = d.DetalleFalla?.Nombre,
            OrigenRegistro = d.OrigenRegistro.ToString(),
            Cuenta = DetencionIndicadores.Cuenta(d),
            PendienteDeclaracion = d.EsPendienteDeclaracion,
            Descripcion = d.Descripcion,
            SegundosDetectados = DetencionCamaraReglas.SegundosDetectados(d, tp, ahora),
            VieneDelTurnoAnterior = d.VieneDelTurnoAnterior
        }).ToList();

        // Cámaras que analiza el servicio en la línea (cuentan o detectan paradas)
        var camaras = (await _unitOfWork.Camaras.GetListadoAsync(tp.LineaId, incluirInactivas: false, cancellationToken))
            .Where(c => c.LaAnalizaElServicio && c.Habilitada).ToList();
        var codigos = camaras.ToDictionary(c => c.CamaraId, c => c.Codigo);

        dto.PendientesDeclarar = detenciones
            .Where(d => d.EsPendienteDeclaracion)
            .Select(d => new PendienteDeclaracionDto
            {
                DetencionId = d.DetencionId,
                Codigo = d.Codigo,
                Fecha = tp.FechaProduccion,
                LineaNombre = ind.LineaNombre,
                TurnoNombre = ind.TurnoNombre,
                FechaHoraParada = HoraPlanta.En(d.FechaHoraParada, _zonaPlanta),
                FechaHoraArranque = HoraPlanta.En(d.FechaHoraArranque, _zonaPlanta),
                FechaHoraArranqueDetectada = HoraPlanta.En(d.FechaHoraArranqueDetectada, _zonaPlanta),
                OrigenRegistro = d.OrigenRegistro.ToString(),
                CamaraCodigo = d.CamaraId is { } c ? codigos.GetValueOrDefault(c) : null,
                MinutosEfectivos = d.MinutosEfectivos,
                EstadoActualDescripcion = d.EstadoActual.ObtenerDescripcion(),
                SegundosDetectados = DetencionCamaraReglas.SegundosDetectados(d, tp, ahora),
                ParadaEnCurso = d.FechaHoraArranqueDetectada == null && tp.EstaAbierto,
                VieneDelTurnoAnterior = d.VieneDelTurnoAnterior
            })
            .ToList();

        // Paradas de cámara del turno: reales (superan el umbral) y microcortes. Turno automático (D.14): también las que
        // empezaron en el turno anterior y siguieron en este (con sus segundos en este turno); la clasificación es por la
        // duración TOTAL de la parada y el microcorte cuenta 1 sólo en el turno donde empezó.
        var paradas = (await _unitOfWork.ParadasCamara.GetRangoAsync(
                inicioTurno.AddHours(-(DetencionCamaraReglas.SegundosUmbralMaximo / 3600 + 2)),
                (finTurno > tp.FinProgramado ? finTurno : tp.FinProgramado).AddHours(2), tp.LineaId, cancellationToken))
            .OrderBy(p => p.FechaHoraInicio)
            .ToList();
        var items = new List<(ParadaCamaraDto Dto, bool Cuenta)>();
        // T-1253: las de rodillo girando en una línea "solo rodillo" no son ni detención real ni microcorte.
        foreach (var p in paradas.Where(DetencionSoloRodilloReglas.Cuenta))
        {
            var parte = ParadasTurnoReglas.DelTurno(turnoProduccionId, tp.InicioProgramado, tp.FinProgramado,
                [(p.TurnoProduccionId, p.FechaHoraInicio, p.FechaHoraFin, p.DuracionSegundos)]);
            if (parte.Count == 0)
                continue;
            var item = ParadaDto(p, detenciones);
            item.DuracionSegundos = parte[0].Segundos;
            items.Add((item, parte[0].Cuenta));
        }
        dto.DetencionesReales = Resumen(items.Where(p => p.Dto.SuperaUmbral).Select(p => p.Dto));
        var micro = items.Where(p => !p.Dto.SuperaUmbral).ToList();
        dto.Microcortes = Resumen(micro.Select(p => p.Dto));
        dto.Microcortes.Cantidad = micro.Count(p => p.Cuenta);

        // Mangas por hora (cámara oficial de mangas de la línea)
        var oficialMangas = (await _unitOfWork.Camaras.GetOficialesAsync(cancellationToken))
            .FirstOrDefault(c => c.LineaId == tp.LineaId && c.Magnitud == MagnitudProduccion.Mangas);
        // Objetivo por hora: la misma repartición que el objetivo del turno (T-805, huecos sin producto al tramo más cercano).
        var vivosOrdenados = tp.Productos.Where(p => !p.Anulado).OrderBy(p => p.Desde).ToList();
        var reparticion = IndicadoresService.Reparticion(tp, vivosOrdenados, ind.MinutosProgramados, ahora);
        var tramos = vivosOrdenados
            .SelectMany((p, i) => reparticion.Intervalos[i].Select(x => new TramoObjetivo(x.Desde, x.Hasta, p.MangasObjetivoTurno, p.MinutosTurnoReferencia, reparticion.Factor)))
            .ToList();
        IReadOnlyList<MinutoConteo> minutos = oficialMangas == null || finTurno <= inicioTurno
            ? []
            : await _unitOfWork.ConteosCamaraMinuto.GetMinutosAsync([oficialMangas.CamaraId], inicioTurno, finTurno, cancellationToken);
        // T-1218: turno ABIERTO: más el conteo provisional de lo que todavía no está en la base (la velocidad, abajo, no).
        var minutosCantidad = _parciales != null && tp.EstaAbierto && oficialMangas != null
            ? _parciales.Completar(minutos, [oficialMangas.CamaraId], inicioTurno, finTurno.AddMinutes(1))
            : minutos;
        dto.MangasPorHora = TableroReglas.MangasPorHora(minutosCantidad, oficialMangas?.CamaraId, tramos, inicioTurno, finTurno, ahora, _zonaPlanta)
            .Select(h => new MangasHoraDto { Hora = h.Hora, Objetivo = h.Objetivo, Real = h.Real, MinutosConDatos = h.MinutosConDatos, EnCurso = h.EnCurso })
            .ToList();

        // Último dato de cámara y alertas abiertas de la línea
        var ultimo = camaras.Select(c => c.UltimoDatoRecibido).Where(u => u != null).DefaultIfEmpty(null).Max();
        // T-1253 alertas: SIN_VIDEO con histéresis (no parpadea) y "desde" de la primera de una cadena de cortes seguidos.
        var histeresis = Math.Max(0, _opciones.MinutosHisteresisAlertaSinVideo);
        var alertas = AlertaSinVideoReglas.Visibles(
            await _unitOfWork.AlertasCamara.GetRecientesAsync(ahora.AddMinutes(-Math.Max(60, 3 * histeresis)), tp.LineaId, cancellationToken),
            ahora, histeresis);
        dto.Camara = new CamaraTableroDto
        {
            TieneCamara = camaras.Count > 0,
            UltimoDato = HoraPlanta.En(ultimo, _zonaPlanta),
            MinutosDesdeUltimoDato = TableroReglas.MinutosDesde(ultimo, ahora),
            SinDatos = camaras.Count > 0 && TableroReglas.SinDatos(tp.EstaAbierto, ultimo, ahora),
            Alertas = alertas.Select(v => new AlertaCamaraDto
            {
                AlertaCamaraId = v.Alerta.AlertaCamaraId,
                CamaraId = v.Alerta.CamaraId,
                CamaraCodigo = v.Alerta.Camara?.Codigo ?? string.Empty,
                CamaraNombre = v.Alerta.Camara?.Nombre ?? string.Empty,
                LineaId = v.Alerta.Camara?.LineaId ?? tp.LineaId,
                LineaNombre = v.Alerta.Camara?.Linea?.Nombre ?? ind.LineaNombre,
                Tipo = v.Alerta.Tipo.ToString(),
                TipoDescripcion = DetencionCamaraReglas.DescripcionAlerta(v.Alerta.Tipo),
                FechaHoraInicio = HoraPlanta.En(v.Desde, _zonaPlanta)!.Value,
                FechaHoraFin = HoraPlanta.En(v.Alerta.FechaHoraFin, _zonaPlanta),
                Activa = true,
                Detalle = v.Alerta.Detalle
            }).ToList()
        };

        // Los 4 indicadores de Ferretti (T-770 iteración 2)
        var tramosVivos = tp.Productos.Where(p => !p.Anulado).OrderBy(p => p.Desde).ToList();
        dto.Eficiencia = Eficiencia(ind);
        dto.Produccion = Produccion(ind);
        var linea = tp.Linea ?? await _unitOfWork.Lineas.GetByIdAsync(tp.LineaId, cancellationToken);
        dto.Velocidad = Velocidad(ind, tramosVivos, minutos, oficialMangas?.CamaraId, inicioTurno, finTurno, tp, ahora, linea?.VelocidadMaximaMetrosMinuto);
        // T-1252: las paradas del gráfico que llegan al umbral de la cámara oficial de mangas, con sus detenciones registradas.
        MarcarParadas(dto.Velocidad, oficialMangas, detenciones, hastaSiSigue, paradas);
        var tipos = (await _unitOfWork.TiposFalla.GetAllAsync(cancellationToken))
            .Select(t => new TipoFallaTablero(t.TipoFallaId, t.Nombre, t.Orden, t.CuentaParaIndicadores, t.Activo));
        var detencionesTablero = detenciones.Select(d => d.EsPendienteDeclaracion
                ? new DetencionTablero(d.TipoFallaId, TableroIndicadoresReglas.MinutosPendiente(d.FechaHoraParada, d.FechaHoraArranqueDetectada, hastaSiSigue), true, true)
                : new DetencionTablero(d.TipoFallaId, d.MinutosEfectivos, false, DetencionIndicadores.Cuenta(d)))
            .ToList();
        var resumen = TableroIndicadoresReglas.DetencionesPorTipo(detencionesTablero, tipos);
        var cifras = TableroIndicadoresReglas.Cifras(detencionesTablero, dto.Microcortes.Cantidad, dto.Microcortes.Segundos);
        dto.CifrasDetenciones = new CifrasDetencionesTableroDto
        {
            Pendientes = Cifra(cifras.Pendientes),
            Declaradas = Cifra(cifras.Declaradas),
            Totales = Cifra(cifras.Totales),
            Microcortes = Cifra(cifras.Microcortes),
            Programadas = Cifra(cifras.Programadas),
            // T-1143 (N3): misma base que la indisponibilidad (minutos programados del turno); sin cámara, null.
            PorcentajeMicrocortes = ind.MinutosMicrocortes == null ? null
                : IndicadoresProduccionCalculador.PorcentajeMicrocortes(cifras.Microcortes.Minutos, ind.MinutosProgramados)
        };
        dto.DetencionesPorTipo = new DetencionesTipoTableroDto
        {
            Barras = resumen.Barras.Select(b => new BarraTipoFallaDto
            {
                TipoFallaId = b.TipoFallaId, Nombre = b.Nombre, Minutos = b.Minutos, Cantidad = b.Cantidad, Cuenta = b.Cuenta, SinDeclarar = b.SinDeclarar
            }).ToList(),
            MinutosTotal = resumen.MinutosTotal,
            MinutosPendientes = resumen.MinutosPendientes,
            CantidadPendientes = resumen.CantidadPendientes,
            MinutosNoCuentan = resumen.MinutosNoCuentan
        };

        return Result<TableroTurnoDto>.Success(dto);
    }

    /// <summary>
    /// T-805: el objetivo del turno y el de a la hora salen de los indicadores (una sola regla, mismo "ahora").
    /// T-1143 (punto 4): la eficiencia es la de MANGAS (<see cref="IndicadoresTurnoDto.Eficiencia"/>); sin cámara oficial de
    /// mangas queda sin datos y lo dice (<see cref="EficienciaTableroDto.SinCamaraOficial"/>).
    /// </summary>
    private static EficienciaTableroDto Eficiencia(IndicadoresTurnoDto ind)
    {
        var e = ind.Eficiencia;
        return new EficienciaTableroDto
        {
            Porcentaje = e.Porcentaje,
            Estado = e.Estado,
            Nivel = TableroIndicadoresReglas.NivelEficiencia(e.Estado == EstadoIndicador.Ok ? e.Porcentaje : null),
            Provisorio = e.Provisorio,
            Real = e.Real,
            ObjetivoALaHora = e.Objetivo,
            ObjetivoTurno = e.ObjetivoTurno,
            PorcentajeTurno = TableroIndicadoresReglas.Porcentaje(e.Real, e.ObjetivoTurno),
            UmbralRojo = TableroIndicadoresReglas.EficienciaRojoDebajoDe,
            UmbralVerde = TableroIndicadoresReglas.EficienciaVerdeArribaDe,
            SinCamaraOficial = e.SinCamaraOficial,
            SinProducto = e.SinProducto
        };
    }

    private static ProduccionTableroDto Produccion(IndicadoresTurnoDto ind)
    {
        BarraProduccionDto Barra(ComparacionProduccionDto c)
        {
            var objetivoTurno = c.ObjetivoTurno;
            var porcentajeHora = c.Estado == EstadoIndicador.Ok ? c.Porcentaje : null;
            return new BarraProduccionDto
            {
                Magnitud = c.Magnitud,
                Real = c.Real,
                ObjetivoTurno = objetivoTurno,
                ObjetivoALaHora = c.Objetivo,
                PorcentajeTurno = TableroIndicadoresReglas.Porcentaje(c.Real, objetivoTurno),
                PorcentajeALaHora = porcentajeHora,
                Estado = c.Real == null ? EstadoIndicador.SinDatos : objetivoTurno == null ? EstadoIndicador.SinObjetivo : EstadoIndicador.Ok,
                Nivel = TableroIndicadoresReglas.NivelEficiencia(porcentajeHora),
                Provisorio = c.Provisorio,
                SinProducto = c.SinProducto
            };
        }

        var vigente = ind.Tramos.LastOrDefault(t => t.Abierto) ?? ind.Tramos.LastOrDefault();
        // T-1143 (punto 4 / N5): una barra por magnitud de la lista (las de las cámaras oficiales de la línea).
        var barras = ind.Produccion.Select(Barra).ToList();
        BarraProduccionDto Obsoleta(string magnitud) =>
            barras.FirstOrDefault(b => b.Magnitud == magnitud) ?? Barra(ComparacionProduccionDto.SinCamara(magnitud));
        return new ProduccionTableroDto
        {
            ProductoNombre = vigente?.ProductoNombre,
            Productos = ind.Tramos.Select(t => t.ProductoNombre).Where(n => !string.IsNullOrEmpty(n))
                .Aggregate(new List<string>(), (l, n) => { if (l.Count == 0 || l[^1] != n) l.Add(n); return l; }),
            Barras = barras,
#pragma warning disable CS0618 // T-1143: los campos obsoletos se siguen llenando durante una versión
            Mangas = Obsoleta(MagnitudProduccion.Mangas),
            Bolsones = Obsoleta(MagnitudProduccion.Bolsones)
#pragma warning restore CS0618
        };
    }

    /// <summary>
    /// T-1115 · Velocidad por rangos de corrida (T-779 hija, 29/12/2026: de 1 minuto; T-1115: de 3): la MISMA llamada que los indicadores
    /// (<see cref="IndicadoresService.VelocidadDelTurno"/>), así el gráfico, "Ahora" y la media salen de los mismos rangos.
    /// T-1143 (P4): turno SIN producto: mangas por minuto de corrida (<see cref="IndicadoresService.VelocidadSinProducto"/>),
    /// con su unidad y sin referencia.
    /// T-1216: la referencia ya no es 670 m/min fijo: es la velocidad esperada de cada tramo de producto
    /// (<see cref="VelocidadEsperadaReglas"/>, con el SNAPSHOT del tramo), en escalón por tramo; <c>Referencia</c> = la del tramo vigente.
    /// T-1251 ajuste: lo que se MUESTRA no pasa la velocidad máxima de la línea (<see cref="VelocidadVisibleReglas"/>: puntos, "Ahora" y
    /// promedio topeados; eje hasta <see cref="VelocidadTableroDto.TopeEscala"/>) y un minuto con menos de 30 s de marcha va marcado
    /// <see cref="RangoVelocidadDto.Parcial"/> (no se dibuja; "Ahora" toma el último minuto válido). Los minutos guardados y la media de
    /// los indicadores no cambian. En un turno sin producto (mangas/min) no hay tope.
    /// </summary>
    private VelocidadTableroDto Velocidad(IndicadoresTurnoDto ind, IReadOnlyList<TurnoProduccionProducto> tramos, IReadOnlyList<MinutoConteo> minutos,
        int? camaraId, DateTimeOffset inicioTurno, DateTimeOffset finTurno, TurnoProduccion tp, DateTimeOffset ahora, decimal? maximaDeLaLinea)
    {
        var sinProducto = tramos.Count == 0;
        var ordenados = camaraId is { } c ? minutos.Where(m => m.CamaraId == c).OrderBy(m => m.Minuto).ToList() : [];
        var velocidad = camaraId is not { } id ? VelocidadCorrida.Vacia
            : sinProducto ? IndicadoresService.VelocidadSinProducto(tp, ordenados, id, ahora)
            : IndicadoresService.VelocidadDelTurno(tp, ordenados, id, ahora);
        var inicioSerie = TableroIndicadoresReglas.Minuto(inicioTurno);
        var cantidad = finTurno <= inicioSerie ? 0
            : (int)Math.Min(TableroIndicadoresReglas.MinutosMaximosSerie, Math.Ceiling((finTurno - inicioSerie).TotalMinutes));
        var finEje = finTurno > tp.FinProgramado ? finTurno : tp.FinProgramado;
        // T-1216: snapshot del tramo (objetivo, minutos de referencia y metros por manga al declararlo), no el parámetro de hoy.
        static VelocidadEsperada Esperada(TurnoProduccionProducto t) =>
            VelocidadEsperadaReglas.Evaluar(t.MangasObjetivoTurno, t.MetrosPorManga, t.MinutosTurnoReferencia);
        var tramoVigente = tramos.LastOrDefault(t => t.Hasta == null) ?? tramos.LastOrDefault();
        var vigente = tramoVigente == null ? null : Esperada(tramoVigente);
        var segundosMinimos = VelocidadVisibleReglas.SegundosMinimos(_opciones.SegundosMinimosMinutoVelocidad);
        decimal? maxima = sinProducto ? null : VelocidadVisibleReglas.Maxima(maximaDeLaLinea);
        return new VelocidadTableroDto
        {
            Desde = HoraPlanta.En(inicioSerie, _zonaPlanta)!.Value,
            MetrosPorMinuto = velocidad.PorMinuto(inicioSerie, cantidad).Select(x => VelocidadVisibleReglas.Topear(x, maxima)).ToList(),
            Rangos = velocidad.Segmentos.Select(r => new RangoVelocidadDto
            {
                Desde = HoraPlanta.En(r.Desde, _zonaPlanta)!.Value,
                Minutos = r.Minutos,
                Parada = r.EsParada,
                MetrosPorMinuto = VelocidadVisibleReglas.Topear(r.MetrosPorMinuto, maxima),
                Mangas = r.Mangas,
                MinutosCorrida = Math.Round(r.MinutosCorrida, 2, MidpointRounding.AwayFromZero),
                Parcial = !r.EsParada && VelocidadVisibleReglas.EsParcial(r.Minutos, r.MinutosCorrida, segundosMinimos),
                SegundosMarcha = VelocidadVisibleReglas.SegundosMarcha(r.MinutosCorrida),
                Topeada = maxima is { } m && r.MetrosPorMinuto > m
            }).ToList(),
            VelocidadMaxima = maxima,
            TopeEscala = maxima is { } mx ? VelocidadVisibleReglas.TopeEscala(mx) : null,
            SegundosMinimosMinuto = segundosMinimos,
            EjeDesde = HoraPlanta.En(inicioTurno, _zonaPlanta)!.Value,
            EjeHasta = HoraPlanta.En(finEje, _zonaPlanta)!.Value,
            // La media no cambia (pondera por segundos de marcha); sólo se topea al mostrarla.
            Promedio = VelocidadVisibleReglas.Topear(sinProducto ? velocidad.Promedio : ind.VelocidadMetrosMinuto, maxima),
            Actual = VelocidadVisibleReglas.Topear(velocidad.ActualVisible(segundosMinimos), maxima),
            Referencia = vigente?.MetrosPorMinuto ?? 0m,
            ReferenciaCuenta = vigente?.Cuenta,
            ReferenciaFalta = sinProducto ? "sin producto" : vigente?.Falta,
            Unidad = sinProducto ? VelocidadTableroDto.UnidadMangas : VelocidadTableroDto.UnidadMetros,
            SinProducto = sinProducto,
            FaltaMetraje = tramos.Any(t => t.MetrosPorManga == null),
            Tramos = tramos.Select(t =>
            {
                var esperada = Esperada(t);
                return new TramoVelocidadDto
                {
                    Desde = HoraPlanta.En(t.Desde, _zonaPlanta)!.Value,
                    Hasta = HoraPlanta.En(t.Hasta, _zonaPlanta),
                    ProductoNombre = t.ProductoMaestro?.Nombre ?? string.Empty,
                    MetrosPorManga = t.MetrosPorManga,
                    MangasObjetivoTurno = t.MangasObjetivoTurno,
                    MinutosTurnoReferencia = t.MinutosTurnoReferencia,
                    VelocidadEsperada = esperada.MetrosPorMinuto,
                    VelocidadEsperadaCuenta = esperada.Cuenta,
                    VelocidadEsperadaFalta = esperada.Falta
                };
            }).ToList()
        };
    }

    /// <summary>
    /// T-1252 · Marca las paradas del gráfico (<see cref="ParadasVelocidadReglas"/>): duración estimada, si llega al umbral de
    /// la cámara oficial de mangas (el de Maestros → Cámaras, no fijo) y las detenciones del turno que se superponen. Los
    /// segmentos PARADA de <see cref="VelocidadTableroDto.Rangos"/> salen en el mismo orden que los de la regla.
    /// T-1253: con las paradas de cámara de la línea, una parada del gráfico que sólo tapa paradas que no cuentan (rodillo girando en
    /// una línea "solo rodillo") no se marca por duración (<see cref="RangoVelocidadDto.NoCuenta"/>). La velocidad no cambia: esos
    /// minutos sin marcha siguen en 0.
    /// </summary>
    private static void MarcarParadas(VelocidadTableroDto v, Camara? oficialMangas, IReadOnlyList<Detencion> detenciones, DateTimeOffset hastaSiSigue,
        IReadOnlyList<ParadaCamara> paradasCamara)
    {
        if (oficialMangas == null)
            return;
        var umbral = DetencionCamaraReglas.UmbralSegundos(oficialMangas);
        v.UmbralDetencionSegundos = umbral;
        v.UmbralDetencionTexto = DetencionCamaraReglas.TextoUmbral(umbral);
        v.CamaraCreaDetenciones = oficialMangas.CreaDetenciones;
        var segmentos = v.Rangos.Select(r => new SegmentoVelocidad(
                r.Parada ? TipoSegmentoVelocidad.PARADA : TipoSegmentoVelocidad.RANGO, r.Desde, r.Minutos, r.Mangas, r.MinutosCorrida, null, -1))
            .ToList();
        var intervalos = detenciones.Select(d => ParadasVelocidadReglas.Intervalo(d, hastaSiSigue)).OfType<DetencionEnGrafico>();
        // DateTimeOffset compara instantes: da igual que los rangos estén en hora de planta.
        var camara = paradasCamara.Select(p => new ParadaCamaraEnGrafico(p.FechaHoraInicio, p.FechaHoraFin, DetencionSoloRodilloReglas.Cuenta(p)));
        var paradas = ParadasVelocidadReglas.Paradas(segmentos, umbral, intervalos, camara);
        var k = 0;
        foreach (var r in v.Rangos.Where(r => r.Parada))
        {
            var p = paradas[k++];
            r.SegundosParada = p.Segundos;
            r.SuperaUmbral = p.SuperaUmbral;
            r.DetencionIds = p.DetencionIds.ToList();
            r.NoCuenta = p.NoCuenta;
        }
    }

    public async Task<TurnosTableroDto> ListarTurnosAsync(DateOnly fecha, IReadOnlyCollection<string> roles, IReadOnlyCollection<int> lineasAsignadas,
        bool soloSusLineas = false, CancellationToken cancellationToken = default)
    {
        // T-1143 (2d): la misma regla que al abrir un turno (el operario, sólo sus líneas; sin líneas, ninguna).
        var lineas = (await _unitOfWork.Lineas.GetActivasAsync(cancellationToken))
            .Where(l => TableroIndicadoresReglas.AlcanzaLineaAjena(roles, lineasAsignadas, l.LineaId, soloSusLineas))
            .OrderBy(l => l.Orden).ThenBy(l => l.Nombre)
            .ToList();
        var ids = lineas.Select(l => l.LineaId).ToList();
        var turnos = ids.Count == 0 ? [] : await _unitOfWork.TurnosProduccion.GetPorFechasAsync(fecha, fecha, ids, cancellationToken);
        return new TurnosTableroDto
        {
            Fecha = fecha,
            Lineas = lineas.Select(l => new LineaTableroDto { LineaId = l.LineaId, Nombre = l.Nombre }).ToList(),
            Turnos = turnos
                .OrderBy(t => t.LineaId).ThenBy(t => t.InicioProgramado)
                .Select(t => new TurnoTableroItemDto
                {
                    TurnoProduccionId = t.TurnoProduccionId,
                    LineaId = t.LineaId,
                    TurnoCodigo = t.Turno?.Codigo ?? string.Empty,
                    TurnoNombre = t.Turno?.Nombre ?? string.Empty,
                    Estado = t.Estado.ToString(),
                    Abierto = t.EstaAbierto,
                    InicioProgramado = HoraPlanta.En(t.InicioProgramado, _zonaPlanta)!.Value,
                    FinProgramado = HoraPlanta.En(t.FinProgramado, _zonaPlanta)!.Value
                })
                .ToList()
        };
    }

    private ParadaCamaraDto ParadaDto(ParadaCamara p, IReadOnlyList<Detencion> detenciones)
    {
        var (cruce, codigos) = ConteoCamaraReglas.Cruzar(p, p.Camara.LineaId, detenciones);
        var supera = DetencionCamaraReglas.SuperaUmbral(p);
        return new ParadaCamaraDto
        {
            ParadaCamaraId = p.ParadaCamaraId,
            LineaId = p.Camara.LineaId,
            LineaNombre = p.Camara.Linea?.Nombre ?? string.Empty,
            CamaraId = p.CamaraId,
            CamaraCodigo = p.Camara.Codigo,
            TurnoProduccionId = p.TurnoProduccionId,
            TurnoNombre = p.TurnoProduccion?.Turno?.Nombre,
            FechaHoraInicio = HoraPlanta.En(p.FechaHoraInicio, _zonaPlanta)!.Value,
            FechaHoraFin = HoraPlanta.En(p.FechaHoraFin, _zonaPlanta)!.Value,
            DuracionSegundos = p.DuracionSegundos,
            Tipo = p.Tipo.ToString(),
            Carriles = p.Carriles,
            InicioIncierto = p.InicioIncierto,
            FinIncierto = p.FinIncierto,
            SuperaUmbral = supera,
            CreaDetencion = p.Camara.CreaDetenciones && supera,
            UmbralTexto = DetencionCamaraReglas.UmbralSegundos(p) is { } umbral ? DetencionCamaraReglas.TextoUmbral(umbral) : null,
            Cruce = cruce.ToString(),
            CodigosDetencion = codigos.ToList()
        };
    }

    private static CifraDetencionesDto Cifra(CifraDetenciones c) => new() { Cantidad = c.Cantidad, Minutos = c.Minutos };

    private static ResumenParadasTableroDto Resumen(IEnumerable<ParadaCamaraDto> paradas)
    {
        var lista = paradas.ToList();
        var segundos = lista.Sum(p => p.DuracionSegundos);
        return new ResumenParadasTableroDto
        {
            Cantidad = lista.Count,
            Segundos = segundos,
            Minutos = (int)Math.Round(segundos / 60m, MidpointRounding.AwayFromZero),
            Items = lista
        };
    }
}
