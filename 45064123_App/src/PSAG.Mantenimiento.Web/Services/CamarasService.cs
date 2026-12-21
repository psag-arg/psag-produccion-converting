using System.Net.Http.Json;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Services;

/// <summary>Maestro de cámaras (api/camaras, T-798 etapa 4; grabadores y modelos de calidad desde el script 46).</summary>
public interface ICamarasService
{
    Task<List<CamaraDto>> GetCamarasAsync(int? lineaId = null, bool incluirInactivas = false);
    Task<(CamaraDto? Camara, string? Error)> GuardarAsync(CamaraDto camara);
    Task<(CamaraDto? Camara, string? Error)> DesactivarAsync(int camaraId);
    Task<List<GrabadorDto>> GetGrabadoresAsync(bool incluirInactivos = false);
    Task<(GrabadorDto? Grabador, string? Error)> GuardarGrabadorAsync(GrabadorDto grabador);
    Task<List<ModeloCalidadDto>> GetModelosCalidadAsync();

    /// <summary>T-1143 (punto 3): combinaciones de método y magnitud validadas (las decide la API).</summary>
    Task<List<CombinacionMagnitudDto>> GetCombinacionesAsync();

    // Clip de calibración (script 47)
    Task<(ClipCalibracionDto? Clip, string? Error)> PedirClipAsync(int camaraId, DateTimeOffset? desde, int segundos);
    Task<ClipCalibracionDto?> GetClipEstadoAsync(int camaraId);
    Task<byte[]?> GetClipAsync(int camaraId);

    // Vista casi en vivo: la última foto (y avisa que alguien mira)
    Task<(VistaEnVivoDto? Vista, string? Error)> GetEnVivoAsync(int camaraId, long? versionQueYaTiene = null);
}

public class CamarasService : ICamarasService
{
    private const string Base = "api/camaras";
    private readonly HttpClient _httpClient;

    public CamarasService(HttpClient httpClient) => _httpClient = httpClient;

    public async Task<List<CamaraDto>> GetCamarasAsync(int? lineaId = null, bool incluirInactivas = false)
    {
        var url = $"{Base}?incluirInactivas={(incluirInactivas ? "true" : "false")}" + (lineaId.HasValue ? $"&lineaId={lineaId}" : "");
        var response = await _httpClient.GetAsync(url);
        await ApiErrores.AsegurarExitoAsync(response);
        return await response.Content.ReadFromJsonAsync<List<CamaraDto>>() ?? [];
    }

    public async Task<(CamaraDto? Camara, string? Error)> GuardarAsync(CamaraDto c)
    {
        var cuerpo = new
        {
            c.Codigo, c.Nombre, c.LineaId, c.EquipoId,
            c.GrabadorId, c.NumeroCanalGrabador, c.StreamGrabador, c.RutaRtsp,
            c.DetectaParadas, c.CreaDetenciones, c.UmbralDetencionSegundos,
            c.Cuenta, c.Magnitud, c.MetodoDeteccion, c.CantidadCarriles, c.CuentaProduccionOficial,
            c.ControlaCalidad, c.ModeloCalidadId,
            c.Calibracion,
            ReemplazarCalibracion = true,   // la pantalla manda siempre la calibración completa (null = la del servicio)
            c.Habilitada, c.Activo
        };
        var response = c.CamaraId == 0
            ? await _httpClient.PostAsJsonAsync(Base, cuerpo)
            : await _httpClient.PutAsJsonAsync($"{Base}/{c.CamaraId}", cuerpo);
        return await LeerAsync<CamaraDto>(response, "No se pudo guardar la cámara");
    }

    public async Task<(CamaraDto? Camara, string? Error)> DesactivarAsync(int camaraId) =>
        await LeerAsync<CamaraDto>(await _httpClient.PostAsync($"{Base}/{camaraId}/desactivar", null), "No se pudo desactivar la cámara");

    public async Task<List<GrabadorDto>> GetGrabadoresAsync(bool incluirInactivos = false)
    {
        var response = await _httpClient.GetAsync($"{Base}/grabadores?incluirInactivos={(incluirInactivos ? "true" : "false")}");
        await ApiErrores.AsegurarExitoAsync(response);
        return await response.Content.ReadFromJsonAsync<List<GrabadorDto>>() ?? [];
    }

    public async Task<(GrabadorDto? Grabador, string? Error)> GuardarGrabadorAsync(GrabadorDto g)
    {
        // La clave sólo viaja si se escribió una nueva (vacía = no se cambia); nunca se lee de la API.
        var cuerpo = new
        {
            g.Codigo, g.Nombre, g.Tipo, g.Host, g.PuertoRtsp, g.Credencial, g.Usuario,
            Clave = string.IsNullOrEmpty(g.Clave) ? null : g.Clave,
            g.BorrarClave,
            PlantillaRutaRtsp = g.EsDvr ? g.PlantillaRutaRtsp : null,
            g.Activo
        };
        var response = g.GrabadorId == 0
            ? await _httpClient.PostAsJsonAsync($"{Base}/grabadores", cuerpo)
            : await _httpClient.PutAsJsonAsync($"{Base}/grabadores/{g.GrabadorId}", cuerpo);
        return await LeerAsync<GrabadorDto>(response, "No se pudo guardar el grabador");
    }

    public async Task<List<ModeloCalidadDto>> GetModelosCalidadAsync()
    {
        var response = await _httpClient.GetAsync($"{Base}/modelos-calidad");
        await ApiErrores.AsegurarExitoAsync(response);
        return await response.Content.ReadFromJsonAsync<List<ModeloCalidadDto>>() ?? [];
    }

    public async Task<List<CombinacionMagnitudDto>> GetCombinacionesAsync()
    {
        var response = await _httpClient.GetAsync($"{Base}/combinaciones");
        await ApiErrores.AsegurarExitoAsync(response);
        return await response.Content.ReadFromJsonAsync<List<CombinacionMagnitudDto>>() ?? [];
    }

    public async Task<(ClipCalibracionDto? Clip, string? Error)> PedirClipAsync(int camaraId, DateTimeOffset? desde, int segundos) =>
        await LeerAsync<ClipCalibracionDto>(await _httpClient.PostAsJsonAsync($"{Base}/{camaraId}/clip", new { desde, segundos }), "No se pudo pedir el video");

    public async Task<ClipCalibracionDto?> GetClipEstadoAsync(int camaraId)
    {
        var response = await _httpClient.GetAsync($"{Base}/{camaraId}/clip/estado");
        await ApiErrores.AsegurarExitoAsync(response);
        return await response.Content.ReadFromJsonAsync<ClipCalibracionDto>();
    }

    public async Task<byte[]?> GetClipAsync(int camaraId)
    {
        var response = await _httpClient.GetAsync($"{Base}/{camaraId}/clip");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        await ApiErrores.AsegurarExitoAsync(response);
        return await response.Content.ReadAsByteArrayAsync();
    }

    public async Task<(VistaEnVivoDto? Vista, string? Error)> GetEnVivoAsync(int camaraId, long? versionQueYaTiene = null) =>
        await LeerAsync<VistaEnVivoDto>(await _httpClient.GetAsync($"{Base}/{camaraId}/vivo" + (versionQueYaTiene is { } v ? $"?version={v}" : "")),
            "No se pudo ver la cámara en vivo");

    private static async Task<(T? Valor, string? Error)> LeerAsync<T>(HttpResponseMessage response, string mensajeGenerico)
    {
        var (success, error) = await ApiErrores.ResultadoAsync(response, mensajeGenerico);
        return success ? (await response.Content.ReadFromJsonAsync<T>(), null) : (default, error);
    }
}
