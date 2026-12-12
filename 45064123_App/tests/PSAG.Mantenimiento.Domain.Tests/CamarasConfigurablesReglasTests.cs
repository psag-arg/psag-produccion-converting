using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// Script 46 (cámaras configurables): funciones combinables, conexión sin credenciales, grabadores y calibración con
/// lista blanca de claves y rangos.
/// </summary>
public class CamarasConfigurablesReglasTests
{
    private static Camara Base() => new() { Codigo = "T2-CAM07", Nombre = "Cámara 7", LineaId = 1 };

    // ===================== Funciones combinables =====================

    [Fact]
    public void SoloDetectaParadas_SinContar_EsValida()
    {
        var c = Base();
        c.DetectaParadas = true;
        c.CreaDetenciones = true;
        c.MetodoDeteccion = MetodoDeteccionCamara.Pasos;
        Assert.Null(CamaraReglas.MotivoInvalida(c));
        Assert.True(c.LaAnalizaElServicio);
        Assert.False(c.EsConteo);
    }

    [Fact]
    public void LasTresFunciones_ALaVez_EsValida()
    {
        var c = Base();
        c.DetectaParadas = true;
        c.Cuenta = true;
        c.Magnitud = MagnitudProduccion.Paquetes;
        c.MetodoDeteccion = MetodoDeteccionCamara.Pasos;
        c.ControlaCalidad = true;
        c.ModeloCalidadId = 1;
        c.Habilitada = true;
        Assert.Null(CamaraReglas.MotivoInvalida(c));
    }

    [Fact]
    public void Calidad_SinModelo_EsValida_ModeloSinCalidad_No()
    {
        var c = Base();
        c.ControlaCalidad = true;
        c.Habilitada = true;
        Assert.Null(CamaraReglas.MotivoInvalida(c));
        c.ControlaCalidad = false;
        c.ModeloCalidadId = 3;
        Assert.Contains("modelo de calidad", CamaraReglas.MotivoInvalida(c));
    }

    [Fact]
    public void Habilitada_SinNingunaFuncion_NoEsValida()
    {
        var c = Base();
        c.Habilitada = true;
        Assert.Contains("al menos una función", CamaraReglas.MotivoInvalida(c));
        c.Habilitada = false;
        Assert.Null(CamaraReglas.MotivoInvalida(c));   // cargada pero apagada: sí
    }

    [Fact]
    public void ContarODetectar_SinMetodo_NoEsValida_YMetodoSinAnalizar_Tampoco()
    {
        var c = Base();
        c.DetectaParadas = true;
        Assert.Contains("método", CamaraReglas.MotivoInvalida(c));
        c.DetectaParadas = false;
        c.MetodoDeteccion = MetodoDeteccionCamara.Pasos;
        Assert.NotNull(CamaraReglas.MotivoInvalida(c));
    }

    [Fact]
    public void UmbralSinDetectarParadas_NoEsValido()
    {
        var c = Base();
        c.Cuenta = true;
        c.Magnitud = MagnitudProduccion.Bolsones;
        c.MetodoDeteccion = MetodoDeteccionCamara.Pasos;
        c.UmbralDetencionSegundos = 300;
        Assert.Contains("umbral", CamaraReglas.MotivoInvalida(c));
    }

    // ===================== Conexión =====================

    [Theory]
    [InlineData("/Streaming/Channels/801", true)]
    [InlineData("/cam/realmonitor?channel=1&subtype=0", true)]
    [InlineData("rtsp://usuario:clave@10.0.0.1/Streaming/Channels/801", false)]
    [InlineData("/Streaming/../../etc", false)]
    [InlineData("/x@otro-host/y", false)]
    [InlineData("//otro-host/y", false)]
    [InlineData("Streaming/Channels/801", false)]
    [InlineData("/con espacio", false)]
    public void RutaRtsp_SoloLaRuta(string ruta, bool valida) =>
        Assert.Equal(valida, CamaraReglas.MotivoRutaRtspInvalida(ruta) == null);

    [Fact]
    public void RutaEfectiva_PropiaOCanalYStream()
    {
        var c = Base();
        Assert.Null(CamaraReglas.RutaEfectiva(c));
        c.NumeroCanalGrabador = 8;
        Assert.Equal("/Streaming/Channels/801", CamaraReglas.RutaEfectiva(c));
        c.StreamGrabador = StreamGrabador.Secundario;
        Assert.Equal("/Streaming/Channels/802", CamaraReglas.RutaEfectiva(c));
        c.RutaRtsp = "/propia/1";
        Assert.Equal("/propia/1", CamaraReglas.RutaEfectiva(c));
    }

    [Fact]
    public void StreamDesconocido_NoEsValido()
    {
        var c = Base();
        c.StreamGrabador = "TERCIARIO";
        Assert.Contains("stream", CamaraReglas.MotivoInvalida(c));
    }

