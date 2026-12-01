using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests;

/// <summary>Script 46: lo que la pantalla de Maestros → Cámaras manda de la calibración y cómo muestra la conexión.</summary>
public class CalibracionUiTests
{
    [Fact]
    public void Limpiar_SacaLoVacioYLaSeccionDelOtroMetodo()
    {
        var c = CalibracionUi.Inicial(CalibracionUi.Pasos, null);
        c.Fuente = new CalibracionFuenteDto();
        c.Analisis = new CalibracionAnalisisDto();
        c.Zonas = new CalibracionCarrilesDto { Carriles = [] };

        var r = CalibracionUi.Limpiar(c, CalibracionUi.Pasos)!;

        Assert.Null(r.Fuente);
        Assert.Null(r.Analisis);
        Assert.Null(r.Zonas);
        Assert.Equal(960, r.Mangas!.Mesa!.Ancho);
        Assert.NotNull(c.Zonas);   // no toca la que se está editando
    }

    [Fact]
    public void Limpiar_TodoVacio_EsNull_YUsaLaDelServicio()
    {
        Assert.Null(CalibracionUi.Limpiar(null, CalibracionUi.Pasos));
        Assert.Null(CalibracionUi.Limpiar(new CalibracionCamaraDto { Fuente = new(), Analisis = new(), Mangas = new() }, CalibracionUi.Pasos));
        // Carriles en una cámara de pasos: se descartan.
        Assert.Null(CalibracionUi.Limpiar(CalibracionUi.Inicial(CalibracionUi.Carriles, 4), CalibracionUi.Pasos));
    }

    [Fact]
    public void Limpiar_SinRodillo_NoMandaLaZonaDelRodillo()
    {
        var c = CalibracionUi.Inicial(CalibracionUi.Pasos, null);
        c.Mangas!.Rodillo = new CalibracionRectanguloDto { X = 1, Y = 1, Ancho = 10, Alto = 10 };
        c.Mangas.UsarRodillo = false;
        Assert.Null(CalibracionUi.Limpiar(c, CalibracionUi.Pasos)!.Mangas!.Rodillo);
    }

    [Fact]
    public void Inicial_Carriles_RepartidosALoAncho()
    {
        var c = CalibracionUi.Inicial(CalibracionUi.Carriles, 4);
        Assert.Equal([320, 960, 1600, 2240], c.Zonas!.Carriles!.Select(k => k.X));
        Assert.All(c.Zonas.Carriles!, k => Assert.Equal(960, k.Y));
        Assert.Null(c.Mangas);
    }

    [Fact]
    public void AplicarZona_MueveLaZonaYElRodillo()
    {
        var c = CalibracionUi.Inicial(CalibracionUi.Pasos, null);
        Assert.True(CalibracionUi.AplicarZona(c, "mesa", 100, 200, 300, 400));
        Assert.Equal((100, 200, 300, 400), (c.Mangas!.Mesa!.X, c.Mangas.Mesa.Y, c.Mangas.Mesa.Ancho, c.Mangas.Mesa.Alto));
        Assert.True(CalibracionUi.AplicarZona(c, "rodillo", -5, 10, 50, 60));
        Assert.Equal(0, c.Mangas.Rodillo!.X);   // nunca fuera de la imagen
        Assert.False(CalibracionUi.AplicarZona(c, "carril:1", 0, 0, 10, 10));   // no hay carriles en una de pasos
        Assert.False(CalibracionUi.AplicarZona(c, "otra", 0, 0, 10, 10));
        Assert.False(CalibracionUi.AplicarZona(null, "mesa", 0, 0, 10, 10));
    }

    [Fact]
    public void AplicarZona_Carril_GuardaCentroYLado()
    {
        var c = CalibracionUi.Inicial(CalibracionUi.Carriles, 2);
        Assert.True(CalibracionUi.AplicarZona(c, "carril:2", 100, 200, 40, 40));
        var k = c.Zonas!.Carriles!.Single(x => x.Carril == 2);
        Assert.Equal((120, 220, 40), (k.X, k.Y, k.Lado));
        Assert.False(CalibracionUi.AplicarZona(c, "carril:9", 0, 0, 10, 10));
        Assert.False(CalibracionUi.AplicarZona(c, "carril:x", 0, 0, 10, 10));
    }

    [Fact]
    public void RutaYConexion()
    {
        var c = new CamaraDto { NumeroCanalGrabador = 8 };
        Assert.Equal("/Streaming/Channels/801", CalibracionUi.RutaEfectiva(c));
        Assert.Equal("grabador del servicio · canal 08", CalibracionUi.TextoConexion(c));

        c.GrabadorNombre = "Grabador de planta";
        c.StreamGrabador = "SECUNDARIO";
        Assert.Equal("/Streaming/Channels/802", CalibracionUi.RutaEfectiva(c));
        Assert.Equal("Grabador de planta · canal 08 (secundario)", CalibracionUi.TextoConexion(c));

        c.RutaRtsp = " /propia/1 ";
        Assert.Equal("/propia/1", CalibracionUi.RutaEfectiva(c));
    }
}
