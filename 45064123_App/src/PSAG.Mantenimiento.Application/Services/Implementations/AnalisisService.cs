using PSAG.Mantenimiento.Domain.Permisos;
using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.Analisis;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Interfaces;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

public class AnalisisService : IAnalisisService
{
    private const int LimiteCerradasPorUsuario = 50;
    private const int LimiteFallasParecidas = 3;
    private const int LimiteSoluciones = 50;
    private const int LongitudMaximaSolucion = 4000;
    private const int LongitudMaximaCausaYPlan = 2000;

    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<AnalisisService> _logger;
    private readonly TimeZoneInfo _zonaPlanta;

    /// <summary>Sin zona (tests): la del equipo.</summary>
    public AnalisisService(IUnitOfWork unitOfWork, ILogger<AnalisisService> logger)
        : this(unitOfWork, TimeZoneInfo.Local, logger)
    {
    }

    /// <summary>Permisos configurables del usuario de la request (T-802); null fuera de una request (tests, jobs): regla por rol.</summary>
    private readonly IPermisosUsuarioActual? _permisos;

    public AnalisisService(IUnitOfWork unitOfWork, TimeZoneInfo zonaPlanta, ILogger<AnalisisService> logger, IPermisosUsuarioActual? permisos = null)
    {
        _permisos = permisos;
        _unitOfWork = unitOfWork;
        _zonaPlanta = zonaPlanta;
        _logger = logger;
    }

    public async Task<Result<AnalisisDetencionDto>> ObtenerAsync(
        long detencionId,
        string usuarioId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default)
    {
        var detencion = await _unitOfWork.Detenciones.GetByIdConAnalisisAsync(detencionId, cancellationToken);
        if (detencion == null)
            return Result<AnalisisDetencionDto>.Failure("NOT_FOUND", "Detención no encontrada.");

        return Result<AnalisisDetencionDto>.Success(await ArmarDtoAsync(_unitOfWork, detencion, usuarioId, roles, cancellationToken, await EditaCerradoAsync(roles, cancellationToken)));
    }

    public async Task<Result<AnalisisDetencionDto>> GuardarBorradorAsync(
        long detencionId,
        GuardarAnalisisRequest request,
        string usuarioId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default)
    {
        var cargada = await CargarEditableAsync(detencionId, usuarioId, roles, request.RowVersion, cancellationToken);
        if (cargada.IsFailure)
            return Propagar<AnalisisDetencionDto>(cargada);

        var detencion = cargada.Value!;
        var motivo = AnalisisFallaReglas.MotivoBorradorNoGuardable(
                detencion.EstadoActual, request.AccionesRealizadas, request.CausaFalla, request.PlanAccion)
            ?? ValidarLargos(request);
        if (motivo != null)
            return Result<AnalisisDetencionDto>.Failure("VALIDATION", motivo);

        if (detencion.EstadoActual == EstadoDetencion.REGISTRADA)
            detencion.CambiarEstado(EstadoDetencion.EN_SEGUIMIENTO, usuarioId, "Análisis iniciado");

        AplicarCampos(detencion, request, usuarioId);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Análisis de la detención {DetencionId} guardado como borrador por usuario {UsuarioId}",
            detencionId, usuarioId);