    private static Grabador Grabador(string host = "172.16.9.67", string credencial = "nvr", int puerto = 554) => new()
    {
        Codigo = "NVR-PLANTA", Nombre = "Grabador de planta", Host = host, Credencial = credencial, PuertoRtsp = puerto
    };

    [Theory]
    [InlineData("172.16.9.67", "nvr", 554, true)]
    [InlineData("nvr-planta.psag.local", "nvr_servicio", 554, true)]
    [InlineData("http://172.16.9.67", "nvr", 554, false)]
    [InlineData("admin@172.16.9.67", "nvr", 554, false)]
    [InlineData("172.16.9.67:554", "nvr", 554, false)]
    [InlineData("172.16.9.67", "../secretos/otro", 554, false)]
    [InlineData("172.16.9.67", "nvr.env", 554, false)]
    [InlineData("172.16.9.67", "c:\\nvr", 554, false)]
    [InlineData("172.16.9.67", "nvr", 0, false)]
    public void Grabador_SinCredencialesNiRutas(string host, string credencial, int puerto, bool valido) =>
        Assert.Equal(valido, CamaraReglas.MotivoGrabadorInvalido(Grabador(host, credencial, puerto)) == null);

    // ===================== T-1150 (script 48): host, credenciales, tipo y plantilla =====================

    [Theory]
    [InlineData("172.16.9.68", "172.16.9.68", null)]
    [InlineData("http://172.16.9.68", "172.16.9.68", null)]
    [InlineData("https://172.16.9.68/doc/page/login.asp", "172.16.9.68", null)]
    [InlineData("172.16.9.68:554", "172.16.9.68", 554)]
    [InlineData("rtsp://172.16.19.212:8554/Streaming/Channels/101", "172.16.19.212", 8554)]
    [InlineData("http://172.16.9.68:80", "172.16.9.68", null)]
    [InlineData(" NVR-T3.PSAG.LOCAL ", "nvr-t3.psag.local", null)]
    public void SepararHost_AceptaLoQueSeCopia(string escrito, string host, int? puerto) =>
        Assert.Equal((host, puerto), CamaraReglas.SepararHost(escrito));

    [Fact]
    public void Grabador_UsuarioYClaveJuntos_YAlgunaCredencial()
    {
        var g = Grabador();
        g.Usuario = "usuario";
        Assert.Contains("clave", CamaraReglas.MotivoGrabadorInvalido(g));
        g.ClaveCifrada = "cifrada";
        Assert.Null(CamaraReglas.MotivoGrabadorInvalido(g));
        g.Credencial = null;   // sin archivo: alcanza con usuario y clave
        Assert.Null(CamaraReglas.MotivoGrabadorInvalido(g));
        g.Usuario = null;
        g.ClaveCifrada = null;
        Assert.NotNull(CamaraReglas.MotivoGrabadorInvalido(g));
        g.Credencial = "nvr";
        g.Tipo = "IP";
        Assert.Contains("NVR", CamaraReglas.MotivoGrabadorInvalido(g));
    }

    [Theory]
    [InlineData(TipoGrabador.Nvr, null, 5, null, "/Streaming/Channels/501")]
    [InlineData(TipoGrabador.Nvr, null, 12, StreamGrabador.Secundario, "/Streaming/Channels/1202")]
    [InlineData(TipoGrabador.Dvr, null, 5, null, "/Streaming/Channels/501")]
    [InlineData(TipoGrabador.Dvr, "/cam/realmonitor?channel={canal}&subtype={subtipo}", 5, null, "/cam/realmonitor?channel=5&subtype=0")]
    [InlineData(TipoGrabador.Dvr, "/cam/realmonitor?channel={canal}&subtype={subtipo}", 5, StreamGrabador.Secundario, "/cam/realmonitor?channel=5&subtype=1")]
    [InlineData(TipoGrabador.Nvr, "/cam/realmonitor?channel={canal}", 5, null, "/Streaming/Channels/501")]
    public void RutaCanal_PorTipoYPlantilla(string tipo, string? plantilla, int canal, string? stream, string ruta) =>
        Assert.Equal(ruta, CamaraReglas.RutaCanal(new Grabador { Tipo = tipo, PlantillaRutaRtsp = plantilla }, canal, stream));

    [Theory]
    [InlineData("/cam/realmonitor?channel={canal}&subtype=0", true)]
    [InlineData("/Streaming/Channels/{canal}{stream}", true)]
    [InlineData("/Streaming/Channels/101", false)]                    // sin {canal}
    [InlineData("rtsp://u:c@otro/{canal}", false)]                     // usuario, clave u host
    [InlineData("/x/{canal}/{otro}", false)]                          // marcador desconocido
    [InlineData("/a/../{canal}", false)]
    public void Plantilla_SoloLaRuta_ConCanal(string plantilla, bool valida) =>
        Assert.Equal(valida, CamaraReglas.MotivoPlantillaInvalida(plantilla) == null);

