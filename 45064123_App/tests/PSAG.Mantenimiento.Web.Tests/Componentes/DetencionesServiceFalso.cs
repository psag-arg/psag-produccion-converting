using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Services;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>T-1143 · bUnit: IDetencionesService de prueba; sólo responde el detalle (lo demás no se usa en estos tests).</summary>
public sealed class DetencionesServiceFalso : IDetencionesService
{
    public Dictionary<long, DetencionDetalleDto> Detalles { get; } = [];
    public HashSet<long> Prohibidas { get; } = [];
    public List<long> Pedidas { get; } = [];

    public Task<DetencionDetalleDto?> GetDetencionAsync(long id)
    {
        Pedidas.Add(id);
        if (Prohibidas.Contains(id))
            throw new HttpRequestException("Forbidden", null, System.Net.HttpStatusCode.Forbidden);
        return Task.FromResult(Detalles.GetValueOrDefault(id));
    }

    public Task<PagedResult<DetencionDto>> GetDetencionesAsync(int page = 1, int pageSize = 10, int? lineaId = null, string? estado = null) => throw new NotSupportedException();
    public Task<PagedResult<DetencionDto>> GetDetencionesConFiltrosAsync(DetencionFiltroRequest filtro) => throw new NotSupportedException();
    public Task<byte[]?> ExportarExcelAsync(DetencionFiltroRequest filtro) => throw new NotSupportedException();
    public Task<(CrearDetencionResponse? Detencion, string? Error)> CrearDetencionAsync(CrearDetencionRequest request) => throw new NotSupportedException();
    public Task<(bool Success, string? Error)> ActualizarDetencionAsync(long id, ActualizarDetencionRequest request) => throw new NotSupportedException();
    public Task<bool> PrevisualizarAnalisisAsync(CrearDetencionRequest request) => throw new NotSupportedException();
    public Task<bool> EliminarDetencionAsync(long id, string motivo) => throw new NotSupportedException();
    public Task<bool> RestaurarDetencionAsync(long id) => throw new NotSupportedException();
    public Task<(bool Success, string? Error)> CerrarDetencionAsync(long id, CerrarDetencionRequest request) => throw new NotSupportedException();
    public Task<List<DetencionDto>> GetDetencionesAbiertasAsync(int? lineaId = null) => throw new NotSupportedException();
    public Task<ResumenTurnoResponse> GetResumenTurnoAsync(int? lineaId = null) => throw new NotSupportedException();
    public Task<List<DetencionSuperpuestaDto>> GetSuperpuestasAsync(int lineaId, DateOnly fecha, TimeOnly horaInicio, TimeOnly horaFin) => throw new NotSupportedException();
}
