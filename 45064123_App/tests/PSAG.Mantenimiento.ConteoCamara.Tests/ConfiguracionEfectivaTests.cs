using Microsoft.Extensions.Configuration;

namespace PSAG.Mantenimiento.ConteoCamara.Tests;

/// <summary>
/// T-1143: el log de la configuración efectiva de cada cámara y sus advertencias (paradas por pasos sin rodillo, zonas
/// fuera de la imagen), con la cámara 10 del appsettings del repo y la calibración de Maestros encima.
/// </summary>
public class ConfiguracionEfectivaTests
{
    private static readonly string Appsettings = Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "PSAG.Mantenimiento.ConteoCamara", "appsettings.json");

    /// <summary>T2-CAM10 como la corre el servicio: appsettings + Maestros (PASOS, detecta paradas) + CalibracionJson.</summary>
    private static OpcionesConteo Cam10(string? calibracionJson)
    {
        var config = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(Appsettings), optional: false).Build();
        var remota = new CamaraRemota
        {
            Codigo = "T2-CAM10", Funcion = "CONTEO", Cuenta = true, MetodoDeteccion = "PASOS", DetectaParadas = true,
            CalibracionJson = calibracionJson
        };
        var (correr, sin) = PlanCamaras.Elegir(OpcionesConteo.CargarCamaras(config), [remota], OpcionesConteo.CargarBase(config));
        Assert.Empty(sin);
        return Assert.Single(correr);
    }

    [Fact]
    public void Cam10DelAppsettings_TextoCompleto_SinAdvertencias()
    {
        var o = Cam10(null);
        var texto = ConfiguracionEfectiva.Texto(o);

        Assert.Equal(
            "método MANGAS, paradas VENTANAS, stream /Streaming/Channels/1001, 5 fps a 320x180, imagen 2560x1440, " +
            "mesa 1120,160 960x560 [140,20-260,90], rodillo 240,80 320x480 [30,10-70,70], gira >= 6, quieto >= 0.5, " +
            "pasos 15/4/2 s, A 6, E 0.9, F sí, ventana 10 s, confirmar 2",
            texto);
        Assert.Empty(ConfiguracionEfectiva.Advertencias(o));
    }

    [Fact]
    public void MaestrosSinRodillo_AdvierteQueTodasSalenSinMangas()
    {
        var o = Cam10("""{"Mangas":{"AnchoImagen":2560,"AltoImagen":1440,"Mesa":{"X":1120,"Y":160,"Ancho":960,"Alto":560},"UsarRodillo":false}}""");

        Assert.Contains("SIN rodillo", ConfiguracionEfectiva.Texto(o));
        var aviso = Assert.Single(ConfiguracionEfectiva.Advertencias(o));
        Assert.Contains("SIN_MANGAS", aviso);
    }

    [Fact]
    public void MaestrosConZonasEnPxDeOtroTamano_AdvierteZonasFueraDeLaImagen()
    {
        // Plantilla en px de 2560 x 1440 con el tamaño de un video de 960 x 540 (sin escalar las zonas).
        var o = Cam10("""{"Mangas":{"AnchoImagen":960,"AltoImagen":540,"UsarRodillo":true}}""");

        var avisos = ConfiguracionEfectiva.Advertencias(o);
        Assert.Equal(2, avisos.Count);
        Assert.Contains(avisos, a => a.StartsWith("la zona de la mesa 1120,160 960x560 queda fuera de la imagen 960x540"));
        Assert.Contains(avisos, a => a.StartsWith("la zona del rodillo 240,80 320x480 queda fuera de la imagen 960x540"));
        Assert.Contains("mesa 1120,160 960x560 [vacía]", ConfiguracionEfectiva.Texto(o));
    }

    [Fact]
    public void SinDetectarParadas_NoAdvierteElRodillo()
    {
        var o = Cam10("""{"Mangas":{"UsarRodillo":false}}""");
        o.DetectaParadas = false;
        Assert.Contains("paradas no detecta", ConfiguracionEfectiva.Texto(o));
        Assert.Empty(ConfiguracionEfectiva.Advertencias(o));
    }
}
