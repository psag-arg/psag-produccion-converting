using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages.Produccion;
using PSAG.Mantenimiento.Web.Services;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · N6d (bUnit): "Imprimir PDF" usa la impresión del navegador. Una hoja (tabla) por turno con el encabezado
/// línea · fecha · turno en el thead (se repite si el turno no entra en una hoja), el contenido del DETALLE (indicadores,
/// producción por magnitud, detenciones) y el aviso del tope. CSS de impresión: oculta menú y barras, no parte filas.
/// </summary>
public class PresupuestoRealImprimirTests : TestContext
{
    private readonly Falso<IIndicadoresService> _indicadores;

    public PresupuestoRealImprimirTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        IIndicadoresService servicio;
        (servicio, _indicadores) = Falso<IIndicadoresService>.Crear();
        Services.AddSingleton(servicio);
        var (camaras, controlCamaras) = Falso<IConteoCamaraService>.Crear();
        controlCamaras.Responder(nameof(IConteoCamaraService.GetParadasAsync), _ => new ParadasCamaraResultado());
        Services.AddSingleton(camaras);
        Services.AddSingleton<IDetencionesService>(new DetencionesServiceFalso());
        _indicadores.Responder(nameof(IIndicadoresService.GetTurnosAsync), _ => new TurnosIndicadoresDto
        {
            Desde = new DateOnly(2026, 12, 15), Hasta = new DateOnly(2026, 12, 15), TotalTurnos = 50, Maximo = 42,
            Turnos = [Turno(1, "TANGO 2", "Turno 1"), Turno(2, "FUTURA 2", "Turno 2")]
        });
    }

    private static IndicadoresTurnoDto Turno(long id, string linea, string turno) => new()
    {
        TurnoProduccionId = id, LineaNombre = linea, TurnoNombre = turno, FechaProduccion = new DateOnly(2026, 12, 15),
        Produccion = [new() { Magnitud = "MANGAS", Real = 1200, Objetivo = 1400, Porcentaje = 85.7m, Estado = "OK" },
                      new() { Magnitud = "PALLETS", Real = 30, Estado = "SIN_OBJETIVO" }],
        Eficiencia = new() { Magnitud = "MANGAS", Real = 1200, Objetivo = 1400, Porcentaje = 85.7m, Estado = "OK" },
        Detenciones =
        [
            new() { Codigo = $"DET-{id}-1", MinutosEfectivos = 12, Cuenta = true, TipoFallaNombre = "FALLA PROCESO", Descripcion = "Cuchilla" },
            new() { Codigo = $"DET-{id}-2", PendienteDeclaracion = true, SegundosDetectados = 360, Cuenta = true }
        ]
    };

    private IRenderedComponent<PresupuestoRealImprimir> Abrir(string query)
    {
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo("dashboard/produccion/imprimir" + query);
        return RenderComponent<PresupuestoRealImprimir>();
    }

    [Fact]
    public void UnaHojaPorTurno_ConEncabezadoEnElThead_ContenidoDelDetalle_YAvisoDelTope()
    {
        var cut = Abrir("?desde=2026-12-15&hasta=2026-12-15&lineaId=3");

        var pedido = Assert.Single(_indicadores.Llamadas, l => l.Metodo == nameof(IIndicadoresService.GetTurnosAsync));
        Assert.Equal(new DateOnly(2026, 12, 15), pedido.Argumentos![0]);
        Assert.Equal(new DateOnly(2026, 12, 15), pedido.Argumentos[1]);
        Assert.Equal(3, pedido.Argumentos[2]);

        var hojas = cut.FindAll("table[data-testid=hoja-turno]");
        Assert.Equal(2, hojas.Count);
        Assert.Contains("primera", hojas[0].ClassName);
        Assert.DoesNotContain("primera", hojas[1].ClassName);
        // El encabezado va en el thead de la hoja: el navegador lo repite en cada página si el turno sigue.
        Assert.Equal("TANGO 2 · 15/12/2026 · Turno 1", hojas[0].QuerySelector("thead [data-testid=encabezado-turno]")!.TextContent.Trim());
        Assert.Equal("FUTURA 2 · 15/12/2026 · Turno 2", hojas[1].QuerySelector("thead [data-testid=encabezado-turno]")!.TextContent.Trim());
        // Contenido del detalle: producción por magnitud (punto 4), tabla por producto y detenciones marcadas.
        Assert.Contains("Sin objetivo", hojas[0].QuerySelector("[data-testid=imp-PALLETS]")!.TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, hojas[0].QuerySelectorAll("[data-testid=imp-detencion]").Length);
        Assert.Contains("Pendiente de declarar", hojas[0].QuerySelector("[data-testid=imp-detenciones]")!.TextContent);
        Assert.Contains("6 min (a declarar)", hojas[0].QuerySelector("[data-testid=imp-detenciones]")!.TextContent);
        // Tope: 50 turnos en el filtro, se imprimen 2 (los que mandó la API) y avisa.
        var aviso = cut.Find("[data-testid=aviso-tope]");
        Assert.Contains("50 turnos", aviso.TextContent);
        Assert.Contains("máximo por impresión es 42", aviso.TextContent);
        Assert.Contains("d-print-none", aviso.ClassName);
    }

    [Fact]
    public void CssDeImpresion_OcultaMenuYBarras_NoParteFilas_YRepiteEncabezados()
    {
        var cut = Abrir("?desde=2026-12-15&hasta=2026-12-15");
        var css = cut.Find("style").TextContent;
        Assert.Contains("@media print", css);
        Assert.Contains(".sidebar, .top-row, .barra-turno", css);
        Assert.Contains("break-before: page", css);
        Assert.Contains("break-inside: avoid", css);
        Assert.Contains("display: table-header-group", css);
        Assert.Null(_indicadores.Llamadas.Single(l => l.Metodo == nameof(IIndicadoresService.GetTurnosAsync)).Argumentos![2]);
    }

    [Fact]
    public void ConAuto_AbreElDialogoDeImpresion_UnaSolaVez()
    {
        JSInterop.SetupVoid("print").SetVoidResult();
        var cut = Abrir("?desde=2026-12-15&hasta=2026-12-15&auto=1");
        cut.Render();
        Assert.Single(JSInterop.Invocations, i => i.Identifier == "print");
    }

    [Fact]
    public void BotonDePresupuestoReal_LlevaALaImpresionConElFiltroALaVista()
    {
        Assert.Equal("dashboard/produccion/imprimir?desde=2026-12-10&hasta=2026-12-15&lineaId=4&auto=1",
            PresupuestoReal.UrlImpresion(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 15), 4));
        Assert.Equal("dashboard/produccion/imprimir?desde=2026-12-15&hasta=2026-12-15&auto=1",
            PresupuestoReal.UrlImpresion(new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 15), null));
    }
}
