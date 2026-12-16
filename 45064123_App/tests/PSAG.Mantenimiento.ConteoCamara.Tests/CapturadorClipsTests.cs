using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.ConteoCamara.Clips;

namespace PSAG.Mantenimiento.ConteoCamara.Tests;

/// <summary>Script 47: el servicio baja los clips para calibrar con la conexión correcta y ffmpeg real.</summary>
public sealed class CapturadorClipsTests : IDisposable
{
    /// <summary>Carpeta de secretos con el separador del SO (así el test pasa en Windows y en Linux).</summary>
    private static readonly string Secretos = Path.Combine(Path.GetTempPath(), "PSAG", "secretos");

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "psag-clips-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_carpeta)) Directory.Delete(_carpeta, recursive: true);
    }

    private static CapturadorClips Capturador(params OpcionesConteo[] locales) => new(
        locales,
        new OpcionesConteo { Camara = "", Fuente = new OpcionesFuente { ArchivoCredenciales = Path.Combine(Secretos, "nvr.env") } },
        new OpcionesApi { ClaveIngesta = "x" }, new HttpClient(), NullLogger.Instance);

    [Fact]
    public void Fuente_ConGrabadorDeMaestros_YLaRutaDeLaApi()
    {
        var clip = new ClipPendiente
        {
            Codigo = "T2-CAM08", Segundos = 30, RutaRtsp = "/Streaming/tracks/801/?starttime=20261130T224400Z&endtime=20261130T224430Z",
            Grabador = new GrabadorRemoto { Codigo = "NVR", Host = "172.16.9.67", PuertoRtsp = 554, Credencial = "nvr_servicio" }
        };

        var f = Capturador().Fuente(clip);

        Assert.Equal(Path.Combine(Secretos, "nvr_servicio.env"), f.ArchivoCredenciales);
        Assert.Equal("172.16.9.67", f.HostGrabador);
        Assert.Equal(clip.RutaRtsp, f.RutaEfectiva);
    }

    [Fact]
    public void Fuente_SinGrabador_UsaLaLocalDeLaCamara()
    {
        var local = new OpcionesConteo { Camara = "T2-CAM10" };
        local.Fuente.ArchivoCredenciales = @"C:\PSAG\secretos\otra.env";

        var f = Capturador(local).Fuente(new ClipPendiente { Codigo = "t2-cam10", Segundos = 10, RutaRtsp = "/Streaming/Channels/1001" });

        Assert.Equal(@"C:\PSAG\secretos\otra.env", f.ArchivoCredenciales);
        Assert.Null(f.HostGrabador);
        Assert.Equal("/Streaming/Channels/1001", f.RutaEfectiva);
        Assert.Equal(@"C:\PSAG\secretos\otra.env", local.Fuente.ArchivoCredenciales);   // la local no se toca
        Assert.Null(local.Fuente.Canal);
    }

    [Theory]
    [InlineData("rtsp://u:c@otro/x", 30)]
    [InlineData("/a/../b", 30)]
    [InlineData("/Streaming/Channels/801", 600)]
    public void Fuente_RutaODuracionInvalida_NoSeBaja(string ruta, int segundos) =>
        Assert.Throws<InvalidOperationException>(() => Capturador().Fuente(new ClipPendiente { Codigo = "X", Segundos = segundos, RutaRtsp = ruta }));

    [Fact]
    public void MensajeParaLaWeb_SinRutasDelServidor()
    {
        var sinArchivo = CapturadorClips.MensajeParaLaWeb(new FileNotFoundException(@"No existe: C:\PSAG\secretos\nvr2.env", @"C:\PSAG\secretos\nvr2.env"));
        Assert.Equal("Falta el archivo de credenciales del grabador en el servidor (nvr2.env).", sinArchivo);
        Assert.DoesNotContain("PSAG", CapturadorClips.MensajeParaLaWeb(new InvalidOperationException(@"Falta NVR_PASS en C:\PSAG\secretos\nvr.env.")));
        Assert.Equal("El grabador no mandó el video a tiempo.", CapturadorClips.MensajeParaLaWeb(new TimeoutException("x")));
    }

    [Fact]
    public void UltimoError_SinRutas()
    {
        var e = CapturadorClips.UltimoError("Input #0\n[rtsp @ 1] method DESCRIBE failed: 401 Unauthorized\nError opening input file rtsp://u:clave@172.16.9.67:554/x.\n");
        Assert.DoesNotContain("clave", e);
        Assert.StartsWith("Error opening input file", e);
    }

    /// <summary>ffmpeg de verdad (si está en la PC: PSAG_FFMPEG o ffmpeg en el PATH): de un video de 2560x1440 a MP4 H.264 liviano.</summary>
    [Fact]
    public async Task Grabar_ConFfmpegReal_DevuelveMp4YElTamanoOriginal()
    {
        var ffmpeg = BuscarFfmpeg();
        if (ffmpeg == null)
            return;   // sin ffmpeg en esta máquina: se prueba en el servidor
        Directory.CreateDirectory(_carpeta);
        var entrada = Path.Combine(_carpeta, "camara.mp4");
        var generar = Process.Start(new ProcessStartInfo(ffmpeg, ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=2560x1440:rate=25",
            "-t", "3", "-c:v", "libx264", "-preset", "ultrafast", entrada]) { RedirectStandardError = true, UseShellExecute = false })!;
        await generar.WaitForExitAsync();
        Assert.Equal(0, generar.ExitCode);

        var salida = Path.Combine(_carpeta, "clip.mp4");
        var (ancho, alto) = await CapturadorClips.GrabarAsync(ffmpeg, entrada, 2, salida, s => s, CancellationToken.None);

        Assert.Equal((2560, 1440), (ancho, alto));
        var bytes = await File.ReadAllBytesAsync(salida);
        Assert.True(Domain.Services.ClipCalibracionReglas.EsMp4(bytes));
        Assert.InRange(bytes.Length, 1_000, 2_000_000);
    }

    [Fact]
    public async Task Grabar_EntradaQueNoExiste_ErrorClaro()
    {
        var ffmpeg = BuscarFfmpeg();
        if (ffmpeg == null)
            return;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CapturadorClips.GrabarAsync(ffmpeg, Path.Combine(_carpeta, "no-existe.mp4"), 2, Path.Combine(_carpeta, "x.mp4"), s => s, CancellationToken.None));
        Assert.Contains("ffmpeg no pudo bajar el video", ex.Message);
    }

    [Fact]
    public void SeparadorJpeg_PartidoEnPedazosYConBasuraAntes()
    {
        byte[] a = [0xFF, 0xD8, 0xFF, 0xE0, 1, 0xFF, 0x00, 2, 0xFF, 0xD9];
        byte[] b = [0xFF, 0xD8, 0xFF, 0xDB, 3, 4, 0xFF, 0xD9];
        var flujo = new byte[] { 9, 9, 0xFF }.Concat(a).Concat(b).ToArray();
        var s = new SeparadorJpeg();
        var fotos = new List<byte[]>();
        foreach (var pedazo in flujo.Chunk(3))
            fotos.AddRange(s.Agregar(pedazo));
        Assert.Equal(2, fotos.Count);
        Assert.Equal(a, fotos[0]);
        Assert.Equal(b, fotos[1]);
    }

    /// <summary>ffmpeg real a una foto por segundo desde un video (a velocidad real, como una cámara): llegan JPEG.</summary>
    [Fact]
    public async Task EnVivo_ConFfmpegReal_LleganFotosJpeg()
    {
        var ffmpeg = BuscarFfmpeg();
        if (ffmpeg == null)
            return;
        Directory.CreateDirectory(_carpeta);
        var entrada = Path.Combine(_carpeta, "camara.mp4");
        var generar = Process.Start(new ProcessStartInfo(ffmpeg, ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=704x576:rate=25",
            "-t", "4", "-c:v", "libx264", "-preset", "ultrafast", entrada]) { RedirectStandardError = true, UseShellExecute = false })!;
        await generar.WaitForExitAsync();

        var fotos = new List<byte[]>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await TransmisorEnVivo.LeerFotosAsync(ffmpeg, entrada, s => s, foto => { fotos.Add(foto); return Task.CompletedTask; }, cts.Token);

        Assert.InRange(fotos.Count, 3, 6);   // ~1 por segundo durante 4 s
        Assert.All(fotos, f => Assert.True(f[0] == 0xFF && f[1] == 0xD8 && f[^2] == 0xFF && f[^1] == 0xD9));
    }

    private static string? BuscarFfmpeg()
    {
        if (Environment.GetEnvironmentVariable("PSAG_FFMPEG") is { Length: > 0 } env && File.Exists(env))
            return env;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var p = Path.Combine(dir.Trim(), OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
            if (File.Exists(p)) return p;
        }
        return null;
    }
}
