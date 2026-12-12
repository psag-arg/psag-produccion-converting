using System.Text.Json;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.ConteoCamara.Salida;
using PSAG.Mantenimiento.ConteoCamara.Video;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.ConteoCamara.Tests;

/// <summary>
/// Script 46: el servicio toma de Maestros → Cámaras la conexión (grabador, ruta) y la calibración (zonas, umbrales),
/// sólo con claves permitidas, sin tocar la calibración local, y reinicia la cámara si cambia.
/// </summary>
public class PlanCamarasMaestrosTests
{
    /// <summary>Carpeta de secretos con el separador del SO (así el test pasa en Windows y en Linux).</summary>
    private static readonly string Secretos = Path.Combine(Path.GetTempPath(), "PSAG", "secretos");

    private static OpcionesConteo Base() => new()
    {
        Camara = string.Empty,
        Fuente = new OpcionesFuente { ArchivoCredenciales = Path.Combine(Secretos, "nvr.env") },
        Api = new OpcionesApi { CarpetaPendientes = "pendientes" }
    };

    private static List<OpcionesConteo> Locales()
    {
        var c10 = new OpcionesConteo { Camara = "T2-CAM10", Metodo = MetodosConteo.Mangas, RutaPropia = true };
        c10.Fuente.RutaRtsp = "/Streaming/Channels/1001";
        c10.Fuente.ArchivoCredenciales = Path.Combine(Secretos, "nvr.env");
        c10.Mangas.UmbralPasoAlto = 15;
        var c09 = new OpcionesConteo { Camara = "T2-CAM09", Metodo = MetodosConteo.Carriles };
        c09.Zonas.Carriles = [new ZonaCarril { Carril = 1, X = 10, Y = 10 }, new ZonaCarril { Carril = 2, X = 20, Y = 10 },
                              new ZonaCarril { Carril = 3, X = 30, Y = 10 }, new ZonaCarril { Carril = 4, X = 40, Y = 10 }];
        return [c10, c09];
    }

