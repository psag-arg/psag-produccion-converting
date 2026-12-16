using System.Globalization;
using System.Text.RegularExpressions;
using Bunit;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · N4 (bUnit): el % del medidor de Eficiencia lleva la clase grande de su propio CSS aislado
/// (MedidorEficiencia.razor.css), y ese tamaño es mayor que el % de Indisponibilidad del cuadrante Detenciones.
/// </summary>
public class MedidorEficienciaTamanoTests : TestContext
{
    private static string Css(string archivo)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var ruta = Path.Combine(dir.FullName, "src", "PSAG.Mantenimiento.Web", "Shared", archivo);
            if (File.Exists(ruta))
                return File.ReadAllText(ruta);
            dir = dir.Parent;
        }
        throw new FileNotFoundException(archivo);
    }

    /// <summary>Los tres valores de clamp(min, vw, max) de la regla del selector, en rem/vw.</summary>
    private static (decimal Min, decimal Vw, decimal Max) Clamp(string css, string selector)
    {
        var m = Regex.Match(css, Regex.Escape(selector) + @"\s*\{[^}]*font-size:\s*clamp\(([\d.]+)rem,\s*([\d.]+)vw,\s*([\d.]+)rem\)");
        Assert.True(m.Success, $"{selector} sin font-size clamp(...)");
        decimal D(int i) => decimal.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
        return (D(1), D(2), D(3));
    }

    [Fact]
    public void ElPorcentajeLlevaLaClaseGrande()
    {
        var cut = RenderComponent<MedidorEficiencia>(p => p.Add(x => x.Eficiencia,
            new EficienciaTableroDto { Porcentaje = 87.5m, Estado = "OK", Nivel = "VERDE", Real = 100, ObjetivoALaHora = 114 }));
        var valor = cut.Find("[data-testid=eficiencia-valor]");
        Assert.Contains("eficiencia-numero", valor.ClassName);
        Assert.Contains("text-success-emphasis", valor.ClassName);   // el color sigue saliendo del tema (semáforo)
        // CSS aislado: el atributo de alcance del componente está en el elemento (así le llega su propia regla).
        Assert.Contains(valor.Attributes, a => a.Name.StartsWith("b-", StringComparison.Ordinal));
    }

    [Fact]
    public void MasGrandeQueIndisponibilidad_YQueElKpiViejo()
    {
        var medidor = Clamp(Css("MedidorEficiencia.razor.css"), ".eficiencia-numero");
        var indisp = Clamp(Css("IndisponibilidadMicrocortes.razor.css"), ".cifra-grande");
        var kpi = Clamp(Css("TarjetaKpi.razor.css"), ".kpi-numero");
        Assert.True(medidor.Min > indisp.Min && medidor.Vw > indisp.Vw && medidor.Max > indisp.Max);
        Assert.True(medidor.Min > kpi.Min && medidor.Max > kpi.Max);
        Assert.DoesNotContain("#", Css("MedidorEficiencia.razor.css"));   // sin colores fijos: tokens/clases del tema
    }
}
