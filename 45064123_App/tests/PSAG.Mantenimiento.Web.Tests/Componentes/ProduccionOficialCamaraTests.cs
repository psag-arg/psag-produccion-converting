using Bunit;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 (punto 3, bUnit): en Maestros → Cámaras, con una combinación de método y magnitud no validada (según la API)
/// se avisa bajo el selector y el tilde "Cuenta la producción oficial" queda deshabilitado con el motivo. Una cámara que
/// ya era oficial con esa combinación lo conserva (avisa, no se rompe).
/// </summary>
public class ProduccionOficialCamaraTests : TestContext
{
    /// <summary>Lo que devuelve GET api/camaras/combinaciones con la lista por defecto (textos de ejemplo).</summary>
    private static readonly List<CombinacionMagnitudDto> Combinaciones =
    [
        new() { MetodoDeteccion = "PASOS", Magnitud = "MANGAS", Algoritmo = "mangas", Validada = true },
        new() { MetodoDeteccion = "CARRILES", Magnitud = "ROLLOS", Algoritmo = "carriles", Validada = true },
        new()
        {
            MetodoDeteccion = "PASOS", Magnitud = "PALLETS", Algoritmo = "mangas", Validada = false,
            Aviso = "Con este método, pallets se cuenta con el algoritmo de mangas (pulsos en una zona). No está validado.",
            MotivoNoOficial = "La cámara cuenta PALLETS con el método de mangas (PASOS): esa combinación no está validada.",
            AvisoOficialExistente = "Esta cámara ya era la producción oficial contando PALLETS."
        },
        new()
        {
            MetodoDeteccion = "PASOS", Magnitud = "BOLSONES", Algoritmo = "mangas", Validada = false,
            Aviso = "Con este método, bolsones se cuenta con el algoritmo de mangas (pulsos en una zona). No está validado.",
            MotivoNoOficial = "La cámara cuenta BOLSONES con el método de mangas (PASOS): esa combinación no está validada.",
            AvisoOficialExistente = "Esta cámara ya era la producción oficial contando BOLSONES."
        }
    ];

    private static CamaraDto Camara(string magnitud, bool oficial = false) =>
        new() { Cuenta = true, Magnitud = magnitud, MetodoDeteccion = "PASOS", CuentaProduccionOficial = oficial };

    private IRenderedComponent<ProduccionOficialCamara> Render(CamaraDto camara, CamaraDto? original = null) =>
        RenderComponent<ProduccionOficialCamara>(p => p
            .Add(x => x.Camara, camara)
            .Add(x => x.Original, original)
            .Add(x => x.Combinaciones, Combinaciones));

    [Fact]
    public void Validada_SinAviso_YElTildeHabilitado()
    {
        var camara = Camara("MANGAS");
        var cut = Render(camara);

        Assert.Empty(cut.FindAll("[data-testid=aviso-magnitud]"));
        Assert.Empty(cut.FindAll("[data-testid=motivo-no-oficial]"));
        var tilde = cut.Find("#camOficial");
        Assert.False(tilde.HasAttribute("disabled"));
        tilde.Change(true);
        Assert.True(camara.CuentaProduccionOficial);
    }

    [Fact]
    public void NoValidada_AvisaYDeshabilitaElTildeConElMotivo()
    {
        var cut = Render(Camara("PALLETS"));

        Assert.Contains("pallets se cuenta con el algoritmo de mangas", cut.Find("[data-testid=aviso-magnitud]").TextContent);
        Assert.True(cut.Find("#camOficial").HasAttribute("disabled"));
        Assert.Contains("no está validada", cut.Find("[data-testid=motivo-no-oficial]").TextContent);
    }

    [Fact]
    public void AlCambiarAUnaNoValidada_ElTildeSeSaca()
    {
        var camara = Camara("MANGAS", oficial: true);
        var cut = Render(camara);
        Assert.True(camara.CuentaProduccionOficial);

        camara.Magnitud = "BOLSONES";
        cut.SetParametersAndRender(p => p.Add(x => x.Camara, camara));

        Assert.False(camara.CuentaProduccionOficial);
        Assert.True(cut.Find("#camOficial").HasAttribute("disabled"));
        Assert.False(cut.Find("#camOficial").HasAttribute("checked"));
    }

    [Fact]
    public void YaEraOficialConEsaCombinacion_LaConserva_YAvisa()
    {
        var guardada = Camara("BOLSONES", oficial: true);
        var camara = Camara("BOLSONES", oficial: true);
        var cut = Render(camara, guardada);

        Assert.True(camara.CuentaProduccionOficial);
        Assert.False(cut.Find("#camOficial").HasAttribute("disabled"));
        Assert.Contains("ya era la producción oficial", cut.Find("[data-testid=aviso-magnitud]").TextContent);
        Assert.Empty(cut.FindAll("[data-testid=motivo-no-oficial]"));
    }

    [Fact]
    public void SinLasCombinacionesDeLaApi_NoAvisaNiDeshabilita()
    {
        var cut = RenderComponent<ProduccionOficialCamara>(p => p.Add(x => x.Camara, Camara("PALLETS")));

        Assert.Empty(cut.FindAll("[data-testid=aviso-magnitud]"));
        Assert.False(cut.Find("#camOficial").HasAttribute("disabled"));
    }
}