    /// <summary>La remota tal como llega por HTTP: CamaraConfiguracionDto de la API → JSON → CamaraRemota.</summary>
    private static CamaraRemota Remota(CamaraConfiguracionDto dto) =>
        JsonSerializer.Deserialize<CamaraRemota>(JsonSerializer.Serialize(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web)), LoteConteo.Json)!;

    private static CamaraConfiguracionDto Dto(string codigo, string metodo = "PASOS", bool paradas = true, string? calibracion = null,
        GrabadorConexionDto? grabador = null, string? ruta = null, int? canal = null) => new()
    {
        Codigo = codigo, Nombre = codigo, LineaId = 1, Funcion = "CONTEO", Cuenta = true, Magnitud = "MANGAS",
        MetodoDeteccion = metodo, DetectaParadas = paradas, UmbralDetencionSegundos = 300, Canal = canal,
        Grabador = grabador, RutaRtsp = ruta, CalibracionJson = calibracion
    };

    private static string Json(CalibracionCamara c) => CalibracionCamaraReglas.Serializar(c)!;

    [Fact]
    public void CalibracionDeMaestros_PisaSoloLoQueTrae_YNoTocaLaLocal()
    {
        var locales = Locales();
        var cal = Json(new CalibracionCamara
        {
            Fuente = new CalibracionFuente { Fps = 4 },
            Mangas = new CalibracionPasos { Mesa = new CalibracionRectangulo { X = 1, Y = 2, Ancho = 300, Alto = 400 }, SegundosMinimosEntrePasos = 2.5 }
        });

        var (correr, sin) = PlanCamaras.Elegir(locales, [Remota(Dto("T2-CAM10", calibracion: cal))], Base());

        Assert.Empty(sin);
        var c10 = Assert.Single(correr);
        Assert.Equal(4, c10.Fuente.Fps);
        Assert.Equal(300, c10.Mangas.Mesa.Ancho);
        Assert.Equal(2.5, c10.Mangas.SegundosMinimosEntrePasos);
        Assert.Equal(15, c10.Mangas.UmbralPasoAlto);                     // lo que no trae queda como en el appsettings
        Assert.Equal("/Streaming/Channels/1001", c10.Fuente.RutaEfectiva);
        // La calibración local (cargada del appsettings) no se tocó: copia profunda.
        Assert.Equal(960, locales[0].Mangas.Mesa.Ancho);
        Assert.Equal(10, locales[0].Fuente.Fps);
    }

    [Fact]
    public void CarrilesDeMaestros_ReemplazanALosLocales()
    {
        var cal = Json(new CalibracionCamara
        {
            Zonas = new CalibracionCarriles { Carriles = [new CalibracionCarril { Carril = 1, X = 100, Y = 200, Lado = 40 }, new CalibracionCarril { Carril = 2, X = 300, Y = 200, Lado = 40 }] }
        });

        var (correr, _) = PlanCamaras.Elegir(Locales(), [Remota(Dto("T2-CAM09", metodo: "CARRILES", calibracion: cal, canal: 9))], Base());

        var c09 = Assert.Single(correr);
        Assert.Equal([1, 2], c09.Zonas.Carriles.Select(k => k.Carril));   // no 6: el binder no los agrega a los 4 locales
        Assert.Equal(MetodosConteo.Carriles, c09.Metodo);
        Assert.Equal("/Streaming/Channels/901", c09.Fuente.RutaEfectiva);
    }

    [Theory]
    [InlineData("{\"Fuente\":{\"ArchivoCredenciales\":\"C:/otro/clave.env\"}}")]
    [InlineData("{\"Fuente\":{\"RutaFfmpeg\":\"C:/Windows/System32/cmd.exe\"}}")]
    [InlineData("{\"Fuente\":{\"RutaRtsp\":\"/otra\"}}")]
    [InlineData("{\"Api\":{\"UrlBase\":\"http://otro/\"}}")]
    [InlineData("{\"Mangas\":{\"Mesa\":{\"X\":1,\"Y\":1,\"Ancho\":10,\"Alto\":10,\"Extra\":1}}}")]
    [InlineData("{\"Mangas\":{\"DetectorParadas\":\"OTRO\"}}")]
    [InlineData("[1,2]")]
    [InlineData("no es json")]
    public void CalibracionConClavesNoPermitidas_NoCorre_YDiceElMotivo(string json)
    {
        var locales = Locales();
        var (correr, sin) = PlanCamaras.Elegir(locales, [Remota(Dto("T2-CAM10", calibracion: json))], Base());

        Assert.Empty(correr);
        Assert.Contains("alibración", Assert.Single(sin).Motivo);
        Assert.Equal(Path.Combine(Secretos, "nvr.env"), locales[0].Fuente.ArchivoCredenciales);
    }

    [Fact]
    public void ConGrabadorDeMaestros_CredencialDeLaCarpeta_HostGrabador_YRuta()
    {
        var grabador = new GrabadorConexionDto { Codigo = "NVR-PLANTA", Host = "172.16.9.67", PuertoRtsp = 10554, Credencial = "nvr_servicio" };

        var (correr, _) = PlanCamaras.Elegir(Locales(), [Remota(Dto("T2-CAM10", grabador: grabador, ruta: "/Streaming/Channels/1002"))], Base());

        var c10 = Assert.Single(correr);
        Assert.Equal(Path.Combine(Secretos, "nvr_servicio.env"), c10.Fuente.ArchivoCredenciales);
        Assert.Equal("172.16.9.67", c10.Fuente.HostGrabador);
        Assert.Equal(10554, c10.Fuente.PuertoRtsp);
        Assert.Equal("/Streaming/Channels/1002", c10.Fuente.RutaEfectiva);
    }

    [Theory]
    [InlineData("..\\..\\Windows\\win", "172.16.9.67", "/Streaming/Channels/801")]
    [InlineData("nvr", "admin@172.16.9.67", "/Streaming/Channels/801")]
    [InlineData("nvr", "172.16.9.67", "rtsp://u:c@otro/801")]
    [InlineData("nvr", "172.16.9.67", null)]
    public void ConGrabadorInvalido_NoCorre(string credencial, string host, string? ruta)
    {
        var grabador = new GrabadorConexionDto { Codigo = "NVR", Host = host, PuertoRtsp = 554, Credencial = credencial };
        var (correr, sin) = PlanCamaras.Elegir(Locales(), [Remota(Dto("T2-CAM10", grabador: grabador, ruta: ruta))], Base());
        Assert.Empty(correr);
        Assert.NotNull(Assert.Single(sin).Motivo);
    }

    [Fact]
    public void CamaraSoloDeMaestros_SinAppsettings_CorreConLaBase()
    {
        var cal = Json(new CalibracionCamara { Mangas = new CalibracionPasos { Mesa = new CalibracionRectangulo { X = 0, Y = 0, Ancho = 2560, Alto = 1440 }, UsarRodillo = false } });
        var grabador = new GrabadorConexionDto { Codigo = "NVR", Host = "172.16.9.67", PuertoRtsp = 554, Credencial = "nvr" };

        var (correr, sin) = PlanCamaras.Elegir(Locales(),
            [Remota(Dto("T2-CAM08", paradas: false, calibracion: cal, grabador: grabador, ruta: "/Streaming/Channels/801"))], Base());

        Assert.Empty(sin);
        var c08 = Assert.Single(correr);
        Assert.Equal("T2-CAM08", c08.Camara);
        Assert.Equal(MetodosConteo.Mangas, c08.Metodo);   // pasos por una zona
        Assert.False(c08.DetectaParadas);
        Assert.False(c08.Mangas.UsarRodillo);
        Assert.Equal(Path.Combine("pendientes", "T2-CAM08"), c08.Api.CarpetaPendientes);   // su propia carpeta de lotes
    }

    [Fact]
    public void CamaraSoloDeMaestros_DeCarrilesSinCarriles_NoUsaLosDeLa09()
    {
        var baseConCarriles = Base();
        baseConCarriles.Zonas.Carriles = [new ZonaCarril { Carril = 1, X = 10, Y = 10 }];   // los de zonas-camara.json (la 09)
        var cal = Json(new CalibracionCamara { Analisis = new CalibracionAnalisis { FrecuenciaNominalHz = 2.5 } });

        var (correr, sin) = PlanCamaras.Elegir(Locales(), [Remota(Dto("T3-CAM05", metodo: "CARRILES", calibracion: cal, canal: 5))], baseConCarriles);

        Assert.Empty(correr);
        Assert.Contains("sin carriles", Assert.Single(sin).Motivo);
    }

    [Fact]
    public void CamaraSinCalibracionLocalNiDeMaestros_NoCorre()
    {
        var (correr, sin) = PlanCamaras.Elegir(Locales(), [Remota(Dto("T2-CAM07"))], Base());
        Assert.Empty(correr);
        Assert.Contains("sin calibración", Assert.Single(sin).Motivo);
    }

    [Fact]
    public void Huella_CambiaSiCambiaLaCalibracion_YNoSiNo()
    {
        Huella(null, out var sinCal);
        Huella(null, out var sinCal2);
        Huella(Json(new CalibracionCamara { Mangas = new CalibracionPasos { UmbralPasoAlto = 18 } }), out var conCal);

        Assert.Equal(sinCal, sinCal2);
        Assert.NotEqual(sinCal, conCal);

        static void Huella(string? cal, out string huella) =>
            huella = Assert.Single(PlanCamaras.Elegir(Locales(), [Remota(Dto("T2-CAM10", calibracion: cal))], Base()).Correr).Huella();
    }

    /// <summary>T-1150: el host se acepta como lo copia IT o el navegador y queda sólo el host (el puerto va aparte).</summary>
    [Theory]
    [InlineData("172.16.9.67", "172.16.9.67")]
    [InlineData("172.16.9.67:554", "172.16.9.67")]
    [InlineData("http://172.16.9.68", "172.16.9.68")]
    [InlineData("http://172.16.9.68/", "172.16.9.68")]
    [InlineData("rtsp://172.16.19.212:554/Streaming", "172.16.19.212")]
    [InlineData("NVR.PSAG.LOCAL", "nvr.psag.local")]
    public void NormalizarHost(string escrito, string host) =>
        Assert.Equal(host, CredencialesNvr.NormalizarHost(escrito));
}
