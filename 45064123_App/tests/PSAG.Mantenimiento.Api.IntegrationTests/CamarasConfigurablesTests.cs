using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;
using PSAG.Mantenimiento.Infrastructure.Repositories;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// Script 46 (pedido del 01/12/2026): cámaras configurables desde Maestros → Cámaras. Funciones combinables, grabadores
/// sin credenciales, modelos de calidad, calibración validada y lo que recibe el servicio de conteo; cada función graba
/// lo suyo (minutos con cantidad sólo si cuenta).
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class CamarasConfigurablesTests : CalidadTestBase
{
    private readonly ConteoCamaraService _conteo;
    private readonly DateTimeOffset _dia;

    public CamarasConfigurablesTests()
    {
        var unitOfWork = new UnitOfWork(Context);
        _conteo = new ConteoCamaraService(unitOfWork, NuevoTurnosProduccion(unitOfWork), ZonaPlanta, NullLogger<ConteoCamaraService>.Instance);
        var hoy = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ZonaPlanta).Date;
        _dia = new DateTimeOffset(hoy.AddDays(-2).AddHours(10), TimeSpan.FromHours(-3));
    }

    private static readonly string[] SoloAdmin = [RolesSistema.Administrador];

    private async Task<GrabadorDto> GrabadorAsync(string codigo = "NVR-PLANTA", string host = "172.16.9.67")
    {
        var r = await Camaras.CrearGrabadorAsync(new GuardarGrabadorRequest
        {
            Codigo = codigo, Nombre = "Grabador de planta", Host = host, PuertoRtsp = 554, Credencial = "NVR"
        }, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return r.Value!;
    }

    private async Task<ModeloCalidad> ModeloAsync(bool activo = true)
    {
        var m = new ModeloCalidad
        {
            Codigo = "FALTANTE_PAQUETE_BOLSON" + (activo ? "" : "_VIEJO"), Nombre = "Falta un paquete en el bolsón",
            Estado = EstadoModeloCalidad.EnDesarrollo, Activo = activo, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
        };
        Context.Add(m);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        return m;
    }

    private GuardarCamaraRequest Bolsones(int? grabadorId = null) => new()
    {
        Codigo = "T2-CAM08", Nombre = "Cámara 8 - embolsadora", LineaId = Tango2.LineaId,
        GrabadorId = grabadorId, NumeroCanalGrabador = 8,
        Cuenta = true, Magnitud = "BOLSONES", MetodoDeteccion = "PASOS", CantidadCarriles = 1, ControlaCalidad = false,
        Calibracion = new CalibracionCamara
        {
            Fuente = new CalibracionFuente { Fps = 5 },
            Mangas = new CalibracionPasos
            {
                AnchoImagen = 2560, AltoImagen = 1440,
                Mesa = new CalibracionRectangulo { X = 800, Y = 300, Ancho = 900, Alto = 700 },
                UsarRodillo = false, UmbralPasoAlto = 12, UmbralPasoBajo = 4, SegundosMinimosEntrePasos = 2
            }
        },
        Habilitada = true
    };

    [Fact]
    public async Task Alta_ConGrabadorYCalibracion_LoRecibeElServicio()
    {
        var grabador = await GrabadorAsync();
        Assert.Equal("nvr", grabador.Credencial);   // normalizada

        var r = await Camaras.CrearAsync(Bolsones(grabador.GrabadorId), Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.Equal("/Streaming/Channels/801", r.Value!.RutaEfectiva);
        Assert.Equal(900, r.Value.Calibracion!.Mangas!.Mesa!.Ancho);
        Assert.Equal(FuncionCamara.Conteo, r.Value.Funcion);   // compatibilidad: la analiza el servicio

        var config = (await Camaras.ObtenerConfiguracionAsync()).Single(c => c.Codigo == "T2-CAM08");
        Assert.Equal("172.16.9.67", config.Grabador!.Host);
        Assert.Equal("nvr", config.Grabador.Credencial);
        Assert.Equal("/Streaming/Channels/801", config.RutaRtsp);
        Assert.True(config.Cuenta);
        Assert.False(config.DetectaParadas);
        // Misma forma que ConteoCamara:Camaras del servicio, sin nulos.
        using var json = JsonDocument.Parse(config.CalibracionJson!);
        Assert.Equal(900, json.RootElement.GetProperty("Mangas").GetProperty("Mesa").GetProperty("Ancho").GetInt32());
        Assert.DoesNotContain("null", config.CalibracionJson);

        // Sin grabador ni calibración, como hasta el script 46: el servicio usa su appsettings.
        var vieja = (await Camaras.ObtenerConfiguracionAsync()).Single(c => c.Codigo == "TEST-CAM-T2");
        Assert.Null(vieja.Grabador);
        Assert.Null(vieja.CalibracionJson);
    }

    /// <summary>
    /// T-1143: la plantilla de la pantalla (px de 2560 x 1440) con el tamaño de un video de 960 x 540 sin escalar las
    /// zonas: el rodillo y la mesa quedan fuera de la imagen y no se guarda (400 con el motivo).
    /// </summary>
    [Fact]
    public async Task Calibracion_ZonasSinEscalarAlTamanoDeLaImagen_NoSeGuarda()
    {
        var request = Bolsones();
        request.DetectaParadas = true;
        request.Calibracion!.Mangas = new CalibracionPasos
        {
            AnchoImagen = 960, AltoImagen = 540,
            Mesa = new CalibracionRectangulo { X = 420, Y = 60, Ancho = 360, Alto = 210 },
            Rodillo = new CalibracionRectangulo { X = 240, Y = 80, Ancho = 320, Alto = 480 },
            UsarRodillo = true
        };
        var r = await Camaras.CrearAsync(request, Admin, SoloAdmin);
        Assert.True(r.IsFailure);
        Assert.Equal("VALIDATION", r.ErrorCode);
        Assert.Contains("La zona del rodillo queda fuera de la imagen (960x540)", r.ErrorMessage);

        request.Calibracion.Mangas.Rodillo = new CalibracionRectangulo { X = 90, Y = 30, Ancho = 120, Alto = 180 };
        request.Calibracion.Mangas.Mesa = new CalibracionRectangulo { X = 1120, Y = 160, Ancho = 960, Alto = 560 };
        r = await Camaras.CrearAsync(request, Admin, SoloAdmin);
        Assert.True(r.IsFailure);
        Assert.Contains("La zona de pasos queda fuera de la imagen (960x540)", r.ErrorMessage);

        // Escaladas, se guarda y no hay aviso (mira el rodillo).
        request.Calibracion.Mangas.Mesa = new CalibracionRectangulo { X = 420, Y = 60, Ancho = 360, Alto = 210 };
        r = await Camaras.CrearAsync(request, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.Null(r.Value!.AvisoCalibracion);
    }

    /// <summary>T-1143: detecta paradas por pasos sin rodillo: se guarda, pero con aviso (todas las paradas serían SIN_MANGAS).</summary>
    [Fact]
    public async Task Calibracion_ParadasPorPasosSinRodillo_SeGuardaConAviso()
    {
        var request = Bolsones();   // UsarRodillo = false
        request.DetectaParadas = true;
        var r = await Camaras.CrearAsync(request, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.Contains("SIN_MANGAS", r.Value!.AvisoCalibracion);
        Assert.Contains("SIN_MANGAS", (await Camaras.ObtenerPorIdAsync(r.Value.CamaraId))!.AvisoCalibracion);

        // Sin paradas (sólo cuenta, como la 8) no corresponde el aviso.
        var bolsones = await Camaras.ActualizarAsync(r.Value.CamaraId, Bolsones(), Admin, SoloAdmin);
        Assert.True(bolsones.IsSuccess, bolsones.ErrorMessage);
        Assert.Null(bolsones.Value!.AvisoCalibracion);
    }

    [Fact]
    public async Task Calibracion_Invalida_NoSeGuarda()
    {
        var request = Bolsones();
        request.Calibracion!.Mangas!.Mesa = new CalibracionRectangulo { X = 2000, Y = 0, Ancho = 900, Alto = 100 };
        var r = await Camaras.CrearAsync(request, Admin, SoloAdmin);
        Assert.True(r.IsFailure);
        Assert.Contains("fuera de la imagen", r.ErrorMessage);

        request = Bolsones();
        request.MetodoDeteccion = "CARRILES";   // calibración de pasos en una cámara de carriles
        Assert.True((await Camaras.CrearAsync(request, Admin, SoloAdmin)).IsFailure);
    }

    [Fact]
    public async Task CalibracionVacia_QuedaNull_YUsaLaDelServicio()
    {
        var request = Bolsones();
        request.Calibracion = new CalibracionCamara { Fuente = null };
        var r = await Camaras.CrearAsync(request, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.Null(r.Value!.Calibracion);
        Assert.Null((await Context.Camaras.AsNoTracking().SingleAsync(c => c.Codigo == "T2-CAM08")).CalibracionJson);
    }

    [Fact]
    public async Task Grabador_InactivoOInexistente_NoSePuedeUsar_YNoSeDesactivaEnUso()
    {
        Assert.Contains("grabador", (await Camaras.CrearAsync(Bolsones(9999), Admin, SoloAdmin)).ErrorMessage);

        var grabador = await GrabadorAsync();
        var conRutaSinCanal = Bolsones(grabador.GrabadorId);
        conRutaSinCanal.NumeroCanalGrabador = null;
        Assert.Contains("canal", (await Camaras.CrearAsync(conRutaSinCanal, Admin, SoloAdmin)).ErrorMessage);

        Assert.True((await Camaras.CrearAsync(Bolsones(grabador.GrabadorId), Admin, SoloAdmin)).IsSuccess);
        var desactivar = new GuardarGrabadorRequest { Codigo = grabador.Codigo, Nombre = grabador.Nombre, Host = grabador.Host, PuertoRtsp = 554, Credencial = "nvr", Activo = false };
        var r = await Camaras.ActualizarGrabadorAsync(grabador.GrabadorId, desactivar, Admin, SoloAdmin);
        Assert.True(r.IsFailure);
        Assert.Contains("1 cámara", r.ErrorMessage);
        Assert.Equal(1, (await Camaras.ObtenerGrabadoresAsync(false)).Single().Camaras);
    }

    [Fact]
    public async Task Grabador_ValidaHostYCredencial_CodigoUnico_YSoloAdministrador()
    {
        var conClave = await Camaras.CrearGrabadorAsync(new GuardarGrabadorRequest
        {
            Codigo = "NVR-X", Nombre = "X", Host = "admin:clave@172.16.9.67", Credencial = "nvr"
        }, Admin, SoloAdmin);
        Assert.True(conClave.IsFailure);

        var conRuta = await Camaras.CrearGrabadorAsync(new GuardarGrabadorRequest
        {
            Codigo = "NVR-X", Nombre = "X", Host = "172.16.9.67", Credencial = "..\\..\\Windows\\win"
        }, Admin, SoloAdmin);
        Assert.True(conRuta.IsFailure);

        await GrabadorAsync();
        Assert.Contains("Ya hay un grabador", (await Camaras.CrearGrabadorAsync(new GuardarGrabadorRequest
        {
            Codigo = "nvr-planta", Nombre = "Otro", Host = "172.16.9.68", Credencial = "nvr"
        }, Admin, SoloAdmin)).ErrorMessage);

        Assert.Equal("FORBIDDEN", (await Camaras.CrearGrabadorAsync(new GuardarGrabadorRequest
        {
            Codigo = "NVR-Y", Nombre = "Y", Host = "172.16.9.68", Credencial = "nvr"
        }, Supervisor, [RolesSistema.Supervisor])).ErrorCode);
    }

    [Fact]
    public async Task Calidad_ConModelo_YLasTresFunciones()
    {
        var modelo = await ModeloAsync();
        var inactivo = await ModeloAsync(activo: false);
        Assert.Equal(["FALTANTE_PAQUETE_BOLSON"], (await Camaras.ObtenerModelosCalidadAsync()).Select(m => m.Codigo));

        var request = new GuardarCamaraRequest
        {
            Codigo = "T2-CAM07", Nombre = "Cámara 7 - empaquetadora", LineaId = Tango2.LineaId, NumeroCanalGrabador = 7,
            DetectaParadas = false, Cuenta = true, Magnitud = "PAQUETES", MetodoDeteccion = "PASOS",
            ControlaCalidad = true, ModeloCalidadId = inactivo.ModeloCalidadId, Habilitada = true
        };
        Assert.Contains("modelo de calidad", (await Camaras.CrearAsync(request, Admin, SoloAdmin)).ErrorMessage);

        request.ModeloCalidadId = modelo.ModeloCalidadId;
        request.DetectaParadas = true;
        var r = await Camaras.CrearAsync(request, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.True(r.Value!.DetectaParadas && r.Value.Cuenta && r.Value.ControlaCalidad);
        Assert.Equal("Falta un paquete en el bolsón", r.Value.ModeloCalidadNombre);

        // Sacarle la calidad limpia el modelo.
        request.ControlaCalidad = false;
        var sinCalidad = await Camaras.ActualizarAsync(r.Value.CamaraId, request, Admin, SoloAdmin);
        Assert.True(sinCalidad.IsSuccess, sinCalidad.ErrorMessage);
        Assert.Null(sinCalidad.Value!.ModeloCalidadId);
    }

    [Fact]
    public async Task SoloCalidad_ElServicioDeConteoNoLaCorre_YNoLeAceptaMinutos()
    {
        var r = await Camaras.CrearAsync(new GuardarCamaraRequest
        {
            Codigo = "T2-CAM05", Nombre = "Calidad", LineaId = Tango2.LineaId, NumeroCanalGrabador = 5,
            Cuenta = false, ControlaCalidad = true, Magnitud = "MANGAS", MetodoDeteccion = "PASOS",
            Calibracion = new CalibracionCamara { Fuente = new CalibracionFuente { Fps = 5 } }, Habilitada = true
        }, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.Null(r.Value!.Magnitud);           // lo que no aplica se limpia
        Assert.Null(r.Value.MetodoDeteccion);
        Assert.Null(r.Value.Calibracion);
        Assert.Equal(FuncionCamara.Calidad, (await Camaras.ObtenerConfiguracionAsync()).Single(c => c.Codigo == "T2-CAM05").Funcion);

        var ingesta = await _conteo.IngestarAsync(new IngestaConteoCamaraRequest
        {
            Camara = "T2-CAM05", Minutos = [new MinutoCamaraIngesta { Minuto = _dia, Carril = 1, Cantidad = 3, SegundosMarcha = 60, Estado = "MARCHA" }]
        });
        Assert.True(ingesta.IsFailure);
    }

    [Fact]
    public async Task SoloParadas_GrabaElMinutoSinCantidad()
    {
        var r = await Camaras.CrearAsync(new GuardarCamaraRequest
        {
            Codigo = "T2-CAM06", Nombre = "Paradas del gofrador", LineaId = Tango2.LineaId, NumeroCanalGrabador = 6,
            DetectaParadas = true, CreaDetenciones = true, UmbralDetencionSegundos = 120, Cuenta = false, MetodoDeteccion = "PASOS",
            Habilitada = true
        }, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.Equal(FuncionCamara.Conteo, (await Camaras.ObtenerConfiguracionAsync()).Single(c => c.Codigo == "T2-CAM06").Funcion);

        var ingesta = await _conteo.IngestarAsync(new IngestaConteoCamaraRequest
        {
            Camara = "T2-CAM06",
            Minutos = [new MinutoCamaraIngesta { Minuto = _dia, Carril = 1, Cantidad = 9, SegundosMarcha = 40, SegundosParada = 20, Estado = "MARCHA" }]
        });
        Assert.True(ingesta.IsSuccess, ingesta.ErrorMessage);
        var minuto = await Context.ConteosCamaraMinuto.AsNoTracking().SingleAsync(m => m.CamaraId == r.Value!.CamaraId);
        Assert.Equal(0m, minuto.Cantidad);         // no cuenta: la cantidad no entra a la producción
        Assert.Equal(20, minuto.SegundosParada);   // el estado y los segundos sí
    }

    [Fact]
    public async Task PutSinCalibracion_LaConserva_YConReemplazar_VuelveALaDelServicio()
    {
        var creada = await Camaras.CrearAsync(Bolsones(), Admin, SoloAdmin);
        Assert.True(creada.IsSuccess, creada.ErrorMessage);
        var id = creada.Value!.CamaraId;

        var sinCalibracion = Bolsones();
        sinCalibracion.Calibracion = null;          // un cliente viejo o un script: no la manda
        sinCalibracion.Habilitada = false;
        var r = await Camaras.ActualizarAsync(id, sinCalibracion, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.Equal(900, r.Value!.Calibracion!.Mangas!.Mesa!.Ancho);

        sinCalibracion.ReemplazarCalibracion = true;   // la pantalla: "usar la del servicio"
        r = await Camaras.ActualizarAsync(id, sinCalibracion, Admin, SoloAdmin);
        Assert.Null(r.Value!.Calibracion);
    }

    [Fact]
    public async Task GrabadorInactivo_LaConfiguracionIgualLoManda()
    {
        var grabador = await GrabadorAsync();
        Assert.True((await Camaras.CrearAsync(Bolsones(grabador.GrabadorId), Admin, SoloAdmin)).IsSuccess);
        var g = await Context.Grabadores.SingleAsync();
        g.Activo = false;                             // sólo editando la base
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var config = (await Camaras.ObtenerConfiguracionAsync()).Single(c => c.Codigo == "T2-CAM08");
        Assert.Equal("172.16.9.67", config.Grabador!.Host);   // no cae al grabador del appsettings
    }

    [Fact]
    public async Task RequestViejo_ConFuncion_SigueAndando()
    {
        var r = await Camaras.CrearAsync(new GuardarCamaraRequest
        {
            Codigo = "T2-CAM11", Nombre = "Vieja", LineaId = Tango2.LineaId, Funcion = "CONTEO", Magnitud = "MANGAS",
            MetodoDeteccion = "PASOS", DetectaParadas = true, Habilitada = true
        }, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.True(r.Value!.Cuenta);
        Assert.False(r.Value.ControlaCalidad);
    }
}
