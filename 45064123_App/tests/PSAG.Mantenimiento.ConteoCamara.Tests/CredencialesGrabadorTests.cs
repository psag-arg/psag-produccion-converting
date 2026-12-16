using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.ConteoCamara.Clips;
using PSAG.Mantenimiento.ConteoCamara.Salida;
using PSAG.Mantenimiento.ConteoCamara.Video;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.ConteoCamara.Tests;

/// <summary>
/// T-1150 (script 48): el servicio usa las credenciales de cada grabador (usuario y clave de Maestros o, de respaldo, su
/// .env), con el host del grabador (el .env de respaldo sólo con el host que dice el propio archivo), arma la URL con la ruta que manda
/// la API (tipo/plantilla/ruta propia) y nunca pone la clave en logs, mensajes, cache ni huella.
/// </summary>
public sealed class CredencialesGrabadorTests : IDisposable
{
    /// <summary>Valores ficticios (nunca credenciales reales).</summary>
    private const string Clave = "Clave-Ficticia-T1150!";
    private const string Usuario = "usuario_prueba";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "psag-cred-" + Guid.NewGuid().ToString("N"));

    public CredencialesGrabadorTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose()
    {
        if (Directory.Exists(_carpeta)) Directory.Delete(_carpeta, recursive: true);
    }

    private OpcionesConteo Base() => new()
    {
        Camara = string.Empty,
        Fuente = new OpcionesFuente { ArchivoCredenciales = Path.Combine(_carpeta, "nvr.env") },
        Api = new OpcionesApi { CarpetaPendientes = Path.Combine(_carpeta, "pendientes") }
    };

    private static string CalibracionPasos() => CalibracionCamaraReglas.Serializar(new CalibracionCamara
    {
        Mangas = new CalibracionPasos { Mesa = new CalibracionRectangulo { X = 0, Y = 0, Ancho = 100, Alto = 100 }, UsarRodillo = false }
    })!;

    /// <summary>La remota como llega por HTTP: CamaraConfiguracionDto de la API → JSON → CamaraRemota.</summary>
    private static CamaraRemota Remota(GrabadorConexionDto grabador, string ruta, string codigo = "T3-CAM05") =>
        JsonSerializer.Deserialize<CamaraRemota>(JsonSerializer.Serialize(new CamaraConfiguracionDto
        {
            Codigo = codigo, Nombre = codigo, LineaId = 1, Funcion = "CONTEO", Cuenta = true, Magnitud = "PAQUETES",
            MetodoDeteccion = "PASOS", DetectaParadas = false, UmbralDetencionSegundos = 300, Canal = 5,
            Grabador = grabador, RutaRtsp = ruta, CalibracionJson = CalibracionPasos()
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web)), LoteConteo.Json)!;

    private static GrabadorConexionDto ConClave(string host = "172.16.19.212", int puerto = 554) => new()
    {
        Codigo = "NVR-T3", Tipo = TipoGrabador.Nvr, Host = host, PuertoRtsp = puerto, Usuario = Usuario, Clave = Clave
    };

    private OpcionesConteo Correr(CamaraRemota remota)
    {
        var (correr, sin) = PlanCamaras.Elegir([], [remota], Base());
        Assert.True(sin.Count == 0, sin.FirstOrDefault()?.Motivo);
        return Assert.Single(correr);
    }

    [Fact]
    public void ConUsuarioYClaveDeMaestros_LaUrlEsDelGrabador_SinArchivo()
    {
        var o = Correr(Remota(ConClave(puerto: 10554), "/Streaming/Channels/501"));

        Assert.NotNull(o.Fuente.CredencialesMaestros);
        Assert.False(File.Exists(o.Fuente.ArchivoCredenciales));   // no hace falta ningún .env
        var c = CredencialesNvr.De(o.Fuente);
        Assert.Equal($"rtsp://{Usuario}:{Uri.EscapeDataString(Clave)}@172.16.19.212:10554/Streaming/Channels/501",
            c.UrlRtsp(o.Fuente.PuertoRtsp, o.Fuente.RutaEfectiva));
    }

    /// <summary>La ruta la arma la API con el tipo y la plantilla del grabador; la propia de la cámara manda.</summary>
    [Theory]
    [InlineData(TipoGrabador.Nvr, null, null, "/Streaming/Channels/501")]
    [InlineData(TipoGrabador.Dvr, null, null, "/Streaming/Channels/501")]
    [InlineData(TipoGrabador.Dvr, "/cam/realmonitor?channel={canal}&subtype={subtipo}", null, "/cam/realmonitor?channel=5&subtype=0")]
    [InlineData(TipoGrabador.Dvr, "/Streaming/Channels/{canal}{stream}", "SECUNDARIO", "/Streaming/Channels/502")]
    [InlineData(TipoGrabador.Nvr, "/cam/realmonitor?channel={canal}", null, "/Streaming/Channels/501")]   // un NVR ignora la plantilla
    public void Url_PorTipoYPlantilla(string tipo, string? plantilla, string? stream, string ruta)
    {
        var grabador = new Grabador { Tipo = tipo, PlantillaRutaRtsp = plantilla, Host = "172.16.9.68" };
        var camara = new Camara { NumeroCanalGrabador = 5, StreamGrabador = stream, Grabador = grabador };
        var rutaApi = CamaraReglas.RutaEfectiva(camara)!;
        Assert.Equal(ruta, rutaApi);

        var o = Correr(Remota(ConClave("172.16.9.68"), rutaApi));
        Assert.Equal($"rtsp://{Usuario}:{Uri.EscapeDataString(Clave)}@172.16.9.68:554{ruta}",
            CredencialesNvr.De(o.Fuente).UrlRtsp(o.Fuente.PuertoRtsp, o.Fuente.RutaEfectiva));

        camara.RutaRtsp = "/propia/101";
        Assert.Equal("/propia/101", CamaraReglas.RutaEfectiva(camara));
    }

    [Fact]
    public void SinCredencialesEnBase_UsaSuEnv_SiElArchivoEsDeEseGrabador()
    {
        // Destrabe T-789 sin claves en Maestros: un archivo por grabador, cada uno con su NVR=.
        File.WriteAllLines(Path.Combine(_carpeta, "t3.env"), ["NVR=http://172.16.19.212", $"NVR_USER={Usuario}", $"NVR_PASS={Clave}"]);
        var grabador = new GrabadorConexionDto { Codigo = "NVR-T3", Host = "172.16.19.212:554", PuertoRtsp = 554, Credencial = "T3" };

        var o = Correr(Remota(grabador, "/Streaming/Channels/501"));

        Assert.Null(o.Fuente.CredencialesMaestros);
        Assert.Equal(Path.Combine(_carpeta, "t3.env"), o.Fuente.ArchivoCredenciales);
        var c = CredencialesNvr.De(o.Fuente);
        Assert.Equal("172.16.19.212", c.Host);
        Assert.StartsWith($"rtsp://{Usuario}:", c.UrlRtsp(554, "/x"));
        Assert.EndsWith("@172.16.19.212:554/x", c.UrlRtsp(554, "/x"));
    }

    [Fact]
    public void ElEnvDeOtroGrabador_NoSeUsa_YElMotivoNoTieneLaClave()
    {
        // Si alguien cambia en Maestros la IP de un grabador que usa el .env del .67, la clave del archivo no se manda a
        // la IP nueva (las claves de Maestros ya obligan a recargarla al cambiar la IP).
        File.WriteAllLines(Path.Combine(_carpeta, "nvr.env"), ["NVR=http://172.16.9.67", $"NVR_USER={Usuario}", $"NVR_PASS={Clave}"]);
        var grabador = new GrabadorConexionDto { Codigo = "NVR-T3", Host = "172.16.19.212", PuertoRtsp = 554, Credencial = "nvr" };

        var o = Correr(Remota(grabador, "/Streaming/Channels/501"));

        var ex = Assert.Throws<CredencialesDeOtroGrabadorException>(() => CredencialesNvr.De(o.Fuente));
        Assert.Contains("172.16.19.212", ex.Message);
        Assert.Contains("nvr.env", ex.Message);
        Assert.DoesNotContain(Clave, ex.Message);
        Assert.DoesNotContain(_carpeta, ex.Message);   // sin rutas del servidor
        Assert.Equal(ex.Message, CapturadorClips.MensajeParaLaWeb(ex));
    }

    [Fact]
    public void CamaraSinGrabador_ComoAntes_ElHostDelArchivo()
    {
        File.WriteAllLines(Path.Combine(_carpeta, "nvr.env"), ["NVR=172.16.9.67:80", $"NVR_USER={Usuario}", $"NVR_PASS={Clave}"]);
        var fuente = Base().Fuente;
        Assert.Equal("172.16.9.67", CredencialesNvr.De(fuente).Host);   // sin el :80 (el puerto RTSP va aparte)
    }

    [Theory]
    [InlineData(null, "no pudo descifrar")]           // la API no pudo descifrar
    [InlineData("", "falta la clave")]                 // cache de disco: la clave no se guarda
    public void SinLaClave_NoCorre_NoCaeAlEnv_YElMotivoNoTieneLaClave(string? clave, string motivo)
    {
        File.WriteAllLines(Path.Combine(_carpeta, "nvr.env"), ["NVR=172.16.19.212", "NVR_USER=otro", "NVR_PASS=otra"]);
        var grabador = ConClave();
        grabador.Credencial = "nvr";
        grabador.Clave = clave;
        if (clave == null)
            grabador.ErrorCredenciales = "La API no pudo descifrar la clave del grabador NVR-T3 (otras llaves).";

        var (correr, sin) = PlanCamaras.Elegir([], [Remota(grabador, "/Streaming/Channels/501")], Base());

        Assert.Empty(correr);
        Assert.Contains(motivo, Assert.Single(sin).Motivo);
        Assert.DoesNotContain(Clave, sin[0].Motivo);
    }

    [Fact]
    public void LaClave_NoVaAlCache_NiALaHuella_NiAToString()
    {
        var remota = Remota(ConClave(), "/Streaming/Channels/501");
        var cache = ClienteConfiguracionCamaras.SerializarParaCache([remota]);
        Assert.DoesNotContain(Clave, cache);
        Assert.Contains(Usuario, cache);
        Assert.Equal(Clave, remota.Grabador!.Clave);   // la lista en memoria no se toca

        var o = Correr(remota);
        Assert.DoesNotContain(Clave, o.Huella());
        Assert.DoesNotContain(Clave, JsonSerializer.Serialize(o.Fuente));
        Assert.DoesNotContain(Clave, remota.Grabador.ToString());
        var c = CredencialesNvr.De(o.Fuente);
        Assert.DoesNotContain(Clave, c.ToString());
        Assert.DoesNotContain(Clave, c.Ocultar($"error en rtsp://{Usuario}:{Uri.EscapeDataString(Clave)}@host y {Clave}"));

        // Si cambia la clave en Maestros, cambia la huella (la cámara se reinicia).
        var otra = ConClave();
        otra.Clave = "Otra-Clave-Ficticia";
        Assert.NotEqual(o.Huella(), Correr(Remota(otra, "/Streaming/Channels/501")).Huella());
    }

    /// <summary>
    /// Un clip pedido a un grabador que no responde (127.0.0.1, puerto cerrado), con ffmpeg real: ni el log ni el error que
    /// se le manda a la API llevan la clave.
    /// </summary>
    [Fact]
    public async Task ErrorDeClip_NiEnElLogNiEnLaApi_VaLaClave()
    {
        var ffmpeg = BuscarFfmpeg();
        if (ffmpeg == null)
            return;   // sin ffmpeg en esta máquina: se prueba en el servidor
        var api = new ApiQueGuarda();
        var log = new LogQueGuarda();
        var baseComun = Base();
        baseComun.Fuente.RutaFfmpeg = ffmpeg;
        var capturador = new CapturadorClips([], baseComun, new OpcionesApi { ClaveIngesta = "x", CarpetaPendientes = baseComun.Api.CarpetaPendientes },
            new HttpClient(api) { BaseAddress = new Uri("http://api.prueba/") }, log);
        var grabador = new GrabadorRemoto { Codigo = "NVR-T3", Host = "127.0.0.1", PuertoRtsp = 1, Usuario = Usuario, Clave = Clave };

        await capturador.AtenderAsync(new ClipPendiente
        {
            Codigo = "T3-CAM05", PedidoId = Guid.NewGuid(), Segundos = 5, RutaRtsp = "/Streaming/Channels/501", EnVivo = true, Grabador = grabador
        }, CancellationToken.None);

        Assert.NotEmpty(log.Mensajes);
        Assert.Contains(api.Cuerpos, c => c.Contains("mensaje", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(log.Mensajes, m => m.Contains(Clave) || m.Contains(Uri.EscapeDataString(Clave)));
        Assert.DoesNotContain(api.Cuerpos, c => c.Contains(Clave) || c.Contains(Uri.EscapeDataString(Clave)));
    }

    private static string? BuscarFfmpeg()
    {
        var variable = Environment.GetEnvironmentVariable("PSAG_FFMPEG");
        if (!string.IsNullOrWhiteSpace(variable) && File.Exists(variable)) return variable;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            foreach (var nombre in new[] { "ffmpeg", "ffmpeg.exe" })
                if (File.Exists(Path.Combine(dir, nombre))) return Path.Combine(dir, nombre);
        return null;
    }

    private sealed class ApiQueGuarda : HttpMessageHandler
    {
        public List<string> Cuerpos { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Cuerpos)
                Cuerpos.Add(request.RequestUri + " " + (request.Content == null ? "" : request.Content.ReadAsStringAsync(cancellationToken).Result));
            await Task.Yield();
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }

    private sealed class LogQueGuarda : ILogger
    {
        public List<string> Mensajes { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Mensajes)
                Mensajes.Add(formatter(state, exception) + " " + exception);
        }
    }
}
