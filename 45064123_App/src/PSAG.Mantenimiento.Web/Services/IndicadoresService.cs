using System.Globalization;
using System.Net.Http.Json;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Services;

/// <summary>T-798 etapa 5: presupuesto vs. real (api/indicadores). Reemplaza la "eficiencia por cámara" de la etapa 4.</summary>
public interface IIndicadoresService
{
    /// <summary>Presupuesto vs. real entre dos fechas de producción, agrupado por turno, dia, producto o linea.</summary>
    /// <remarks>T-1143 (N6a): sin fechas (null), la API usa AYER en hora de planta y devuelve el Desde/Hasta usado.</remarks>
    Task<PresupuestoRealDto> GetProduccionAsync(DateOnly? desde, DateOnly? hasta, int? lineaId = null, int? productoMaestroId = null, string agrupar = "turno");

    /// <summary>Detalle de un turno de producción (tramos, objetivo, real, eficiencia, paradas que cuentan). Lanza si la API falla.</summary>
    Task<IndicadoresTurnoDto> GetTurnoAsync(long turnoProduccionId);

    /// <summary>T-1143 (N6c): el Excel de Presupuesto vs. real (hojas Turnos y Detenciones). Lanza si la API falla.</summary>
    Task<byte[]> DescargarProduccionXlsxAsync(DateOnly desde, DateOnly hasta, int? lineaId = null);

    /// <summary>T-1143 (N6d): el detalle de cada turno del filtro, para imprimir (con el tope de la API). Lanza si la API falla.</summary>
    Task<TurnosIndicadoresDto> GetTurnosAsync(DateOnly? desde, DateOnly? hasta, int? lineaId = null);
}

public class IndicadoresService : IIndicadoresService
{
    private readonly HttpClient _httpClient;

    public IndicadoresService(HttpClient httpClient) => _httpClient = httpClient;

    private static string Fecha(DateOnly f) => f.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public async Task<PresupuestoRealDto> GetProduccionAsync(DateOnly? desde, DateOnly? hasta, int? lineaId = null, int? productoMaestroId = null, string agrupar = "turno")
    {
        var query = new List<string> { $"agrupar={Uri.EscapeDataString(agrupar)}" };
        if (desde is { } d) query.Add($"desde={Fecha(d)}");
        if (hasta is { } h) query.Add($"hasta={Fecha(h)}");
        if (lineaId.HasValue) query.Add($"lineaId={lineaId}");
        if (productoMaestroId.HasValue) query.Add($"productoMaestroId={productoMaestroId}");
        var response = await _httpClient.GetAsync("api/indicadores/produccion?" + string.Join("&", query));
        await ApiErrores.AsegurarExitoAsync(response);
        return await response.Content.ReadFromJsonAsync<PresupuestoRealDto>() ?? new PresupuestoRealDto { Desde = desde ?? default, Hasta = hasta ?? default };
    }

    public async Task<byte[]> DescargarProduccionXlsxAsync(DateOnly desde, DateOnly hasta, int? lineaId = null)
    {
        var query = $"desde={Fecha(desde)}&hasta={Fecha(hasta)}" + (lineaId.HasValue ? $"&lineaId={lineaId}" : "");
        var response = await _httpClient.GetAsync("api/indicadores/produccion/xlsx?" + query);
        await ApiErrores.AsegurarExitoAsync(response);
        return await response.Content.ReadAsByteArrayAsync();
    }

    public async Task<TurnosIndicadoresDto> GetTurnosAsync(DateOnly? desde, DateOnly? hasta, int? lineaId = null)
    {
        var query = new List<string>();
        if (desde is { } d) query.Add($"desde={Fecha(d)}");
        if (hasta is { } h) query.Add($"hasta={Fecha(h)}");
        if (lineaId.HasValue) query.Add($"lineaId={lineaId}");
        var response = await _httpClient.GetAsync("api/indicadores/turnos" + (query.Count > 0 ? "?" + string.Join("&", query) : ""));
        await ApiErrores.AsegurarExitoAsync(response);
        return await response.Content.ReadFromJsonAsync<TurnosIndicadoresDto>() ?? new TurnosIndicadoresDto();
    }

    public async Task<IndicadoresTurnoDto> GetTurnoAsync(long turnoProduccionId)
    {
        var response = await _httpClient.GetAsync($"api/indicadores/turno/{turnoProduccionId}");
        await ApiErrores.AsegurarExitoAsync(response);
        return await response.Content.ReadFromJsonAsync<IndicadoresTurnoDto>() ?? new IndicadoresTurnoDto();
    }
}
