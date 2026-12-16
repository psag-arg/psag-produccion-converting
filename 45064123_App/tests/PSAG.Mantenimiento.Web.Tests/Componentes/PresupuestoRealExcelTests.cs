using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages.Produccion;
using PSAG.Mantenimiento.Web.Services;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · N6c (bUnit): "Descargar Excel" en /dashboard/produccion pide el libro del filtro que está a la vista (el que
/// usó la última consulta: desde, hasta y línea) y lo baja con js/descargas.js (sin CDN).
/// </summary>
public class PresupuestoRealExcelTests : TestContext
{
    private readonly Falso<IIndicadoresService> _indicadores;
    private static readonly DateOnly Ayer = new(2026, 12, 15);

    public PresupuestoRealExcelTests()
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
            Desde = (DateOnly?)a![0] ?? Ayer, Hasta = (DateOnly?)a[1] ?? Ayer, LineaId = (int?)a[2]
        });
        _indicadores.Responder(nameof(IIndicadoresService.DescargarProduccionXlsxAsync), _ => new byte[] { 1, 2, 3 });
    }

    [Fact]
    public void Descargar_PideElFiltroAplicado_YBajaElArchivo()
    {
        var modulo = JSInterop.SetupModule("./js/descargas.js");
        modulo.SetupVoid("descargarArchivo", _ => true).SetVoidResult();
        var cut = RenderComponent<PresupuestoReal>();

        var boton = cut.Find("#pr-excel");
        Assert.Contains("Descargar Excel", boton.TextContent);
        boton.Click();

        var llamada = Assert.Single(_indicadores.Llamadas, l => l.Metodo == nameof(IIndicadoresService.DescargarProduccionXlsxAsync));
        Assert.Equal(Ayer, llamada.Argumentos![0]);
        Assert.Equal(Ayer, llamada.Argumentos[1]);
        Assert.Null(llamada.Argumentos[2]);
        var descarga = Assert.Single(modulo.Invocations, i => i.Identifier == "descargarArchivo");
        Assert.Equal("presupuesto_vs_real_20261215_20261215.xlsx", descarga.Arguments[0]);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", descarga.Arguments[1]);
        Assert.Equal(Convert.ToBase64String([1, 2, 3]), descarga.Arguments[2]);
        Assert.Empty(cut.FindAll("[data-testid=error-excel]"));
    }

    [Fact]
    public void Descargar_SiLaApiFalla_AvisaSinRomperLaPagina()
    {
        _indicadores.Responder(nameof(IIndicadoresService.DescargarProduccionXlsxAsync), _ => throw new HttpRequestException("Sin permiso para Presupuesto vs. real."));
        var cut = RenderComponent<PresupuestoReal>();

        cut.Find("#pr-excel").Click();

        Assert.Contains("Sin permiso", cut.Find("[data-testid=error-excel]").TextContent);
        Assert.False(cut.Find("#pr-excel").HasAttribute("disabled"));
    }
}
