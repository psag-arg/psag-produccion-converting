using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.ConteoCamara.Salida;
using PSAG.Mantenimiento.ConteoCamara.Video;

namespace PSAG.Mantenimiento.ConteoCamara.Clips;

/// <summary>
/// Vista casi en vivo de Maestros → Cámaras. Cada <see cref="SegundosEntreConsultas"/> pregunta a la API qué cámaras
/// está mirando alguien; para cada una (como mucho <see cref="CamarasALaVez"/>) mantiene un ffmpeg leyendo el stream
/// (el secundario, liviano) a una foto por segundo y la sube. Cuando nadie la mira más, corta ffmpeg. No guarda nada.
/// </summary>
public sealed class TransmisorEnVivo
{
    public const string RutaVistas = "api/camaras/configuracion/vivo";
    public const int SegundosEntreConsultas = 2;
    public const int CamarasALaVez = 2;

    /// <summary>Sin una foto nueva en este tiempo se corta ffmpeg y se avisa (después se reintenta).</summary>
    public const int SegundosSinFoto = 20;

    private readonly IReadOnlyList<OpcionesConteo> _locales;
    private readonly OpcionesConteo _base;
    private readonly OpcionesApi _api;
    private readonly HttpClient _http;
    private readonly ILogger _logger;

    public TransmisorEnVivo(IReadOnlyList<OpcionesConteo> locales, OpcionesConteo baseComun, OpcionesApi api, HttpClient http, ILogger logger)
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
            return;
        var activas = new Dictionary<string, (CancellationTokenSource Cts, Task Tarea)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var espera = TimeSpan.FromSeconds(SegundosEntreConsultas);
                try
                {
                    var (miradas, hayEndpoint) = await MiradasAsync(ct);
                    if (!hayEndpoint)
                        espera = TimeSpan.FromSeconds(CapturadorClips.SegundosSinEndpoint);
                    var codigos = miradas.Select(m => m.Codigo).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var codigo in activas.Keys.Where(k => !codigos.Contains(k) || activas[k].Tarea.IsCompleted).ToList())
                    {
                        activas[codigo].Cts.Cancel();
                        try { await activas[codigo].Tarea; } catch (OperationCanceledException) { }
                        activas[codigo].Cts.Dispose();
                        activas.Remove(codigo);
                    }
                    foreach (var vista in miradas.Where(m => !activas.ContainsKey(m.Codigo)).Take(CamarasALaVez - activas.Count))
                    {
                        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        activas[vista.Codigo] = (cts, Task.Run(() => TransmitirAsync(vista, cts.Token), CancellationToken.None));
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    _logger.LogDebug("Vista en vivo: no se pudo consultar la API ({Mensaje})", ex.Message);
                }
                try { await Task.Delay(espera, ct); } catch (OperationCanceledException) { return; }
            }
        }
        finally
        {
            foreach (var (cts, tarea) in activas.Values)
            {
                cts.Cancel();
                try { await tarea; } catch (OperationCanceledException) { }
                cts.Dispose();
            }
        }
    }

    private async Task<(List<ClipPendiente> Lista, bool HayEndpoint)> MiradasAsync(CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Get, RutaVistas);
        pedido.Headers.Add(PublicadorApi.HeaderClave, _api.ClaveIngesta);
        using var respuesta = await _http.SendAsync(pedido, ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return ([], false);
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<List<ClipPendiente>>(LoteConteo.Json, ct) ?? [], true);
    }

    /// <summary>Mientras la miren: ffmpeg → fotos → API. Si falla, avisa y termina (el bucle la vuelve a arrancar).</summary>
    private async Task TransmitirAsync(ClipPendiente vista, CancellationToken ct)
    {
        _logger.LogInformation("Vista en vivo de {Camara}: alguien la está mirando; se mandan fotos", vista.Codigo);
        try
        {
            var fuente = CapturadorClips.Conexion(_locales, _base, vista);
            var credenciales = CredencialesNvr.Leer(fuente.ArchivoCredenciales);
            if (!CredencialesNvr.MismoHost(credenciales.Host, fuente.HostEsperado))
                throw new InvalidOperationException($"El grabador de Maestros ({fuente.HostEsperado}) no es el del archivo de credenciales {Path.GetFileName(fuente.ArchivoCredenciales)}.");
            var url = credenciales.UrlRtsp(fuente.PuertoRtsp, vista.RutaRtsp);
            await LeerFotosAsync(FuenteFfmpeg.ResolverFfmpeg(fuente.RutaFfmpeg), url, credenciales.Ocultar,
                foto => SubirAsync(vista.Codigo, foto, ct), ct);
            // El grabador cerró la conexión sin error: un respiro antes de reconectar (no abrir una conexión cada 2 s).
            if (!ct.IsCancellationRequested)
                try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) { }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _logger.LogWarning("Vista en vivo de {Camara}: {Mensaje}", vista.Codigo, ex.Message);
            await AvisarErrorAsync(vista.Codigo, CapturadorClips.MensajeParaLaWeb(ex), ct);
            // Un rato antes de reintentar (el bucle la relanza si la siguen mirando).
            try { await Task.Delay(TimeSpan.FromSeconds(10), ct); } catch (OperationCanceledException) { }
        }
        _logger.LogInformation("Vista en vivo de {Camara}: terminada", vista.Codigo);
    }

    /// <summary>
    /// ffmpeg lee la entrada a una foto por segundo (960 px como mucho) y escribe JPEGs seguidos por la salida estándar;
    /// cada uno se pasa a <paramref name="alLlegar"/>. Termina cuando se cancela (mata ffmpeg), cuando ffmpeg termina o si
    /// no llega una foto en <see cref="SegundosSinFoto"/>.
    /// </summary>
    public static async Task LeerFotosAsync(string rutaFfmpeg, string entrada, Func<string, string> ocultar,
        Func<byte[], Task> alLlegar, CancellationToken ct)
    {
        var esRtsp = entrada.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase);
        var info = new ProcessStartInfo(rutaFfmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var a in new[] { "-hide_banner", "-nostdin", "-loglevel", "error" }) info.ArgumentList.Add(a);
        if (esRtsp) foreach (var a in new[] { "-rtsp_transport", "tcp", "-timeout", "15000000" }) info.ArgumentList.Add(a);
        else info.ArgumentList.Add("-re");   // un archivo (pruebas): a velocidad real, como una cámara
        foreach (var a in new[] { "-i", entrada, "-an", "-sn", "-dn", "-vf", "fps=1,scale='min(960,iw)':-2", "-f", "image2pipe", "-c:v", "mjpeg", "-q:v", "5", "pipe:1" })
            info.ArgumentList.Add(a);

        using var proceso = new Process { StartInfo = info };
        proceso.Start();
        try { proceso.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { /* sin permiso: sigue normal */ }
        var errores = proceso.StandardError.ReadToEndAsync(CancellationToken.None);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // La lectura de la salida de un proceso no siempre respeta la cancelación (en Windows el pipe es sincrónico):
        // al cancelar o al vencer el límite se mata ffmpeg, así la lectura termina sí o sí.
        using var matar = limite.Token.Register(() =>
        {
            try { proceso.Kill(entireProcessTree: true); } catch { /* ya terminó */ }
        });
        try
        {
            var salida = proceso.StandardOutput.BaseStream;
            var separador = new SeparadorJpeg();
            var buffer = new byte[65536];
            limite.CancelAfter(TimeSpan.FromSeconds(SegundosSinFoto));
            while (true)
            {
                var leidos = await salida.ReadAsync(buffer, limite.Token);
                if (leidos == 0)
                    break;
                foreach (var foto in separador.Agregar(buffer.AsSpan(0, leidos)))
                {
                    limite.CancelAfter(TimeSpan.FromSeconds(SegundosSinFoto));
                    await alLlegar(foto);
                }
            }
        }
        catch (OperationCanceledException) when (limite.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new TimeoutException("No llega imagen de la cámara.");
        }
        finally
        {
            if (!proceso.HasExited)
                try { proceso.Kill(entireProcessTree: true); } catch { /* ya terminó */ }
        }
        if (limite.IsCancellationRequested && !ct.IsCancellationRequested)
            throw new TimeoutException("No llega imagen de la cámara.");
        await proceso.WaitForExitAsync(CancellationToken.None);
        if (!ct.IsCancellationRequested && proceso.ExitCode != 0)
            throw new InvalidOperationException("ffmpeg no pudo leer la cámara: " + CapturadorClips.UltimoError(ocultar(await errores)));
    }

    private async Task SubirAsync(string codigo, byte[] foto, CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Post, $"{RutaVistas}/{Uri.EscapeDataString(codigo)}") { Content = new ByteArrayContent(foto) };
        pedido.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        pedido.Headers.Add(PublicadorApi.HeaderClave, _api.ClaveIngesta);
        using var respuesta = await _http.SendAsync(pedido, ct);
        // Si ya nadie la mira la API la descarta; el bucle corta ffmpeg en la próxima consulta.
    }

    private async Task AvisarErrorAsync(string codigo, string mensaje, CancellationToken ct)
    {
        try
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Post, $"{RutaVistas}/{Uri.EscapeDataString(codigo)}/error")
            {
                Content = JsonContent.Create(new { mensaje })
            };
            pedido.Headers.Add(PublicadorApi.HeaderClave, _api.ClaveIngesta);
            using var respuesta = await _http.SendAsync(pedido, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogDebug("Vista en vivo de {Camara}: no se pudo avisar el error ({Mensaje})", codigo, ex.Message);
        }
    }
}

