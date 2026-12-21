using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1143 (punto 3): combinaciones de método y magnitud validadas. Por defecto sólo las validadas con video (mangas por
/// pasos, rollos por carriles); la configuración agrega otras (ej. PASOS:BOLSONES) y no puede sacar las de video.
/// </summary>
public class DeteccionMagnitudReglasTests
{
    private static IReadOnlySet<string> PorDefecto => DeteccionMagnitudReglas.Combinaciones(null).Validadas;

    [Fact]
    public void PorDefecto_SoloMangasPorPasosYRollosPorCarriles()
    {
        Assert.Equal(["CARRILES:ROLLOS", "PASOS:MANGAS"], PorDefecto.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("PASOS", "MANGAS", true)]
    [InlineData("CARRILES", "ROLLOS", true)]
    [InlineData("PASOS", "BOLSONES", false)]
    [InlineData("PASOS", "PAQUETES", false)]
    [InlineData("PASOS", "PALLETS", false)]
    [InlineData("PASOS", "ROLLOS", false)]
    [InlineData("CARRILES", "MANGAS", false)]
    [InlineData("CARRILES", "PALLETS", false)]
    public void EsValidada_PorDefecto(string metodo, string magnitud, bool esperado) =>
        Assert.Equal(esperado, DeteccionMagnitudReglas.EsValidada(metodo, magnitud, PorDefecto));

    [Fact]
    public void SinMetodoOSinMagnitud_NoHayNadaQueValidar()
    {
        Assert.True(DeteccionMagnitudReglas.EsValidada(null, MagnitudProduccion.Pallets, PorDefecto));
        Assert.True(DeteccionMagnitudReglas.EsValidada(MetodoDeteccionCamara.Pasos, null, PorDefecto));
        Assert.Null(DeteccionMagnitudReglas.MotivoNoOficial(MetodoDeteccionCamara.Pasos, null, PorDefecto));
    }

    [Fact]
    public void LaConfiguracionAgrega_SinDistinguirMayusculasNiEspacios_YNoSacaLasDeVideo()
    {
        var (validadas, invalidas) = DeteccionMagnitudReglas.Combinaciones([" pasos : bolsones ", "", null]);
        Assert.Empty(invalidas);
        Assert.Equal(["CARRILES:ROLLOS", "PASOS:BOLSONES", "PASOS:MANGAS"], validadas.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("PASOS-BOLSONES")]
    [InlineData("PASOS:CAJAS")]
    [InlineData("ZONA:BOLSONES")]
    [InlineData("PASOS:BOLSONES:X")]
    public void ValoresQueNoSonMetodoYMagnitud_SeIgnoranYSeInforman(string valor)
    {
        var (validadas, invalidas) = DeteccionMagnitudReglas.Combinaciones([valor]);
        Assert.Equal([valor], invalidas);
        Assert.Equal(PorDefecto.Order(StringComparer.Ordinal), validadas.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Aviso_DiceQueAlgoritmoUsaYQueNoEstaValidado()
    {
        var aviso = DeteccionMagnitudReglas.Aviso(MetodoDeteccionCamara.Pasos, MagnitudProduccion.Pallets, PorDefecto);
        Assert.Equal("Con este método, pallets se cuenta con el algoritmo de mangas (pulsos en una zona). No está validado: " +
                     "probalo contra un conteo manual antes de usarla como producción oficial.", aviso);
        Assert.Contains("algoritmo de carriles", DeteccionMagnitudReglas.Aviso(MetodoDeteccionCamara.Carriles, MagnitudProduccion.Mangas, PorDefecto));
        Assert.Null(DeteccionMagnitudReglas.Aviso(MetodoDeteccionCamara.Pasos, MagnitudProduccion.Mangas, PorDefecto));
    }

    [Fact]
    public void MotivoNoOficial_ComoLoPidioEmiliano_YComoHabilitarla()
    {
        var motivo = DeteccionMagnitudReglas.MotivoNoOficial(MetodoDeteccionCamara.Pasos, MagnitudProduccion.Pallets, PorDefecto);
        Assert.StartsWith("La cámara cuenta PALLETS con el método de mangas (PASOS): esa combinación no está validada; no se puede " +
                          "marcar como producción oficial hasta validarla contra un conteo manual", motivo);
        Assert.Contains("PASOS:PALLETS en Camaras:CombinacionesValidadas", motivo);
        Assert.Null(DeteccionMagnitudReglas.MotivoNoOficial(MetodoDeteccionCamara.Carriles, MagnitudProduccion.Rollos, PorDefecto));
    }

    [Fact]
    public void PuedeSerOficial_ValidadaOLaQueYaEraOficialConLaMismaCombinacion()
    {
        const string pasos = MetodoDeteccionCamara.Pasos;
        const string bolsones = MagnitudProduccion.Bolsones;
        Assert.True(DeteccionMagnitudReglas.PuedeSerOficial(pasos, MagnitudProduccion.Mangas, PorDefecto, false, null, null));
        Assert.False(DeteccionMagnitudReglas.PuedeSerOficial(pasos, bolsones, PorDefecto, false, null, null));
        // Dato existente: ya era oficial con PASOS + BOLSONES → se puede seguir guardando.
        Assert.True(DeteccionMagnitudReglas.PuedeSerOficial(pasos, bolsones, PorDefecto, true, pasos, bolsones));
        // Pero no si cambia la magnitud o el método, ni si no era oficial.
        Assert.False(DeteccionMagnitudReglas.PuedeSerOficial(pasos, MagnitudProduccion.Pallets, PorDefecto, true, pasos, bolsones));
        Assert.False(DeteccionMagnitudReglas.PuedeSerOficial(pasos, bolsones, PorDefecto, false, pasos, bolsones));
        // Con BOLSONES en la configuración, sí.
        var conBolsones = DeteccionMagnitudReglas.Combinaciones(["PASOS:BOLSONES"]).Validadas;
        Assert.True(DeteccionMagnitudReglas.PuedeSerOficial(pasos, bolsones, conBolsones, false, null, null));
    }
}
