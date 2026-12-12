using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.ConteoCamara.Salida;
using PSAG.Mantenimiento.ConteoCamara.Video;

namespace PSAG.Mantenimiento.ConteoCamara.Clips;

/// <summary>Un clip pedido desde Maestros → Cámaras (espejo de ClipPendienteDto de la API, script 47).</summary>
public sealed class ClipPendiente
{
    public string Codigo { get; set; } = string.Empty;
    public Guid PedidoId { get; set; }
    public int Segundos { get; set; }
    public string RutaRtsp { get; set; } = string.Empty;
    public int? Canal { get; set; }
    public GrabadorRemoto? Grabador { get; set; }
    public bool EnVivo { get; set; }
}

/// <summary>
/// Clips para calibrar cámaras (script 47). El servicio es el único que tiene las credenciales del grabador: cada
/// <see cref="SegundosEntreConsultas"/> pregunta a la API si hay pedidos, baja cada uno con ffmpeg (H.264, 960 px de
/// ancho, 10 cuadros/s, sin audio: lo reproduce cualquier navegador) y lo sube. De a uno por vez, con tiempo máximo.
/// Si algo falla, le avisa a la API el motivo (sin credenciales ni rutas).
/// </summary>
public sealed partial class CapturadorClips
{
    public const string RutaPendientes = "api/camaras/configuracion/clips";
    public const int SegundosEntreConsultas = 10;

    /// <summary>Una API de antes del script 47 no tiene el endpoint (404): se vuelve a preguntar cada 5 minutos.</summary>
    public const int SegundosSinEndpoint = 300;

    private const int AnchoClip = 960;
    public const int PedidosALaVez = 3;
    private const int CuadrosPorSegundo = 10;

    private readonly IReadOnlyList<OpcionesConteo> _locales;
    private readonly OpcionesConteo _base;
    private readonly OpcionesApi _api;
    private readonly HttpClient _http;
    private readonly ILogger _logger;

    public CapturadorClips(IReadOnlyList<OpcionesConteo> locales, OpcionesConteo baseComun, OpcionesApi api, HttpClient http, ILogger logger)
    {
        _locales = locales;
        _base = baseComun;
        _api = api;
        _http = http;
        _logger = logger;
    }

