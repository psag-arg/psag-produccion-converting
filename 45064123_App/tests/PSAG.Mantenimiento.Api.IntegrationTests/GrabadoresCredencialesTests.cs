using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Api.Controllers;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Infrastructure.Repositories;
using PSAG.Mantenimiento.Infrastructure.Services;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1150 (script 48): cada grabador con su host, tipo y credenciales. La clave se guarda cifrada con Data Protection
/// (llaves en una carpeta temporal del test), la Web nunca la recibe (sólo "tiene clave"), una edición sin clave la
/// conserva, el servicio la recibe descifrada sólo por api/camaras/configuracion con la clave de ingesta, y nunca va a
/// los logs. Host normalizado, tipo NVR/DVR y plantilla de la ruta. SQLite y SQL Server.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class GrabadoresCredencialesTests : CalidadTestBase, IDisposable
{
    /// <summary>Valores ficticios (nunca credenciales reales).</summary>
    private const string ClaveFicticia = "Clave-De-Prueba-T1150!";
    private const string UsuarioFicticio = "usuario_prueba";

    private static readonly string[] SoloAdmin = [RolesSistema.Administrador];

    private readonly string _llaves = Path.Combine(Path.GetTempPath(), "psag-dp-test-" + Guid.NewGuid().ToString("N"));
    private readonly LoggerQueGuarda _log = new();
    private readonly CamaraService _camaras;

    public GrabadoresCredencialesTests()
    {
        _camaras = new CamaraService(new UnitOfWork(Context), ZonaPlanta, _log.Para<CamaraService>(), permisos: null,
            protector: new ProtectorClavesGrabador(_llaves));
    }

    void IDisposable.Dispose()
    {
        Dispose();
        if (Directory.Exists(_llaves))
            Directory.Delete(_llaves, recursive: true);
    }

    private GuardarGrabadorRequest Tango3(string? clave = ClaveFicticia) => new()
    {
        Codigo = "NVR-T3", Nombre = "Grabador Tango 3", Tipo = "NVR", Host = "172.16.19.212", PuertoRtsp = 554,
        Usuario = UsuarioFicticio, Clave = clave
    };

    private async Task<GrabadorDto> CrearAsync(GuardarGrabadorRequest r)
    {
        var res = await _camaras.CrearGrabadorAsync(r, Admin, SoloAdmin);
        Assert.True(res.IsSuccess, res.ErrorMessage);
        return res.Value!;
    }

    private async Task<string?> ClaveCifradaAsync(int grabadorId)
    {
        Context.ChangeTracker.Clear();
        return (await Context.Grabadores.AsNoTracking().SingleAsync(g => g.GrabadorId == grabadorId)).ClaveCifrada;
    }

    private async Task<CamaraConfiguracionDto> CamaraHabilitadaAsync(int grabadorId, string codigo = "T3-CAM05", int canal = 5)
    {
        var r = await _camaras.CrearAsync(new GuardarCamaraRequest
        {
            Codigo = codigo, Nombre = codigo, LineaId = Tango2.LineaId, GrabadorId = grabadorId, NumeroCanalGrabador = canal,
            Cuenta = true, Magnitud = "PAQUETES", MetodoDeteccion = "PASOS", CantidadCarriles = 1, ControlaCalidad = false, Habilitada = true
        }, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return (await _camaras.ObtenerConfiguracionAsync()).Single(c => c.Codigo == codigo);
    }

    [Fact]
    public async Task Guardar_LaColumnaNoTieneLaClaveEnClaro_LaWebNoLaRecibe_YElServicioLaRecibeDescifrada()
    {
        var dto = await CrearAsync(Tango3());

        var cifrada = await ClaveCifradaAsync(dto.GrabadorId);
        Assert.NotNull(cifrada);
        Assert.DoesNotContain(ClaveFicticia, cifrada);
        Assert.NotEqual(ClaveFicticia, cifrada);

        // Lo que ve la Web: sin la clave (ni en el DTO ni serializado), sólo que está cargada.
        Assert.Null(typeof(GrabadorDto).GetProperty("Clave"));
        Assert.Null(typeof(GrabadorDto).GetProperty("ClaveCifrada"));
        var listado = await _camaras.ObtenerGrabadoresAsync(false);
        var json = JsonSerializer.Serialize(listado);
        Assert.DoesNotContain(ClaveFicticia, json);
        Assert.DoesNotContain(cifrada, json);
        var leido = Assert.Single(listado);
        Assert.True(leido.TieneClave);
        Assert.Equal(UsuarioFicticio, leido.Usuario);
        Assert.Null(leido.Credencial);

        // El servicio (configuración interna): usuario y clave descifrada, host del grabador.
        var config = await CamaraHabilitadaAsync(dto.GrabadorId);
        Assert.Equal("172.16.19.212", config.Grabador!.Host);
        Assert.Equal(UsuarioFicticio, config.Grabador.Usuario);
        Assert.Equal(ClaveFicticia, config.Grabador.Clave);
        Assert.Null(config.Grabador.ErrorCredenciales);
        Assert.Equal("/Streaming/Channels/501", config.RutaRtsp);
        Assert.DoesNotContain(ClaveFicticia, config.Grabador.ToString());

        // Nunca en los logs.
        Assert.NotEmpty(_log.Mensajes);
        Assert.DoesNotContain(_log.Mensajes, m => m.Contains(ClaveFicticia) || m.Contains(cifrada));
    }

    [Fact]
    public async Task Editar_ConClaveVacia_LaConserva_ConNueva_LaCambia_YBorrarVuelveAlArchivo()
    {
        var dto = await CrearAsync(Tango3());
        var cifrada = await ClaveCifradaAsync(dto.GrabadorId);

        var sinClave = Tango3(clave: null);
        sinClave.Nombre = "Tango 3 (renombrado)";
        var r = await _camaras.ActualizarGrabadorAsync(dto.GrabadorId, sinClave, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.True(r.Value!.TieneClave);
        Assert.Equal(cifrada, await ClaveCifradaAsync(dto.GrabadorId));

        var vacia = Tango3(clave: "");
        Assert.True((await _camaras.ActualizarGrabadorAsync(dto.GrabadorId, vacia, Admin, SoloAdmin)).IsSuccess);
        Assert.Equal(cifrada, await ClaveCifradaAsync(dto.GrabadorId));

        var nueva = Tango3(clave: "Otra-Clave-Ficticia-2");
        Assert.True((await _camaras.ActualizarGrabadorAsync(dto.GrabadorId, nueva, Admin, SoloAdmin)).IsSuccess);
        Assert.NotEqual(cifrada, await ClaveCifradaAsync(dto.GrabadorId));

        // Borrar usuario y clave: sin archivo de respaldo no se puede (no quedaría con qué conectarse).
        var borrar = Tango3(clave: null);
        borrar.BorrarClave = true;
        var sinNada = await _camaras.ActualizarGrabadorAsync(dto.GrabadorId, borrar, Admin, SoloAdmin);
        Assert.True(sinNada.IsFailure);
        Assert.Contains("archivo de credenciales", sinNada.ErrorMessage);

        Context.ChangeTracker.Clear();
        borrar.Credencial = "T3";
        var conArchivo = await _camaras.ActualizarGrabadorAsync(dto.GrabadorId, borrar, Admin, SoloAdmin);
        Assert.True(conArchivo.IsSuccess, conArchivo.ErrorMessage);
        Assert.False(conArchivo.Value!.TieneClave);
        Assert.Null(conArchivo.Value.Usuario);
        Assert.Equal("t3", conArchivo.Value.Credencial);
        Assert.Null(await ClaveCifradaAsync(dto.GrabadorId));
    }

    [Fact]
    public async Task CambiarLaIp_SinVolverACargarLaClave_NoSePuede()
    {
        var dto = await CrearAsync(Tango3());
        var otraIp = Tango3(clave: null);
        otraIp.Host = "10.0.0.99";
        var r = await _camaras.ActualizarGrabadorAsync(dto.GrabadorId, otraIp, Admin, SoloAdmin);
        Assert.True(r.IsFailure);
        Assert.Contains("volvé a cargar la clave", r.ErrorMessage);

        Context.ChangeTracker.Clear();
        otraIp.Clave = ClaveFicticia;
        Assert.True((await _camaras.ActualizarGrabadorAsync(dto.GrabadorId, otraIp, Admin, SoloAdmin)).IsSuccess);
    }

    [Theory]
    [InlineData("http://172.16.9.68", 554, "172.16.9.68", 554)]
    [InlineData("172.16.9.68", 554, "172.16.9.68", 554)]
    [InlineData("172.16.9.68:10554", 554, "172.16.9.68", 10554)]
    [InlineData(" RTSP://172.16.9.68:8554/ ", 554, "172.16.9.68", 8554)]
    [InlineData("http://172.16.9.68:80/", 554, "172.16.9.68", 554)]   // el :80 de la web del grabador no es el RTSP
    public async Task Host_SeNormaliza_YElPuertoExplicitoPasaAlPuertoRtsp(string escrito, int puerto, string host, int puertoFinal)
    {
        var r = Tango3();
        r.Host = escrito;
        r.PuertoRtsp = puerto;
        var dto = await CrearAsync(r);
        Assert.Equal(host, dto.Host);
        Assert.Equal(puertoFinal, dto.PuertoRtsp);
    }

    [Theory]
    [InlineData("admin:clave@172.16.9.68")]
    [InlineData("usuario@172.16.9.68")]
    [InlineData("172.16.9.68 /x")]
    public async Task Host_ConUsuarioOBasura_SeRechaza(string escrito)
    {
        var r = Tango3();
        r.Host = escrito;
        Assert.True((await _camaras.CrearGrabadorAsync(r, Admin, SoloAdmin)).IsFailure);
    }

    [Fact]
    public async Task Validaciones_UsuarioYClaveJuntos_YAlgunaCredencial()
    {
        var sinClave = Tango3(clave: null);
        Assert.Contains("Falta la clave", (await _camaras.CrearGrabadorAsync(sinClave, Admin, SoloAdmin)).ErrorMessage);

        var nada = Tango3(clave: null);
        nada.Usuario = null;
        Assert.Contains("usuario y la clave", (await _camaras.CrearGrabadorAsync(nada, Admin, SoloAdmin)).ErrorMessage);

        // Sólo con el archivo (como el 46): sigue andando.
        nada.Credencial = "nvr";
        var soloArchivo = await CrearAsync(nada);
        Assert.False(soloArchivo.TieneClave);
        var config = await CamaraHabilitadaAsync(soloArchivo.GrabadorId);
        Assert.Equal("nvr", config.Grabador!.Credencial);
        Assert.Null(config.Grabador.Usuario);
        Assert.Null(config.Grabador.Clave);
    }

    [Fact]
    public async Task SinProteccionDeClaves_NoSeGuardaLaClave_ErrorClaro()
    {
        // Camaras (de la base) no tiene protector: como una API sin DataProtection:CarpetaLlaves.
        var r = await Camaras.CrearGrabadorAsync(Tango3(), Admin, SoloAdmin);
        Assert.True(r.IsFailure);
        Assert.Contains("DataProtection:CarpetaLlaves", r.ErrorMessage);
        Assert.DoesNotContain(ClaveFicticia, r.ErrorMessage);
        Assert.Empty(Context.Grabadores.AsNoTracking());

        var sinCarpeta = new ProtectorClavesGrabador(null);
        Assert.Throws<ProteccionClavesException>(() => sinCarpeta.Proteger(ClaveFicticia));
    }

    [Fact]
    public async Task OtrasLlaves_NoDescifran_ElServicioRecibeElMotivoYNoLaClave()
    {
        var dto = await CrearAsync(Tango3());
        await CamaraHabilitadaAsync(dto.GrabadorId);

        var otrasLlaves = Path.Combine(_llaves, "otras");
        var log = new LoggerQueGuarda();
        var conOtras = new CamaraService(new UnitOfWork(Context), ZonaPlanta, log.Para<CamaraService>(), permisos: null,
            protector: new ProtectorClavesGrabador(otrasLlaves));
        var config = (await conOtras.ObtenerConfiguracionAsync()).Single(c => c.Codigo == "T3-CAM05");

        Assert.Null(config.Grabador!.Clave);
        Assert.Equal(UsuarioFicticio, config.Grabador.Usuario);
        Assert.Contains("no pudo descifrar", config.Grabador.ErrorCredenciales);
        Assert.Contains(log.Mensajes, m => m.Contains("NVR-T3"));
        Assert.DoesNotContain(log.Mensajes, m => m.Contains(ClaveFicticia));
    }

    [Fact]
    public async Task Dvr_ConPlantillaDahua_ArmaLaRuta_YEnVivoUsaElSubtipo1()
    {
        var r = Tango3();
        r.Codigo = "DVR-T1";
        r.Tipo = "dvr";
        r.Host = "172.16.9.68";
        r.PlantillaRutaRtsp = "/cam/realmonitor?channel={canal}&subtype={subtipo}";
        var dto = await CrearAsync(r);
        Assert.Equal(TipoGrabador.Dvr, dto.Tipo);
        Assert.Equal(r.PlantillaRutaRtsp, dto.PlantillaEfectiva);

        var config = await CamaraHabilitadaAsync(dto.GrabadorId, "T1-CAM03", 3);
        Assert.Equal("/cam/realmonitor?channel=3&subtype=0", config.RutaRtsp);
        Assert.Equal(TipoGrabador.Dvr, config.Grabador!.Tipo);

        Context.ChangeTracker.Clear();
        var camara = await Context.Camaras.Include(c => c.Grabador).SingleAsync(c => c.Codigo == "T1-CAM03");
        Assert.Equal("/cam/realmonitor?channel=3&subtype=1", ClipCalibracionService.RutaEnVivo(camara));
    }

    [Fact]
    public async Task Dvr_SinPlantilla_UsaHikvision_YUnNvrNoGuardaPlantilla()
    {
        var r = Tango3();
        r.Tipo = "DVR";
        var dvr = await CrearAsync(r);
        Assert.Equal(Domain.Services.CamaraReglas.PlantillaHikvision, dvr.PlantillaEfectiva);
        Assert.Equal("/Streaming/Channels/501", (await CamaraHabilitadaAsync(dvr.GrabadorId)).RutaRtsp);

        var nvr = Tango3();
        nvr.Codigo = "NVR-OTRO";
        nvr.PlantillaRutaRtsp = "/cam/realmonitor?channel={canal}";
        var g = await CrearAsync(nvr);
        Assert.Null(g.PlantillaRutaRtsp);   // en un NVR se limpia

        var mala = Tango3();
        mala.Codigo = "DVR-MALO";
        mala.Tipo = "DVR";
        mala.PlantillaRutaRtsp = "rtsp://usuario:clave@otro/{canal}";
        Assert.True((await _camaras.CrearGrabadorAsync(mala, Admin, SoloAdmin)).IsFailure);
        mala.PlantillaRutaRtsp = "/Streaming/Channels/101";   // sin {canal}
        Assert.Contains("{canal}", (await _camaras.CrearGrabadorAsync(mala, Admin, SoloAdmin)).ErrorMessage);
    }

    /// <summary>
    /// La API entera: la Web (con sesión de administrador) nunca recibe la clave; api/camaras/configuracion sin la clave de
    /// ingesta da 401 (aunque haya sesión) y con ella trae usuario y clave descifrada.
    /// </summary>
    [Fact]
    public async Task Endpoints_LaWebNoVeLaClave_YLaConfiguracionExigeLaClaveDeIngesta()
    {
        const string claveIngesta = "clave-de-ingesta-ficticia-para-tests-1150";
        using var api = new ApiDePrueba(Base);
        using var conLlaves = api.WithWebHostBuilder(b =>
        {
            b.UseSetting(ClaveIngestaCalidadAttribute.ClaveConfiguracion, claveIngesta);
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<IProtectorClavesGrabador>();
                s.AddSingleton<IProtectorClavesGrabador>(new ProtectorClavesGrabador(_llaves));
            });
        });
        HttpClient Como(string usuario, params string[] roles)
        {
            var c = conLlaves.CreateClient();
            c.DefaultRequestHeaders.Add(AutenticacionDePrueba.EncabezadoUsuario, usuario);
            c.DefaultRequestHeaders.Add(AutenticacionDePrueba.EncabezadoRoles, string.Join(',', roles));
            return c;
        }
        var admin = Como("admin-api", RolesSistema.Administrador);

        var alta = await admin.PostAsJsonAsync("api/camaras/grabadores", Tango3());
        var cuerpoAlta = await alta.Content.ReadAsStringAsync();
        Assert.True(alta.IsSuccessStatusCode, cuerpoAlta);
        Assert.DoesNotContain(ClaveFicticia, cuerpoAlta);
        var grabador = JsonSerializer.Deserialize<GrabadorDto>(cuerpoAlta, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(grabador.TieneClave);

        var lineaId = Context.Lineas.AsNoTracking().OrderBy(l => l.LineaId).Select(l => l.LineaId).First();
        var camara = await admin.PostAsJsonAsync("api/camaras", new GuardarCamaraRequest
        {
            Codigo = "T3-CAM05", Nombre = "Cámara 5", LineaId = lineaId, GrabadorId = grabador.GrabadorId, NumeroCanalGrabador = 5,
            Cuenta = true, Magnitud = "PAQUETES", MetodoDeteccion = "PASOS", CantidadCarriles = 1, ControlaCalidad = false, Habilitada = true
        });
        Assert.True(camara.IsSuccessStatusCode, await camara.Content.ReadAsStringAsync());

        foreach (var url in new[] { "api/camaras/grabadores?incluirInactivos=true", "api/camaras", "api/camaras/1" })
            Assert.DoesNotContain(ClaveFicticia, await (await admin.GetAsync(url)).Content.ReadAsStringAsync());

        // Sin la clave de ingesta: 401, con o sin sesión.
        Assert.Equal(HttpStatusCode.Unauthorized, (await conLlaves.CreateClient().GetAsync("api/camaras/configuracion")).StatusCode);
        var sinClave = await admin.GetAsync("api/camaras/configuracion");
        Assert.Equal(HttpStatusCode.Unauthorized, sinClave.StatusCode);
        Assert.DoesNotContain(ClaveFicticia, await sinClave.Content.ReadAsStringAsync());
        var otraClave = conLlaves.CreateClient();
        otraClave.DefaultRequestHeaders.Add(ClaveIngestaCalidadAttribute.Header, "otra-clave-que-no-es-la-de-ingesta");
        Assert.Equal(HttpStatusCode.Unauthorized, (await otraClave.GetAsync("api/camaras/configuracion")).StatusCode);

        // Con la clave de ingesta (el servicio de conteo): usuario y clave descifrada.
        var servicio = conLlaves.CreateClient();
        servicio.DefaultRequestHeaders.Add(ClaveIngestaCalidadAttribute.Header, claveIngesta);
        var config = await servicio.GetFromJsonAsync<List<CamaraConfiguracionDto>>("api/camaras/configuracion");
        var t3 = config!.Single(c => c.Codigo == "T3-CAM05");
        Assert.Equal(UsuarioFicticio, t3.Grabador!.Usuario);
        Assert.Equal(ClaveFicticia, t3.Grabador.Clave);
    }

    /// <summary>Logger que guarda los mensajes ya formateados (y el texto de la excepción), para buscar la clave.</summary>
    private sealed class LoggerQueGuarda
    {
        public List<string> Mensajes { get; } = [];

        public ILogger<T> Para<T>() => new Logger<T>(this);

        private sealed class Logger<T>(LoggerQueGuarda destino) : ILogger<T>
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (destino.Mensajes)
                    destino.Mensajes.Add(formatter(state, exception) + " " + exception);
            }
        }
    }
}