/// <summary>
/// Separa JPEGs seguidos de un flujo (salida "image2pipe" de ffmpeg): cada uno va de FF D8 a FF D9. Dentro de los datos de
/// un JPEG un FF siempre va seguido de 00 o de un marcador, así que FF D9 sólo aparece al final. Tope de 4 MB por foto.
/// </summary>
public sealed class SeparadorJpeg
{
    private const int TopeBytes = 4 * 1024 * 1024;
    private readonly MemoryStream _actual = new();

    public IEnumerable<byte[]> Agregar(ReadOnlySpan<byte> datos)
    {
        var fotos = new List<byte[]>();
        foreach (var b in datos)
        {
            _actual.WriteByte(b);
            var n = _actual.Length;
            if (n >= 2)
            {
                var buf = _actual.GetBuffer();
                if (buf[n - 2] == 0xFF && b == 0xD9 && n > 4 && buf[0] == 0xFF && buf[1] == 0xD8)
                {
                    fotos.Add(_actual.ToArray());
                    _actual.SetLength(0);
                    continue;
                }
                // Basura antes del inicio de una foto: se descarta hasta encontrar FF D8.
                if (n == 2 && !(buf[0] == 0xFF && buf[1] == 0xD8))
                {
                    var ultimo = buf[1];
                    _actual.SetLength(0);
                    if (ultimo == 0xFF) _actual.WriteByte(0xFF);
                }
            }
            if (_actual.Length > TopeBytes)
                _actual.SetLength(0);
        }
        return fotos;
    }
}