    public async Task CorrerAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_api.ClaveIngesta))
        {
            _logger.LogWarning("Sin ConteoCamara:Api:ClaveIngesta no se atienden los pedidos de clips de calibración");
            return;
        }
        while (!ct.IsCancellationRequested)
        {
            var espera = TimeSpan.FromSeconds(SegundosEntreConsultas);
            try
            {
                var (pendientes, hayEndpoint) = await PendientesAsync(ct);
                if (!hayEndpoint)
                    espera = TimeSpan.FromSeconds(SegundosSinEndpoint);
                // Hasta 3 a la vez: con varios pedidos juntos ninguno espera a los otros (y el grabador no se carga de más).
                await Parallel.ForEachAsync(pendientes, new ParallelOptions { MaxDegreeOfParallelism = PedidosALaVez, CancellationToken = ct },
                    async (clip, c) => await AtenderAsync(clip, c));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.LogWarning("Clips de calibración: no se pudo consultar la API ({Mensaje})", ex.Message);
            }
            try { await Task.Delay(espera, ct); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task<(List<ClipPendiente> Lista, bool HayEndpoint)> PendientesAsync(CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Get, RutaPendientes);
        pedido.Headers.Add(PublicadorApi.HeaderClave, _api.ClaveIngesta);
        using var respuesta = await _http.SendAsync(pedido, ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return ([], false);
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<List<ClipPendiente>>(LoteConteo.Json, ct) ?? [], true);
    }

    /// <summary>Baja, sube y limpia. Nunca tira: un clip que falla no frena a los demás ni al conteo.</summary>
    public async Task AtenderAsync(ClipPendiente clip, CancellationToken ct)
    {
        var carpeta = Path.Combine(Path.IsPathRooted(_api.CarpetaPendientes) ? _api.CarpetaPendientes
            : Path.Combine(AppContext.BaseDirectory, _api.CarpetaPendientes), "clips");
        Directory.CreateDirectory(carpeta);
        var archivo = Path.Combine(carpeta, clip.PedidoId.ToString("N") + ".mp4");
        _logger.LogInformation("Clip de calibración de {Camara}: bajando {Segundos} s {Cuando}", clip.Codigo, clip.Segundos, clip.EnVivo ? "en vivo" : "de la grabación");
        try
        {
            var fuente = Fuente(clip);
            var credenciales = CredencialesNvr.De(fuente);   // las de Maestros o el .env, con el host del grabador (T-1150)
            var url = credenciales.UrlRtsp(fuente.PuertoRtsp, clip.RutaRtsp);
            var (ancho, alto) = await GrabarAsync(FuenteFfmpeg.ResolverFfmpeg(fuente.RutaFfmpeg), url, clip.Segundos, archivo, credenciales.Ocultar, ct);
            await SubirAsync(clip, archivo, ancho, alto, ct);
            _logger.LogInformation("Clip de calibración de {Camara} subido ({Bytes} bytes, imagen original {Ancho}x{Alto})",
                clip.Codigo, new FileInfo(archivo).Length, ancho, alto);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning("Clip de calibración de {Camara}: {Mensaje}", clip.Codigo, ex.Message);
            await AvisarErrorAsync(clip, MensajeParaLaWeb(ex), ct);
        }
        finally
        {
            try { if (File.Exists(archivo)) File.Delete(archivo); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Fuente de la cámara para el clip: la base (calibración local o sección común), el grabador de Maestros si lo
    /// tiene y siempre la ruta que armó la API (en vivo o de la grabación), validada.
    /// </summary>
    public OpcionesFuente Fuente(ClipPendiente clip)
    {
        if (clip.Segundos is < 5 or > 60)
            throw new InvalidOperationException("La duración del clip va de 5 a 60 s.");
        return Conexion(_locales, _base, clip);
    }

    /// <summary>
    /// Conexión de una cámara pedida desde Maestros (clip o vista en vivo): la base (calibración local o sección común),
    /// el grabador de Maestros si lo tiene y siempre la ruta que armó la API, validada.
    /// </summary>
    public static OpcionesFuente Conexion(IReadOnlyList<OpcionesConteo> locales, OpcionesConteo baseComun, ClipPendiente clip)
    {
        if (!PlanCamaras.RutaValida(clip.RutaRtsp))
            throw new InvalidOperationException("La ruta de la cámara no es válida.");
        var local = locales.FirstOrDefault(l => string.Equals(l.Camara, clip.Codigo, StringComparison.OrdinalIgnoreCase));
        var fuente = (local ?? baseComun).Fuente.Copiar();
        if (clip.Grabador is { } g)
            PlanCamaras.AplicarGrabador(fuente, g);
        fuente.Canal = null;
        fuente.RutaRtsp = clip.RutaRtsp;
        return fuente;
    }

    /// <summary>
    /// ffmpeg: lee <paramref name="segundos"/> s y escribe un MP4 H.264 liviano (para el navegador). Devuelve el tamaño
    /// de la imagen original (el del video de entrada), que es la escala de las zonas. Con tiempo máximo: si se cuelga,
    /// se mata el proceso.
    /// </summary>
    public static async Task<(int? Ancho, int? Alto)> GrabarAsync(string rutaFfmpeg, string entrada, int segundos, string salida,
        Func<string, string> ocultar, CancellationToken ct)
    {
        var esRtsp = entrada.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase);
        var info = new ProcessStartInfo(rutaFfmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var a in new[] { "-hide_banner", "-nostdin", "-y" }) info.ArgumentList.Add(a);
        if (esRtsp) foreach (var a in new[] { "-rtsp_transport", "tcp", "-timeout", "15000000" }) info.ArgumentList.Add(a);
        foreach (var a in new[]
                 {
                     "-i", entrada, "-t", segundos.ToString(CultureInfo.InvariantCulture), "-an", "-sn", "-dn",
                     "-vf", $"scale='min({AnchoClip},iw)':-2,fps={CuadrosPorSegundo}",
                     "-c:v", "libx264", "-preset", "veryfast", "-crf", "30", "-pix_fmt", "yuv420p", "-threads", "2",
                     "-movflags", "+faststart", salida
                 })
            info.ArgumentList.Add(a);

        using var proceso = new Process { StartInfo = info };
        proceso.Start();
        try { proceso.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { /* sin permiso: sigue normal */ }
        var lectura = proceso.StandardError.ReadToEndAsync(CancellationToken.None);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromSeconds(segundos + 60));
        try
        {
            await proceso.WaitForExitAsync(limite.Token);
        }
        catch (OperationCanceledException)
        {
            try { proceso.Kill(entireProcessTree: true); } catch { /* ya terminó */ }
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException("El grabador no mandó el video a tiempo.");
        }
        var stderr = ocultar(await lectura);
        if (proceso.ExitCode != 0 || !File.Exists(salida) || new FileInfo(salida).Length == 0)
            throw new InvalidOperationException("ffmpeg no pudo bajar el video: " + UltimoError(stderr));
        var m = RegexResolucion().Match(stderr);
        return m.Success
            ? (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))
            : (null, null);
    }

    /// <summary>
    /// Lo que se le muestra al usuario en Maestros: sin rutas del servidor (el detalle queda en el log del servicio).
    /// </summary>
    public static string MensajeParaLaWeb(Exception ex) => ex switch
    {
        FileNotFoundException f => $"Falta el archivo de credenciales del grabador en el servidor ({NombreArchivo(f.FileName)}).".Replace(" ()", ""),
        InvalidOperationException i when i.Message.StartsWith("Falta ", StringComparison.Ordinal) && i.Message.Contains(".env", StringComparison.OrdinalIgnoreCase)
            => "Al archivo de credenciales del grabador le falta un dato (NVR, NVR_USER o NVR_PASS).",
        TimeoutException => "El grabador no mandó el video a tiempo.",
        HttpRequestException => "El servicio bajó el video pero no lo pudo subir a la API.",
        UnauthorizedAccessException or IOException => "El servicio no pudo escribir el video en su carpeta temporal.",
        _ => UltimoError(ex.Message)
    };

    /// <summary>Sólo el nombre del archivo, con separadores de Windows o de Linux (el servicio corre en Windows; los tests, en los dos).</summary>
    private static string NombreArchivo(string? ruta) =>
        (ruta ?? string.Empty).Split('\\', '/').LastOrDefault() ?? string.Empty;

    /// <summary>La última línea con un error de ffmpeg, sin rutas (pueden llevar usuario).</summary>
    public static string UltimoError(string stderr)
    {
        var linea = stderr.Split('\n').Select(l => l.Trim())
            .LastOrDefault(l => l.Contains("rror", StringComparison.Ordinal) || l.Contains("401") || l.Contains("404") || l.Contains("not found", StringComparison.OrdinalIgnoreCase))
            ?? stderr.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "sin detalle";
        var i = linea.IndexOf("rtsp://", StringComparison.OrdinalIgnoreCase);
        if (i >= 0) linea = linea[..i] + "[ruta]";
        return linea.Length > 300 ? linea[..300] : linea;
    }

    private async Task SubirAsync(ClipPendiente clip, string archivo, int? ancho, int? alto, CancellationToken ct)
    {
        var url = $"api/camaras/configuracion/clips/{Uri.EscapeDataString(clip.Codigo)}?pedido={clip.PedidoId}"
                  + (ancho is { } a ? $"&ancho={a}" : "") + (alto is { } h ? $"&alto={h}" : "");
        await using var contenido = File.OpenRead(archivo);
        using var pedido = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StreamContent(contenido) };
        pedido.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
        pedido.Headers.Add(PublicadorApi.HeaderClave, _api.ClaveIngesta);
        using var respuesta = await _http.SendAsync(pedido, ct);
        if (!respuesta.IsSuccessStatusCode)
            throw new HttpRequestException($"La API rechazó el clip ({(int)respuesta.StatusCode}).");
    }

    private async Task AvisarErrorAsync(ClipPendiente clip, string mensaje, CancellationToken ct)
    {
        try
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Post, $"api/camaras/configuracion/clips/{Uri.EscapeDataString(clip.Codigo)}/error")
            {
                Content = JsonContent.Create(new { pedidoId = clip.PedidoId, mensaje })
            };
            pedido.Headers.Add(PublicadorApi.HeaderClave, _api.ClaveIngesta);
            using var respuesta = await _http.SendAsync(pedido, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogWarning("Clip de calibración de {Camara}: no se pudo avisar el error a la API ({Mensaje})", clip.Codigo, ex.Message);
        }
    }

    /// <summary>La primera resolución de video que muestra ffmpeg es la de la entrada (la cámara).</summary>
    [GeneratedRegex(@"Stream #0:\d+.*?Video:.*?\b(\d{2,5})x(\d{2,5})\b")]
    private static partial Regex RegexResolucion();
}
