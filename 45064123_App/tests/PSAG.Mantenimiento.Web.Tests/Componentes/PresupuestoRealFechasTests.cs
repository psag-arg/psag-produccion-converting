using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages.Produccion;
using PSAG.Mantenimiento.Web.Services;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · N6a (bUnit): /dashboard/produccion arranca con Desde = Hasta = AYER de la planta, que decide la API (la
/// primera consulta va sin fechas y los filtros toman lo que usó la API), y las fechas siguen siendo editables.
/// </summary>
public class PresupuestoRealFechasTests : TestContext
{
    private readonly Falso<IIndicadoresService> _indicadores;
    private static readonly DateOnly AyerPlanta = new(2026, 12, 15);

    public PresupuestoRealFechasTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        IIndicadoresService servicio;
        (servicio, _indicadores) = Falso<IIndicadoresService>.Crear();
        Services.AddSingleton(servicio);
        Services.AddSingleton(Falso<ICatalogosService>.Crear().Servicio);
        Services.AddSingleton(Falso<IConteoCamaraService>.Crear().Servicio);
        var (permisos, control) = Falso<IPermisosService>.Crear();
        control.Responder(nameof(IPermisosService.ObtenerAsync), _ => PermisosUsuario.Ninguno);
        Services.AddSingleton(permisos);
        _indicadores.Responder(nameof(IIndicadoresService.GetProduccionAsync), a => new PresupuestoRealDto
        {
            // La API devuelve el período que usó: sin fechas, ayer de la planta.
            Desde = (DateOnly?)a![0] ?? AyerPlanta, Hasta = (DateOnly?)a[1] ?? AyerPlanta
        });
    }

    [Fact]
    public void Arranca_SinFechas_YMuestraAyerDeLaPlanta_DespuesEditable()
    {
        var cut = RenderComponent<PresupuestoReal>();

        var primera = Assert.Single(_indicadores.Llamadas);
        Assert.Null(primera.Argumentos![0]);
        Assert.Null(primera.Argumentos[1]);
        Assert.Equal("2026-12-15", cut.Find("#pr-desde").GetAttribute("value"));
        Assert.Equal("2026-12-15", cut.Find("#pr-hasta").GetAttribute("value"));

        cut.Find("#pr-desde").Change("2026-12-10");
        cut.Find("#pr-ver").Click();
        var segunda = _indicadores.Llamadas[1];
        Assert.Equal(new DateOnly(2026, 12, 10), segunda.Argumentos![0]);
        Assert.Equal(AyerPlanta, segunda.Argumentos[1]);
    }
}
