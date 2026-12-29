using Bunit;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1251 ajuste · Gráfico de velocidad: el minuto parcial (09:29, 12 s, 6,8 mangas) no se dibuja pero no corta la línea y queda
/// un punto gris con "minuto parcial"; el eje no pasa del tope de la API (700 → 800) aunque la serie traiga más.
/// </summary>
public class VelocidadTopeWebTests : TestContext
{
    public VelocidadTopeWebTests() => System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("es-AR");

    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 9, 27, 0, TimeSpan.FromHours(-3));

    private static VelocidadTableroDto Velocidad(decimal? tope = 800m) => new()
    {
        Desde = T0, EjeDesde = T0, EjeHasta = T0.AddMinutes(10), MetrosPorMinuto = [696.9m, 696.9m, 700m, 0m, 0m],
        Actual = 0m, Promedio = 700m, VelocidadMaxima = tope == null ? null : 700m, TopeEscala = tope, SegundosMinimosMinuto = 30,
        Rangos =
        [
            new() { Desde = T0, Minutos = 1, MetrosPorMinuto = 696.9m, Mangas = 22.7m, MinutosCorrida = 1, SegundosMarcha = 60 },
            new() { Desde = T0.AddMinutes(1), Minutos = 1, MetrosPorMinuto = 696.9m, Mangas = 22.7m, MinutosCorrida = 1, SegundosMarcha = 60 },
            new() { Desde = T0.AddMinutes(2), Minutos = 1, MetrosPorMinuto = 700m, Mangas = 6.8m, MinutosCorrida = 0.2m, SegundosMarcha = 12, Parcial = true, Topeada = true },
            new() { Desde = T0.AddMinutes(3), Minutos = 2, Parada = true }
        ]
    };

    [Fact]
    public void MinutoParcial_NoSeDibuja_NoCortaLaLinea()
    {
        var v = Velocidad();
        var tramos = GraficosUi.PolilineasRangos(v.Rangos, v.EjeDesde, 10, 800m, 0, 100, 0, 100);
        var tramo = Assert.Single(tramos);                                   // no se corta
        Assert.Equal(4, tramo.Split(' ').Length);                            // 2 minutos + la parada (2 puntos); el parcial no
        var parcial = Assert.Single(GraficosUi.MinutosParciales(v));
        Assert.Contains("minuto parcial: 12 s de marcha", parcial.Tooltip);
    }

    [Fact]
    public void Escala_NoPasaElTope_AunqueLaSerieTraigaMas()
    {
        Assert.Equal(2000m, GraficosUi.EscalaVelocidad([1043.8m], 700m));          // antes: se estiraba
        Assert.Equal(800m, GraficosUi.EscalaVelocidad([1043.8m], 700m, 800m));     // ahora: máximo + margen chico
        Assert.Equal(800m, GraficosUi.EscalaVelocidad([696.9m], 700m, 800m));
        Assert.Equal(500m, GraficosUi.EscalaVelocidad([300m], 400m, 800m));        // si todo es bajo, la escala sigue siendo la de antes
        Assert.Equal(850m, GraficosUi.EscalaVelocidad([700m], 800m, 800m));        // la raya de referencia sigue viéndose
    }

    [Fact]
    public void Grafico_PuntoGrisDelMinutoParcial_YEjeHasta800()
    {
        var cut = RenderComponent<LineaVelocidad>(p => p.Add(x => x.Velocidad, Velocidad()));
        var punto = Assert.Single(cut.FindAll("[data-testid=velocidad-minuto-parcial]"));
        Assert.Equal("09:29", punto.GetAttribute("data-desde"));
        Assert.Contains("6,8 mangas", punto.QuerySelector("title")!.TextContent);
        Assert.Contains(cut.FindAll("text"), t => t.TextContent.Trim() == "800");
        Assert.DoesNotContain(cut.FindAll("text"), t => t.TextContent.Trim() is "1.000" or "2.000");
    }
}
