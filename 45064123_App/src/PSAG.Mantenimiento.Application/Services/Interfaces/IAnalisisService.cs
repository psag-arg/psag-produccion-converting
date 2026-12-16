using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.Analisis;

namespace PSAG.Mantenimiento.Application.Services.Interfaces;

/// <summary>
/// Identificación de fallas: análisis de una detención, bandeja de pendientes y base de soluciones.
/// Los permisos se validan acá, no solo en la UI.
/// </summary>
public interface IAnalisisService
{
    Task<Result<AnalisisDetencionDto>> ObtenerAsync(
        long detencionId,
        string usuarioId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default);

    Task<Result<AnalisisDetencionDto>> GuardarBorradorAsync(
        long detencionId,
        GuardarAnalisisRequest request,
        string usuarioId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default);

    Task<Result<AnalisisDetencionDto>> CerrarAsync(
        long detencionId,
        GuardarAnalisisRequest request,
        string usuarioId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default);

    Task<Result<MisPendientesDto>> ObtenerMisPendientesAsync(
        string usuarioId,
        IReadOnlyCollection<string> roles,
        string? responsableRol = null,
        string? responsableUsuarioId = null,
        CancellationToken cancellationToken = default);

    /// <summary>T-1143 (2a): pendientes de declarar de otros turnos que ve el obligado a turno (sólo ver).</summary>
    Task<List<PendienteDeclaracionDto>> ObtenerPendientesDeOtrosTurnosAsync(
        string usuarioId,
        long turnoActualId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// T-1143 (2c): detenciones declaradas de las líneas asignadas del usuario, de turnos que no son el actual suyo
    /// (<paramref name="turnoActualId"/>), con fecha de producción en [desde, hasta] (sólo lectura). Sin nombres de operador
    /// (los completa el controller).
    /// </summary>
    Task<DeclaracionesLineaDto> ObtenerDeclaradasDeLineaAsync(
        string usuarioId,
        long? turnoActualId,
        DateOnly desde,
        DateOnly hasta,
        CancellationToken cancellationToken = default);

    Task<int> ContarPendientesAsync(
        string usuarioId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default);

    Task<Result<SolucionesResultadoDto>> BuscarSolucionesAsync(
        BuscarSolucionesRequest filtro,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default);
}
