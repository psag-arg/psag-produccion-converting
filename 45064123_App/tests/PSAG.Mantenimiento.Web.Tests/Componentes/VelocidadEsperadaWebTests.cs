using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages.Maestros;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1216 (bUnit) · La raya de referencia del gráfico de velocidad es la velocidad ESPERADA del producto (mangas objetivo ×
/// metros por manga ÷ minutos del turno), en escalón por tramo; ya no 670 fijo. Sin objetivo o sin metros: sin raya y se
/// avisa. Maestros → Parámetros línea + producto: la velocidad esperada se ve (no editable) y se recalcula en vivo con la cuenta.
/// </summary>
public class VelocidadEsperadaWebTests : TestContext
{
    private static readonly DateTimeOffset Desde = new(2026, 12, 22, 5, 0, 0, TimeSpan.FromHours(-3));

    public VelocidadEsperadaWebTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static string Raya(IRenderedComponent<LineaVelocidad> cut, int i = 0) =>
        cut.FindAll("[data-testid=velocidad-raya-referencia]")[i].GetAttribute("y1")!;

    [Fact]
    public void Grafico_RayaEnLaVelocidadDelProducto_No670()
    {
        var cut = RenderComponent<LineaVelocidad>(p => p.Add(x => x.Velocidad, new VelocidadTableroDto
        {
            Desde = Desde, EjeDesde = Desde, EjeHasta = Desde.AddHours(8), MetrosPorMinuto = [690m, 700m, 710m], Actual = 700m,
            Referencia = 700m, ReferenciaCuenta = "11.200 mangas × 30 m ÷ 480 min = 700 m/min",
            Tramos = [new() { Desde = Desde, ProductoNombre = "SH 30", MetrosPorManga = 30, MangasObjetivoTurno = 11200, MinutosTurnoReferencia = 480, VelocidadEsperada = 700m }]
        }));

        Assert.Single(cut.FindAll("[data-testid=velocidad-raya-referencia]"));
        Assert.Contains("esperada 700 m/min", cut.Markup);
        Assert.DoesNotContain("670", cut.Markup);
        Assert.Contains("11.200 mangas × 30 m ÷ 480 min = 700 m/min", cut.Find("[data-testid=velocidad-referencia]").TextContent);
        Assert.Empty(cut.FindAll("[data-testid=velocidad-sin-referencia]"));
    }

    [Fact]
    public void Grafico_CambioDeProducto_EscalonPorTramo()
    {
        var cut = RenderComponent<LineaVelocidad>(p => p.Add(x => x.Velocidad, new VelocidadTableroDto
        {
            Desde = Desde, EjeDesde = Desde, EjeHasta = Desde.AddHours(8), MetrosPorMinuto = [650m], Referencia = 600m,
            Tramos =
            [
                new() { Desde = Desde, Hasta = Desde.AddHours(3), ProductoNombre = "SH 30", MetrosPorManga = 30, VelocidadEsperada = 700m },
                new() { Desde = Desde.AddHours(3), ProductoNombre = "SH 50", MetrosPorManga = 50, VelocidadEsperada = 600m }
            ]
        }));

        var rayas = cut.FindAll("[data-testid=velocidad-raya-referencia]");
        Assert.Equal(2, rayas.Count);
        Assert.NotEqual(rayas[0].GetAttribute("y1"), rayas[1].GetAttribute("y1"));                 // dos alturas
        Assert.Equal(rayas[0].GetAttribute("x2"), rayas[1].GetAttribute("x1"));                     // el escalón empieza donde termina el anterior
        Assert.Contains("esperada 700 m/min", cut.Markup);
        Assert.Contains("esperada 600 m/min", cut.Markup);
        Assert.Contains("600 m/min", cut.Find("[data-testid=velocidad-referencia]").TextContent);   // leyenda: la del tramo vigente
    }

    [Fact]
    public void Grafico_SinMetrosPorManga_SinRaya_YLoDice()
    {
        var cut = RenderComponent<LineaVelocidad>(p => p.Add(x => x.Velocidad, new VelocidadTableroDto
        {
            Desde = Desde, EjeDesde = Desde, EjeHasta = Desde.AddHours(8), MetrosPorMinuto = [null], Referencia = 0m,
            ReferenciaFalta = "metros por manga", FaltaMetraje = true,
            Tramos = [new() { Desde = Desde, ProductoNombre = "NUEVO", MangasObjetivoTurno = 11200, MinutosTurnoReferencia = 480, VelocidadEsperadaFalta = "metros por manga" }]
        }));

        Assert.Empty(cut.FindAll("[data-testid=velocidad-raya-referencia]"));
        Assert.Empty(cut.FindAll("[data-testid=velocidad-referencia]"));
        var aviso = cut.Find("[data-testid=velocidad-sin-referencia]").TextContent;
        Assert.Contains("sin referencia: falta objetivo o metros por manga", aviso);
        Assert.Contains("(falta metros por manga)", aviso);
        Assert.DoesNotContain("670", cut.Markup);
    }

    [Fact]
    public void Escalones_DelTramoVigenteHastaElFinDelEje_YSinValorNoHayEscalon()
    {
        var v = new VelocidadTableroDto
        {
            EjeDesde = Desde, EjeHasta = Desde.AddHours(8),
            Tramos =
            [
                new() { Desde = Desde, Hasta = Desde.AddHours(2), VelocidadEsperada = null },
                new() { Desde = Desde.AddHours(2), VelocidadEsperada = 700m }
            ]
        };
        var e = Assert.Single(GraficosUi.EscalonesReferencia(v));
        Assert.Equal((Desde.AddHours(2), Desde.AddHours(8), 700m, true), (e.Desde, e.Hasta, e.Valor, e.Vigente));
    }

    // ===================== Maestros → Parámetros línea + producto =====================

    private IRenderedComponent<ParametrosLineaProducto> Pantalla(params ParametroLineaProductoDto[] parametros) =>
        Pantalla(PermisosUsuario.Ninguno, parametros);

    private IRenderedComponent<ParametrosLineaProducto> Pantalla(PermisosUsuario usuario, params ParametroLineaProductoDto[] parametros)
    {
        var (maestros, control) = Falso<IMaestrosProduccionService>.Crear();
        control.Responder(nameof(IMaestrosProduccionService.GetProductosAsync), _ => new List<ProductoMaestroDto>
        {
            new() { ProductoMaestroId = 1, Nombre = "Higiénico 30 mts (SH 30)", MetrosPorManga = 30m },
            new() { ProductoMaestroId = 2, Nombre = "Sin metraje", MetrosPorManga = null }
        });
        control.Responder(nameof(IMaestrosProduccionService.GetParametrosAsync), _ => parametros.ToList());
        var (catalogos, cc) = Falso<ICatalogosService>.Crear();
        cc.Responder(nameof(ICatalogosService.GetLineasAsync), _ => new List<LineaDto> { new() { LineaId = 3, Nombre = "TANGO 2" } });
        var (permisos, cp) = Falso<IPermisosService>.Crear();
        cp.Responder(nameof(IPermisosService.ObtenerAsync), _ => usuario);
        Services.AddSingleton(maestros);
        Services.AddSingleton(catalogos);
        Services.AddSingleton(permisos);
        return RenderComponent<ParametrosLineaProducto>();
    }

    private static ParametroLineaProductoDto Tango2Sh30() => new()
    {
        ParametroLineaProductoId = 10, LineaId = 3, LineaNombre = "TANGO 2", ProductoMaestroId = 1, ProductoNombre = "Higiénico 30 mts (SH 30)",
        ProductoActivo = true, VigenteDesde = new DateOnly(2026, 12, 1), Habilitado = true, MangasObjetivoTurno = 11200, MinutosTurnoReferencia = 480,
        MetrosPorManga = 30m, VelocidadEsperada = 700m, VelocidadEsperadaCuenta = "11.200 mangas × 30 m ÷ 480 min = 700 m/min", EstadoVigencia = "VIGENTE"
    };

    [Fact]
    public void Listado_ColumnaVelocidadEsperada()
    {
        var sinMetros = Tango2Sh30();
        sinMetros.ParametroLineaProductoId = 11; sinMetros.ProductoMaestroId = 2; sinMetros.ProductoNombre = "Sin metraje";
        sinMetros.MetrosPorManga = null; sinMetros.VelocidadEsperada = null; sinMetros.VelocidadEsperadaCuenta = null;
        sinMetros.VelocidadEsperadaFalta = "metros por manga";
        var cut = Pantalla(Tango2Sh30(), sinMetros);

        var celdas = cut.FindAll("[data-testid=velocidad-esperada-fila]");
        Assert.Equal("700 m/min", celdas[0].TextContent.Trim());
        Assert.Equal("11.200 mangas × 30 m ÷ 480 min = 700 m/min", celdas[0].GetAttribute("title"));
        Assert.Contains("falta metros por manga", celdas[1].TextContent);
    }

    [Fact]
    public void Formulario_PreviewEnVivo_ConLaCuenta()
    {
        var cut = Pantalla(Tango2Sh30());
        cut.Find("button[title='Corregir esta fila']").Click();

        Assert.Equal("700 m/min", cut.Find("[data-testid=velocidad-esperada-valor]").TextContent);
        Assert.Equal("11.200 mangas × 30 m ÷ 480 min = 700 m/min", cut.Find("[data-testid=velocidad-esperada-cuenta]").TextContent);
        Assert.Empty(cut.Find("[data-testid=velocidad-esperada-preview]").QuerySelectorAll("input"));   // no editable

        cut.Find("[data-testid=input-minutos]").Input("500");                                          // en vivo (oninput)
        Assert.Equal("11.200 mangas × 30 m ÷ 500 min = 672 m/min", cut.Find("[data-testid=velocidad-esperada-cuenta]").TextContent);

        cut.Find("[data-testid=input-mangas]").Input("");
        Assert.Contains("objetivo de mangas", cut.Find("[data-testid=velocidad-esperada-falta]").TextContent);
    }

    [Fact]
    public void Formulario_Nuevo_SinProducto_LoDice_YAlElegirloCalcula()
    {
        var cut = Pantalla(new PermisosUsuario(new PermisosMiosDto
        {
            Opciones = [new OpcionPermitidaDto { Codigo = Opciones.MaestrosParametros, Ver = true, Alta = true }]
        }));
        cut.Find("button.btn-primary").Click();                                                        // Nuevo parámetro
        Assert.Contains("elegí el producto", cut.Find("[data-testid=velocidad-esperada-falta]").TextContent);

        cut.Find("[data-testid=select-producto]").Change("1");
        Assert.Contains("objetivo de mangas", cut.Find("[data-testid=velocidad-esperada-falta]").TextContent);   // 480 por defecto, sin mangas
        cut.Find("[data-testid=input-mangas]").Input("11200");
        Assert.Equal("700 m/min", cut.Find("[data-testid=velocidad-esperada-valor]").TextContent);
        Assert.Equal("11.200 mangas × 30 m ÷ 480 min = 700 m/min", cut.Find("[data-testid=velocidad-esperada-cuenta]").TextContent);
    }

    [Fact]
    public void Formulario_CambiaElProducto_UsaSusMetros()
    {
        var cut = Pantalla(Tango2Sh30());
        cut.Find("button[title='Cargar una vigencia nueva con estos valores']").Click();
        Assert.Equal("700 m/min", cut.Find("[data-testid=velocidad-esperada-valor]").TextContent);
        // los metros salen del producto elegido (bUnit permite el cambio aunque el select esté deshabilitado en pantalla)
        cut.Find("[data-testid=select-producto]").Change("2");
        Assert.Contains("metros por manga", cut.Find("[data-testid=velocidad-esperada-falta]").TextContent);
        Assert.Contains("Maestros → Productos", cut.Find("[data-testid=velocidad-esperada-falta]").TextContent);
    }
}