    // ===================== Calibración =====================

    private static Camara Pasos(string? json)
    {
        var c = Base();
        c.DetectaParadas = true;
        c.Cuenta = true;
        c.Magnitud = MagnitudProduccion.Mangas;
        c.MetodoDeteccion = MetodoDeteccionCamara.Pasos;
        c.CalibracionJson = json;
        return c;
    }

    [Fact]
    public void Calibracion_SerializaSinNulos_YSeLeeIgual()
    {
        var cal = new CalibracionCamara
        {
            Fuente = new CalibracionFuente { Fps = 5 },
            Mangas = new CalibracionPasos
            {
                Mesa = new CalibracionRectangulo { X = 1120, Y = 160, Ancho = 960, Alto = 560 },
                UmbralPasoAlto = 15, UmbralPasoBajo = 4, SegundosMinimosEntrePasos = 2
            }
        };
        var json = CalibracionCamaraReglas.Serializar(cal)!;
        Assert.DoesNotContain("null", json);
        Assert.StartsWith("{\"Fuente\":{\"Fps\":5}", json);   // misma forma que ConteoCamara:Camaras del servicio
        Assert.Null(CamaraReglas.MotivoInvalida(Pasos(json)));
        var (leida, error) = CalibracionCamaraReglas.Leer(json);
        Assert.Null(error);
        Assert.Equal(960, leida!.Mangas!.Mesa!.Ancho);
        Assert.Null(CalibracionCamaraReglas.Serializar(new CalibracionCamara()));
    }

    [Theory]
    [InlineData("{\"Fuente\":{\"ArchivoCredenciales\":\"C:/otro.env\"}}")]
    [InlineData("{\"Fuente\":{\"RutaFfmpeg\":\"cmd.exe\"}}")]
    [InlineData("{\"Api\":{\"UrlBase\":\"http://otro\"}}")]
    [InlineData("{\"Camara\":\"OTRA\"}")]
    [InlineData("no es json")]
    public void Calibracion_ConClavesQueNoSonDeCalibracion_NoEsValida(string json) =>
        Assert.Contains("calibración", CamaraReglas.MotivoInvalida(Pasos(json)));

    [Fact]
    public void Calibracion_ZonaFueraDeLaImagen_UmbralesCruzados_YDetectorDesconocido_NoSonValidos()
    {
        Assert.Contains("fuera de la imagen", CamaraReglas.MotivoInvalida(Pasos(
            "{\"Mangas\":{\"Mesa\":{\"X\":2000,\"Y\":0,\"Ancho\":960,\"Alto\":100}}}")));
        Assert.Contains("menor que el alto", CamaraReglas.MotivoInvalida(Pasos(
            "{\"Mangas\":{\"UmbralPasoAlto\":5,\"UmbralPasoBajo\":5}}")));
        Assert.Contains("VENTANAS o MANGAS", CamaraReglas.MotivoInvalida(Pasos(
            "{\"Mangas\":{\"DetectorParadas\":\"OTRO\"}}")));
        Assert.Contains("de 1 a 30", CamaraReglas.MotivoInvalida(Pasos("{\"Fuente\":{\"Fps\":120}}")));
    }

    [Fact]
    public void Calibracion_DelOtroMetodo_NoEsValida()
    {
        Assert.Contains("PASOS", CamaraReglas.MotivoInvalida(Pasos(
            "{\"Zonas\":{\"Carriles\":[{\"Carril\":1,\"X\":100,\"Y\":100,\"Lado\":32}]}}")));
    }

    [Fact]
    public void Calibracion_Carriles_RepetidosOCantidadDistinta_NoEsValida()
    {
        var c = Base();
        c.Cuenta = true;
        c.Magnitud = MagnitudProduccion.Rollos;
        c.MetodoDeteccion = MetodoDeteccionCamara.Carriles;
        c.CantidadCarriles = 2;
        c.CalibracionJson = "{\"Zonas\":{\"Carriles\":[{\"Carril\":1,\"X\":100,\"Y\":100,\"Lado\":32},{\"Carril\":2,\"X\":300,\"Y\":100,\"Lado\":32}]}}";
        Assert.Null(CamaraReglas.MotivoInvalida(c));

        c.CantidadCarriles = 4;
        Assert.Contains("4 carriles", CamaraReglas.MotivoInvalida(c));

        c.CantidadCarriles = 2;
        c.CalibracionJson = c.CalibracionJson.Replace("\"Carril\":2", "\"Carril\":1");
        Assert.Contains("mismo número", CamaraReglas.MotivoInvalida(c));
    }

    [Fact]
    public void Calibracion_SinAnalisis_NoSeGuarda()
    {
        var c = Base();
        c.ControlaCalidad = true;
        c.CalibracionJson = "{\"Fuente\":{\"Fps\":5}}";
        Assert.NotNull(CamaraReglas.MotivoInvalida(c));
    }
}
