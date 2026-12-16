using Bunit;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · N3 (bUnit): dentro del cuadrante DETENCIONES, INDISPONIBILIDAD y MICROCORTES como dos tarjetas iguales con
/// minutos y % grandes; la indisponibilidad con su semáforo, los microcortes sin semáforo; los % vienen de la API.
/// </summary>
public class IndisponibilidadMicrocortesTests : TableroBunit
{
    private static IndicadoresTurnoDto Ind(decimal? indisp, int minutos = 48) => new()
    {
        MinutosProgramados = 480, MinutosParadaQueCuentan = minutos, Indisponibilidad = indisp
    };

    private static CifrasDetencionesTableroDto Cifras(int minutosMicro, decimal? porcentaje) => new()
    {
        Microcortes = new CifraDetencionesDto { Cantidad = 7, Minutos = minutosMicro }, PorcentajeMicrocortes = porcentaje
    };

    [Fact]
    public void DosTarjetasIguales_ConMinutosYPorcentajeGrandes()
    {
        var cut = RenderComponent<IndisponibilidadMicrocortes>(p => p.Add(x => x.Indicadores, Ind(10.0m)).Add(x => x.Cifras, Cifras(12, 2.5m)));

        var indisp = cut.Find("[data-testid=tarjeta-indisponibilidad]");
        var micro = cut.Find("[data-testid=tarjeta-microcortes]");
        Assert.Contains(TableroUi.TextoPorcentaje(10.0m), cut.Find("[data-testid=indisp-porcentaje]").TextContent);
        Assert.Equal("48 min", cut.Find("[data-testid=indisp-minutos]").TextContent.Trim());
        Assert.Contains(TableroUi.TextoPorcentaje(2.5m), cut.Find("[data-testid=micro-porcentaje]").TextContent);
        Assert.Equal("12 min", cut.Find("[data-testid=micro-minutos]").TextContent.Trim());
        // Mismo tamaño: las dos con la misma clase de número grande y la misma estructura.
        Assert.Contains("cifra-grande", cut.Find("[data-testid=indisp-porcentaje]").ClassName);
        Assert.Contains("cifra-grande", cut.Find("[data-testid=micro-porcentaje]").ClassName);
        Assert.Equal(indisp.Children.Length, micro.Children.Length);
        // Semáforo: indisponibilidad 10 % = amarillo; microcortes neutro (sin colores de estado).
        Assert.Contains("border-warning", indisp.ClassName);
        Assert.Contains("text-warning-emphasis", cut.Find("[data-testid=indisp-porcentaje]").ClassName);
        Assert.DoesNotContain("border-success", micro.ClassName);
        Assert.DoesNotContain("border-warning", micro.ClassName);
        Assert.DoesNotContain("border-danger", micro.ClassName);
        Assert.DoesNotContain("emphasis", cut.Find("[data-testid=micro-porcentaje]").ClassName);
    }

    [Theory]
    [InlineData(3.0, "border-success")]
    [InlineData(20.0, "border-danger")]
    public void Indisponibilidad_ConservaSuSemaforo(double porcentaje, string clase)
    {
        var cut = RenderComponent<IndisponibilidadMicrocortes>(p => p.Add(x => x.Indicadores, Ind((decimal)porcentaje)).Add(x => x.Cifras, Cifras(30, 50m)));
        Assert.Contains(clase, cut.Find("[data-testid=tarjeta-indisponibilidad]").ClassName);
        Assert.Contains("btn-outline-secondary", cut.Find("[data-testid=tarjeta-microcortes]").ClassName);   // 50 % de microcortes: igual sin semáforo
    }

    [Fact]
    public void SinCamara_MicrocortesSinDatos_NuncaCero()
    {
        var cut = RenderComponent<IndisponibilidadMicrocortes>(p => p.Add(x => x.Indicadores, Ind(null, 0)).Add(x => x.Cifras, Cifras(0, null)));
        Assert.Equal("Sin datos", cut.Find("[data-testid=micro-porcentaje]").TextContent.Trim());
        Assert.Equal("Sin datos", cut.Find("[data-testid=indisp-porcentaje]").TextContent.Trim());
    }

    [Fact]
    public void EnElTablero_VaDentroDeDetenciones_YAbreSusDetalles()
    {
        var t = ConPendiente(soloLectura: true, puedeDeclarar: false);
        t.Indicadores = Ind(10m);
        t.CifrasDetenciones.Microcortes = new CifraDetencionesDto { Cantidad = 7, Minutos = 12 };
        t.CifrasDetenciones.PorcentajeMicrocortes = 2.5m;
        var cut = Gerencial(t);

        var bloque = cut.Find("[data-testid=ind-detenciones]");
        Assert.NotNull(bloque.QuerySelector("[data-testid=indisp-microcortes]"));
        Assert.NotNull(bloque.QuerySelector("[data-testid=cifras-detenciones]"));
        Assert.Empty(cut.FindAll("[data-testid=mas-datos]"));
        Assert.Empty(cut.FindAll("[data-testid=kpi-indisponibilidad]"));

        cut.Find("[data-testid=tarjeta-microcortes]").Click();
        Assert.Contains("Microcortes", cut.Find("[data-testid=modal-detalle] .modal-title").TextContent);
        cut.Find("[data-testid=modal-detalle] .btn-close").Click();
        cut.Find("[data-testid=tarjeta-indisponibilidad]").Click();
        Assert.Contains("Detenciones totales", cut.Find("[data-testid=modal-detalle] .modal-title").TextContent);
    }
}