        return Result<AnalisisDetencionDto>.Success(await ArmarDtoAsync(_unitOfWork, detencion, usuarioId, roles, cancellationToken, await EditaCerradoAsync(roles, cancellationToken)));
    }

    public async Task<Result<AnalisisDetencionDto>> CerrarAsync(
        long detencionId,
        GuardarAnalisisRequest request,
        string usuarioId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default)
    {
        var cargada = await CargarEditableAsync(detencionId, usuarioId, roles, request.RowVersion, cancellationToken);
        if (cargada.IsFailure)
            return Propagar<AnalisisDetencionDto>(cargada);

        var detencion = cargada.Value!;
        var motivo = AnalisisFallaReglas.MotivoNoCerrable(request.AccionesRealizadas, request.CausaFalla)
            ?? ValidarLargos(request);
        if (motivo != null)
            return Result<AnalisisDetencionDto>.Failure("VALIDATION", motivo);

        detencion.CambiarEstado(EstadoDetencion.CERRADA, usuarioId, "Análisis cerrado");

        var ahora = DateTimeOffset.UtcNow;
        AplicarCampos(detencion, request, usuarioId);
        detencion.AnalisisPorUsuarioId = usuarioId;
        detencion.FechaHoraAnalisis = ahora;
        detencion.FechaHoraCierre = ahora;
        detencion.CerradoPorUsuarioId = usuarioId;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Análisis de la detención {DetencionId} cerrado por usuario {UsuarioId}",
            detencionId, usuarioId);

        return Result<AnalisisDetencionDto>.Success(await ArmarDtoAsync(_unitOfWork, detencion, usuarioId, roles, cancellationToken, await EditaCerradoAsync(roles, cancellationToken)));
    }

    public async Task<Result<MisPendientesDto>> ObtenerMisPendientesAsync(
        string usuarioId,
        IReadOnlyCollection<string> roles,
        string? responsableRol = null,
        string? responsableUsuarioId = null,
        CancellationToken cancellationToken = default)
    {
        var esAdministrador = roles.Contains(RolesSistema.Administrador);
        var hoy = HoraPlanta.Hoy(_zonaPlanta);

        // Sólo el administrador carga todas las abiertas (filtro por responsable y lista de responsables).
        // El resto recibe las suyas filtradas en SQL con la misma condición que el conteo.
        List<Detencion> visibles;
        var responsables = new List<ResponsableOpcionDto>();
        if (esAdministrador)
        {
            var abiertos = (await _unitOfWork.Detenciones.GetAnalisisAbiertosAsync(cancellationToken)).ToList();
            visibles = abiertos.Where(d => CoincideResponsable(d, responsableRol, responsableUsuarioId)).ToList();
            responsables = ObtenerResponsables(abiertos);
        }
        else
        {
            visibles = (await _unitOfWork.Detenciones.GetAnalisisAbiertosAsignadosAAsync(usuarioId, roles, cancellationToken)).ToList();
        }

        var cerradas = await _unitOfWork.Detenciones.GetAnalisisCerradosPorUsuarioAsync(
            usuarioId, LimiteCerradasPorUsuario, cancellationToken);

        var inicioMes = HoraPlanta.DesdeHoraDePared(new DateTime(hoy.Year, hoy.Month, 1), _zonaPlanta);
        var cerradasEsteMes = await _unitOfWork.Detenciones.CountAsync(d =>
            d.RequiereAnalisis
            && d.EstadoActual == EstadoDetencion.CERRADA
            && d.AnalisisPorUsuarioId == usuarioId
            && d.FechaHoraAnalisis >= inicioMes,
            cancellationToken);

        var veDeclaracion = DetencionCamaraReglas.VeDeclaracion(roles);
        var dto = new MisPendientesDto
        {
            EsAdministrador = esAdministrador,
            VeDeclaracion = veDeclaracion,
            VeAnalisis = AnalisisFallaReglas.MuestraAnalisis(usuarioId, roles, visibles),
            ParaAnalizar = visibles
                .Where(d => d.EstadoActual == EstadoDetencion.REGISTRADA)
                .Select(d => MapearPendiente(d, hoy))
                .ToList(),
            EnAnalisis = visibles
                .Where(d => d.EstadoActual == EstadoDetencion.EN_SEGUIMIENTO)
                .Select(d => MapearPendiente(d, hoy))
                .ToList(),
            CerradasPorMi = cerradas.Select(d => MapearPendiente(d, hoy)).ToList(),
            CerradasEsteMes = cerradasEsteMes,
            DemoraPromedioDias = visibles.Count == 0
                ? null
                : visibles.Average(d => (double)(hoy.DayNumber - d.TurnoProduccion.FechaProduccion.DayNumber)),
            Responsables = responsables
        };

        if (veDeclaracion)
            dto.ParaDeclarar = await ObtenerParaDeclararAsync(usuarioId, roles, cancellationToken);

        return Result<MisPendientesDto>.Success(dto);
    }

    public async Task<int> ContarPendientesAsync(
        string usuarioId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default)
    {
        var total = roles.Contains(RolesSistema.Administrador)
            ? await _unitOfWork.Detenciones.CountAsync(AnalisisFallaReglas.EstaAbiertoExpr, cancellationToken)
            : await _unitOfWork.Detenciones.CountAnalisisAbiertosParaAsync(usuarioId, roles, cancellationToken);

        if (DetencionCamaraReglas.VeDeclaracion(roles))
            total += await ContarParaDeclararAsync(usuarioId, roles, cancellationToken);

        return total;
    }

    public async Task<Result<SolucionesResultadoDto>> BuscarSolucionesAsync(
        BuscarSolucionesRequest filtro,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default)
    {
        var detenciones = await _unitOfWork.Detenciones.GetSolucionesAsync(
            filtro.Busqueda,
            filtro.LineaId,
            filtro.EquipoId,
            filtro.TipoFallaId,
            limite: LimiteSoluciones,
            cancellationToken: cancellationToken);

        var items = detenciones.Select(MapearSolucion).ToList();

        // Solo hace falta contar si se llenó el límite; si no, las fichas son todas las que hay.
        var total = items.Count < LimiteSoluciones
            ? items.Count
            : await _unitOfWork.Detenciones.ContarSolucionesAsync(
                filtro.Busqueda, filtro.LineaId, filtro.EquipoId, filtro.TipoFallaId, cancellationToken);

        return Result<SolucionesResultadoDto>.Success(new SolucionesResultadoDto
        {
            Total = total,
            Limite = LimiteSoluciones,
            Items = items,
            PuedeEditar = await EditaCerradoAsync(roles, cancellationToken)
        });
    }

    private async Task<Result<Detencion>> CargarEditableAsync(
        long detencionId,
        string usuarioId,
        IReadOnlyCollection<string> roles,
        byte[] rowVersion,
        CancellationToken cancellationToken)
    {
        var detencion = await _unitOfWork.Detenciones.GetByIdConAnalisisAsync(detencionId, cancellationToken);
        if (detencion == null)
            return Result<Detencion>.Failure("NOT_FOUND", "Detención no encontrada.");

        if (!AnalisisFallaReglas.PuedeEditar(detencion, usuarioId, roles))
            return Result<Detencion>.Failure("FORBIDDEN", "Solo el responsable del análisis o un administrador puede completarlo.");

        if (!detencion.RequiereAnalisis)
            return Result<Detencion>.Failure("VALIDATION", "Esta detención no requiere análisis.");

        if (detencion.EstadoActual is not (EstadoDetencion.REGISTRADA or EstadoDetencion.EN_SEGUIMIENTO))
            return Result<Detencion>.Failure("VALIDATION", "El análisis solo se puede completar mientras la detención está registrada o en análisis.");

        if (!detencion.RowVersion.SequenceEqual(rowVersion))
            return Result<Detencion>.Failure("CONCURRENCY", "Alguien guardó este análisis mientras lo editabas. Copiá tu texto, recargá la página y volvé a guardar.");

        return Result<Detencion>.Success(detencion);
    }

    private async Task<int> ContarParaDeclararAsync(string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken)
    {
        var lineasIds = await LineasParaDeclararAsync(usuarioId, roles, cancellationToken);
        if (lineasIds is { Length: 0 })
            return 0;

        return lineasIds == null
            ? await _unitOfWork.Detenciones.CountAsync(d => d.EstadoActual == EstadoDetencion.PENDIENTE_JUSTIFICACION, cancellationToken)
            : await _unitOfWork.Detenciones.CountAsync(
                d => d.EstadoActual == EstadoDetencion.PENDIENTE_JUSTIFICACION && lineasIds.Contains(d.LineaId),
                cancellationToken);
    }

    /// <summary>
    /// Pendientes de declaración (detenciones automáticas de la cámara) de las líneas del usuario; el administrador
    /// y el supervisor sin líneas asignadas ven todas. De la más vieja a la más nueva.
    /// </summary>
    private async Task<List<PendienteDeclaracionDto>> ObtenerParaDeclararAsync(
        string usuarioId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken)
    {
        var lineasIds = await LineasParaDeclararAsync(usuarioId, roles, cancellationToken);
        if (lineasIds is { Length: 0 })
            return new List<PendienteDeclaracionDto>();

        var pendientes = lineasIds == null
            ? await _unitOfWork.Detenciones.FindAsync(d => d.EstadoActual == EstadoDetencion.PENDIENTE_JUSTIFICACION, cancellationToken)
            : await _unitOfWork.Detenciones.FindAsync(
                d => d.EstadoActual == EstadoDetencion.PENDIENTE_JUSTIFICACION && lineasIds.Contains(d.LineaId),
                cancellationToken);

        return await MapearParaDeclararAsync(pendientes, cancellationToken);
    }

    /// <summary>
    /// T-1143 (2a) · Pendientes de declarar de OTROS turnos que ve el obligado a turno (sólo ver): las suyas de cualquier
    /// turno o día y las de sus líneas sin operador (<see cref="DetencionCamaraReglas.VePendienteDeOtroTurno"/>), sin las del
    /// turno actual (<paramref name="turnoActualId"/>, esas van en la lista de siempre). De la más vieja a la más nueva.
    /// </summary>
    public async Task<List<PendienteDeclaracionDto>> ObtenerPendientesDeOtrosTurnosAsync(
        string usuarioId,
        long turnoActualId,
        CancellationToken cancellationToken = default)
    {
        var lineas = await LineasDelUsuarioAsync(usuarioId, cancellationToken);
        var candidatas = await _unitOfWork.Detenciones.FindAsync(
            d => d.EstadoActual == EstadoDetencion.PENDIENTE_JUSTIFICACION
                 && d.TurnoProduccionId != turnoActualId
                 && (d.OperadorUsuarioId == usuarioId || (d.OperadorUsuarioId == null && lineas.Contains(d.LineaId))),
            cancellationToken);
        var visibles = candidatas
            .Where(d => DetencionCamaraReglas.VePendienteDeOtroTurno(d.OperadorUsuarioId, d.LineaId, usuarioId, lineas))
            .ToList();
        return await MapearParaDeclararAsync(visibles, cancellationToken);
    }

    public async Task<DeclaracionesLineaDto> ObtenerDeclaradasDeLineaAsync(
        string usuarioId,
        long? turnoActualId,
        DateOnly desde,
        DateOnly hasta,
        CancellationToken cancellationToken = default)
    {
        var lineas = await LineasDelUsuarioAsync(usuarioId, cancellationToken);
        var limite = DeclaracionesLineaReglas.FilasMaximas;
        var detenciones = (await _unitOfWork.Detenciones.GetDeclaradasDeLineasAsync(lineas, desde, hasta, turnoActualId, limite + 1, cancellationToken))
            .Where(d => DeclaracionesLineaReglas.Entra(d.EstadoActual, d.LineaId, d.TurnoProduccionId, lineas, turnoActualId))
            .ToList();
        return new DeclaracionesLineaDto
        {
            Desde = desde,
            Hasta = hasta,
            Limite = limite,
            HayMas = detenciones.Count > limite,
            Items = detenciones.Take(limite).Select(d => new DeclaracionLineaDto
            {
                DetencionId = d.DetencionId,
                Codigo = d.Codigo,
                Fecha = d.TurnoProduccion.FechaProduccion,
                LineaNombre = d.Linea?.Nombre ?? string.Empty,
                TurnoNombre = d.TurnoProduccion.Turno?.Nombre ?? string.Empty,
                OperadorUsuarioId = d.OperadorUsuarioId,
                FechaHoraParada = d.FechaHoraParada,
                FechaHoraArranque = d.FechaHoraArranque,
                MinutosEfectivos = d.MinutosEfectivos,
                EquipoNombre = d.Equipo?.Nombre,
                TipoFallaNombre = d.TipoFalla?.Nombre,
                DetalleFallaNombre = d.DetalleFalla?.Nombre,
                Descripcion = d.Descripcion,
                EstadoActual = d.EstadoActual.ToString(),
                EstadoActualDescripcion = d.EstadoActual.ObtenerDescripcion()
            }).ToList()
        };
    }

    private async Task<List<PendienteDeclaracionDto>> MapearParaDeclararAsync(IEnumerable<Detencion> pendientes, CancellationToken cancellationToken)
    {
        var nombresLineas = (await _unitOfWork.Lineas.GetAllAsync(cancellationToken))
            .ToDictionary(l => l.LineaId, l => l.Nombre);
        var nombresTurnos = (await _unitOfWork.Turnos.GetAllAsync(cancellationToken))
            .ToDictionary(t => t.TurnoId, t => t.Nombre);
        var camaras = (await _unitOfWork.Camaras.GetAllAsync(cancellationToken))
            .ToDictionary(c => c.CamaraId, c => c.Codigo);

        return pendientes
            .OrderBy(d => d.TurnoProduccion.FechaProduccion)
            .ThenBy(d => d.DetencionId)
            .Select(d => new PendienteDeclaracionDto
            {
                DetencionId = d.DetencionId,
                Codigo = d.Codigo,
                Fecha = d.TurnoProduccion.FechaProduccion,
                LineaNombre = nombresLineas.GetValueOrDefault(d.LineaId, string.Empty),
                TurnoNombre = nombresTurnos.GetValueOrDefault(d.TurnoProduccion.TurnoId, string.Empty),
                FechaHoraParada = d.FechaHoraParada,
                FechaHoraArranque = d.FechaHoraArranque,
                FechaHoraArranqueDetectada = d.FechaHoraArranqueDetectada,
                OrigenRegistro = d.OrigenRegistro.ToString(),
                CamaraCodigo = d.CamaraId is { } c ? camaras.GetValueOrDefault(c) : null,
                MinutosEfectivos = d.MinutosEfectivos,
                EstadoActualDescripcion = d.EstadoActual.ObtenerDescripcion(),
                SegundosDetectados = DetencionCamaraReglas.SegundosDetectados(d, d.TurnoProduccion, DateTimeOffset.UtcNow),
                ParadaEnCurso = d.FechaHoraArranqueDetectada == null && d.TurnoProduccion is not { EstaCerrado: true },
                VieneDelTurnoAnterior = d.VieneDelTurnoAnterior,
                SinOperador = d.OperadorUsuarioId == null
            })
            .ToList();
    }

    /// <summary>Líneas cuyas pendientes de declaración ve el usuario; null = todas.</summary>
    private async Task<int[]?> LineasParaDeclararAsync(string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken)
    {
        var lineas = await LineasDelUsuarioAsync(usuarioId, cancellationToken);
        return DetencionCamaraReglas.VeTodasLasLineasParaDeclarar(roles, lineas.Length) ? null : lineas;
    }

    private Task<int[]> LineasDelUsuarioAsync(string usuarioId, CancellationToken cancellationToken) =>
        _unitOfWork.OperadoresLinea.GetLineaIdsAsync(usuarioId, cancellationToken);

    /// <summary>
    /// DTO del análisis a partir de una detención ya cargada con GetByIdConAnalisisAsync.
    /// AnalisisEdicionService lo usa después de guardar, sin volver a leer la detención.
    /// </summary>
    /// <summary>"Corregir análisis cerrado" (T-802): permiso configurable; sin request, la regla por rol (administrador y supervisor).</summary>
    private Task<bool> EditaCerradoAsync(IReadOnlyCollection<string> roles, CancellationToken cancellationToken) =>
        _permisos.PermiteAsync(Opciones.DetencionesAnalisisCerrado, AccionPermiso.Modificar,
            () => AnalisisEdicionReglas.PuedeEditarCerrado(roles), cancellationToken);

    internal static async Task<AnalisisDetencionDto> ArmarDtoAsync(
        IUnitOfWork unitOfWork,
        Detencion detencion,
        string usuarioId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken,
        bool? puedeEditarCerrado = null)
    {
        var editaCerrado = puedeEditarCerrado ?? AnalisisEdicionReglas.PuedeEditarCerrado(roles);
        var dto = new AnalisisDetencionDto
        {
            DetencionId = detencion.DetencionId,
            Codigo = detencion.Codigo,
            EstadoActual = detencion.EstadoActual.ToString(),
            EstadoActualDescripcion = detencion.EstadoActual.ObtenerDescripcion(),
            RequiereAnalisis = detencion.RequiereAnalisis,
            TipoFallaNombre = detencion.TipoFalla?.Nombre,
            ResponsableRol = detencion.ResponsableRol,
            ResponsableUsuarioId = detencion.ResponsableUsuarioId,
            ResponsableNombre = NombreResponsableRol(detencion),
            AccionesRealizadas = detencion.AccionesRealizadas,
            CausaFalla = detencion.CausaFalla,
            PlanAccion = detencion.PlanAccion,
            AnalisisPorUsuarioId = detencion.AnalisisPorUsuarioId,
            FechaHoraAnalisis = detencion.FechaHoraAnalisis,
            PuedeEditar = detencion.RequiereAnalisis
                && (detencion.EstadoActual == EstadoDetencion.REGISTRADA || detencion.EstadoActual == EstadoDetencion.EN_SEGUIMIENTO)
                && AnalisisFallaReglas.PuedeEditar(detencion, usuarioId, roles),
            PuedeEditarCerrado = detencion.EstadoActual == EstadoDetencion.CERRADA
                && editaCerrado,
            PuedeAdjuntar = AnalisisEdicionReglas.PuedeAdjuntar(detencion, usuarioId, roles, editaCerrado),
            Adjuntos = detencion.AdjuntosAnalisis
                .OrderBy(a => a.AnalisisAdjuntoId)
                .Select(MapearAdjunto)
                .ToList(),
            Cambios = detencion.CambiosAnalisis
                .OrderByDescending(c => c.FechaHora)
                .ThenByDescending(c => c.AnalisisCambioId)
                .Select(MapearCambio)
                .ToList(),
            RowVersion = detencion.RowVersion
        };

        if (detencion.ReglaAnalisisId.HasValue)
        {
            var regla = await unitOfWork.ReglasAnalisis.GetByIdAsync(detencion.ReglaAnalisisId.Value, cancellationToken);
            dto.MinutosMinimosRegla = regla?.MinutosMinimos;
        }

        // Fallas parecidas: mismo equipo; si la falla no tiene equipo, mismo tipo de falla.
        if (detencion.EquipoId.HasValue || detencion.TipoFallaId.HasValue)
        {
            var parecidas = await unitOfWork.Detenciones.GetSolucionesAsync(
                equipoId: detencion.EquipoId,
                tipoFallaId: detencion.EquipoId.HasValue ? null : detencion.TipoFallaId,
                excluirDetencionId: detencion.DetencionId,
                limite: LimiteFallasParecidas,
                cancellationToken: cancellationToken);

            dto.FallasParecidas = parecidas.Select(MapearSolucion).ToList();
        }

        return dto;
    }

    private static void AplicarCampos(Detencion detencion, GuardarAnalisisRequest request, string usuarioId)
    {
        detencion.AccionesRealizadas = Limpiar(request.AccionesRealizadas);
        detencion.CausaFalla = Limpiar(request.CausaFalla);
        detencion.PlanAccion = Limpiar(request.PlanAccion);
        detencion.ModificadoPorUsuarioId = usuarioId;
    }

    internal static string? ValidarLargos(GuardarAnalisisRequest request)
    {
        if ((request.AccionesRealizadas?.Length ?? 0) > LongitudMaximaSolucion)
            return $"La solución no puede superar {LongitudMaximaSolucion} caracteres.";

        if ((request.CausaFalla?.Length ?? 0) > LongitudMaximaCausaYPlan)
            return $"La causa no puede superar {LongitudMaximaCausaYPlan} caracteres.";

        if ((request.PlanAccion?.Length ?? 0) > LongitudMaximaCausaYPlan)
            return $"El plan de acción no puede superar {LongitudMaximaCausaYPlan} caracteres.";

        return null;
    }

    internal static string? Limpiar(string? texto) =>
        string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();

    private static bool CoincideResponsable(Detencion detencion, string? responsableRol, string? responsableUsuarioId)
    {
        if (responsableRol == null && responsableUsuarioId == null)
            return true;

        return (responsableRol != null && detencion.ResponsableRol == responsableRol)
            || (responsableUsuarioId != null && detencion.ResponsableUsuarioId == responsableUsuarioId);
    }

    private static List<ResponsableOpcionDto> ObtenerResponsables(IEnumerable<Detencion> abiertos)
    {
        var roles = abiertos
            .Where(d => d.ResponsableRol != null)
            .Select(d => d.ResponsableRol!)
            .Distinct()
            .OrderBy(r => r)
            .Select(r => new ResponsableOpcionDto { Rol = r, Nombre = NombreRol(r) });

        // El nombre del usuario lo completa la API, que tiene acceso a los usuarios.
        var usuarios = abiertos
            .Where(d => d.ResponsableUsuarioId != null)
            .Select(d => d.ResponsableUsuarioId!)
            .Distinct()
            .Select(u => new ResponsableOpcionDto { UsuarioId = u });

        return roles.Concat(usuarios).ToList();
    }

    private static string Capitalizar(string texto) =>
        texto.Length == 0 ? texto : char.ToUpperInvariant(texto[0]) + texto[1..].ToLowerInvariant();

    private static string NombreRol(string rol) => Capitalizar(rol);

    /// <summary>
    /// Responsable por rol. Si el responsable es un usuario, el nombre lo completa la API (ver AnalisisController).
    /// </summary>
    private static string? NombreResponsableRol(Detencion detencion) =>
        detencion.ResponsableUsuarioId == null && detencion.ResponsableRol != null
            ? NombreRol(detencion.ResponsableRol)
            : null;

    private static PendienteAnalisisDto MapearPendiente(Detencion detencion, DateOnly hoy) => new()
    {
        DetencionId = detencion.DetencionId,
        Codigo = detencion.Codigo,
        Fecha = detencion.TurnoProduccion.FechaProduccion,
        LineaNombre = detencion.Linea?.Nombre ?? string.Empty,
        EquipoNombre = detencion.Equipo?.Nombre,
        EquipoCritico = detencion.Equipo?.Critico ?? false,
        TipoFallaNombre = detencion.TipoFalla?.Nombre,
        MinutosEfectivos = detencion.MinutosEfectivos,
        EstadoActual = detencion.EstadoActual.ToString(),
        EstadoActualDescripcion = detencion.EstadoActual.ObtenerDescripcion(),
        EstadoAnalisisDescripcion = detencion.ObtenerDescripcionAnalisis(),
        DiasEsperando = AnalisisFallaReglas.EstaAbierto(detencion)
            ? hoy.DayNumber - detencion.TurnoProduccion.FechaProduccion.DayNumber
            : null,
        ResponsableRol = detencion.ResponsableRol,
        ResponsableUsuarioId = detencion.ResponsableUsuarioId,
        ResponsableNombre = NombreResponsableRol(detencion),
        AnalisisPorUsuarioId = detencion.AnalisisPorUsuarioId,
        FechaHoraAnalisis = detencion.FechaHoraAnalisis
    };

    private static SolucionDto MapearSolucion(Detencion detencion) => new()
    {
        DetencionId = detencion.DetencionId,
        Codigo = detencion.Codigo,
        Fecha = detencion.TurnoProduccion.FechaProduccion,
        LineaNombre = detencion.Linea?.Nombre ?? string.Empty,
        EquipoNombre = detencion.Equipo?.Nombre,
        TipoFallaNombre = detencion.TipoFalla?.Nombre,
        MinutosEfectivos = detencion.MinutosEfectivos,
        Descripcion = detencion.Descripcion,
        AccionesRealizadas = detencion.AccionesRealizadas,
        CausaFalla = detencion.CausaFalla,
        PlanAccion = detencion.PlanAccion,
        AnalisisPorUsuarioId = detencion.AnalisisPorUsuarioId,
        FechaHoraAnalisis = detencion.FechaHoraAnalisis,
        Adjuntos = detencion.AdjuntosAnalisis
            .OrderBy(a => a.AnalisisAdjuntoId)
            .Select(MapearAdjunto)
            .ToList(),
        RowVersion = detencion.RowVersion
    };

    internal static AdjuntoAnalisisDto MapearAdjunto(AnalisisAdjunto adjunto) => new()
    {
        AnalisisAdjuntoId = adjunto.AnalisisAdjuntoId,
        DetencionId = adjunto.DetencionId,
        NombreOriginal = adjunto.NombreOriginal,
        ContentType = adjunto.ContentType,
        TamanoBytes = adjunto.TamanoBytes,
        UsuarioId = adjunto.UsuarioId,
        FechaHora = adjunto.FechaHora
    };

    private static AnalisisCambioDto MapearCambio(AnalisisCambio cambio) => new()
    {
        Campo = cambio.Campo,
        CampoDescripcion = cambio.Campo switch
        {
            AnalisisCambio.CampoSolucion => "Solución",
            AnalisisCambio.CampoCausa => "Causa de falla",
            AnalisisCambio.CampoPlanAccion => "Plan de acción",
            AnalisisCambio.CampoFoto => "Foto agregada",
            _ => cambio.Campo
        },
        ValorAnterior = cambio.ValorAnterior,
        ValorNuevo = cambio.ValorNuevo,
        UsuarioId = cambio.UsuarioId,
        FechaHora = cambio.FechaHora
    };

    private static Result<T> Propagar<T>(Result origen) =>
        Result<T>.Failure(origen.ErrorCode ?? "ERROR", origen.ErrorMessage ?? "Error desconocido.");
}
