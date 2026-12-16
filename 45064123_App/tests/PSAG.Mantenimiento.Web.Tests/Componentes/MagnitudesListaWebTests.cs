using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages.Produccion;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · Punto 4 / N5 (bUnit): las pantallas muestran la LISTA de magnitudes que manda la API (barras del tablero,
/// tabla por producto, Presupuesto vs. real y su detalle). Las que no tienen presupuesto van sin objetivo; sin cámara
/// oficial de mangas la eficiencia dice "sin datos" y por qué; ya no hay "(sin cámara)".
/// </summary>
public class MagnitudesListaWebTests : TestContext
{
    private readonly Falso<IIndicadoresService> _indicadores;

    public MagnitudesListaWebTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        IIndicadoresService servicio;
        (servicio, _indicadores) = Falso<IIndicadoresService>.Crear();
        Services.AddSingleton(servicio);
        Services.AddSingleton(Falso<ICatalogosService>.Crear().Servicio);
        Services.AddSingleton(Falso<IConteoCamaraService>.Crear().Servicio);
        Services.AddSingleton<IDetencionesService>(new DetencionesServiceFalso());
        var (permisos, control) = Falso<IPermisosService>.Crear();
        control.Responder(nameof(IPermisosService.ObtenerAsync), _ => PermisosUsuario.Ninguno);
        Services.AddSingleton(permisos);
    }

    private static ComparacionProduccionDto C(string magnitud, decimal? real, decimal? objetivo, decimal? porcentaje = null) => new()
    {
        Magnitud = magnitud, Real = real, Objetivo = objetivo, ObjetivoTurno = objetivo, Porcentaje = porcentaje,
        Estado = objetivo == null ? "SIN_OBJETIVO" : porcentaje == null ? "SIN_DATOS" : "OK"
    };

    [Fact]
    public void Barras_UnaPorMagnitud_ConAltoCalculado_YPalletsSinObjetivo()
    {
        var cut = RenderComponent<BarrasProduccion>(p => p.Add(x => x.Produccion, new ProduccionTableroDto
        {
            ProductoNombre = "SH 30",
            Barras =
            [
                new() { Magnitud = "MANGAS", Real = 5000, ObjetivoTurno = 11200, PorcentajeTurno = 44.6m, Estado = "OK", Nivel = "VERDE" },
                new() { Magnitud = "BOLSONES", Real = 300, ObjetivoTurno = 6500, Estado = "OK", Nivel = "ROJO" },
                new() { Magnitud = "PALLETS", Real = 30, Estado = "SIN_OBJETIVO", Nivel = "SIN_DATO" }
            ]
        }));

        Assert.Equal(["MANGAS", "BOLSONES", "PALLETS"], cut.FindAll("[data-testid^=etiqueta-]").Select(e => e.TextContent));
        Assert.Equal($"0 0 480 {BarrasProduccion.Alto(3)}", cut.Find("[data-testid=barras-produccion]").GetAttribute("viewBox"));
        Assert.Equal(166, BarrasProduccion.Alto(3));
        Assert.Equal(112, BarrasProduccion.Alto(2));   // con dos barras, el alto de siempre
        Assert.Contains("Sin objetivo", cut.Markup);
        Assert.NotNull(cut.Find("[data-testid=barra-real-PALLETS]"));
    }

    [Fact]
    public void Barras_SinCamarasOficiales_LoDice()
    {
        var cut = RenderComponent<BarrasProduccion>(p => p.Add(x => x.Produccion, new ProduccionTableroDto()));
        Assert.Empty(cut.FindAll("[data-testid=barras-produccion]"));
        Assert.Contains("no tiene cámaras oficiales", cut.Find("[data-testid=produccion-sin-camaras]").TextContent);
    }

    [Fact]
    public void Medidor_SinCamaraDeMangas_SinDatosYPorQue()
    {
        var cut = RenderComponent<MedidorEficiencia>(p => p.Add(x => x.Eficiencia,
            new EficienciaTableroDto { Estado = "SIN_DATOS", Nivel = "SIN_DATO", SinCamaraOficial = true }));
        Assert.Contains("Sin datos", cut.Find("[data-testid=eficiencia-valor]").TextContent);
        Assert.Equal(EficienciaUi.TextoSinCamaraMangas, cut.Find("[data-testid=eficiencia-sin-camara]").TextContent.Trim());
        Assert.Empty(cut.FindAll("[data-testid=eficiencia-turno]"));
        Assert.Empty(cut.FindAll("[data-testid=aguja]"));
    }

    [Fact]
    public void TablaTramos_ColumnasPorMagnitud_SinPresupuestoSoloReal()
    {
        var cut = RenderComponent<TablaTramos>(p => p.Add(x => x.Tramos,
        [
            new TramoIndicadorDto
            {
                ProductoNombre = "SH 30", Desde = DateTimeOffset.Now,
                Magnitudes = [new() { Magnitud = "MANGAS", Real = 1200, Objetivo = 1400 }, new() { Magnitud = "PALLETS", Real = 30 }],
                Eficiencia = C("MANGAS", 1200, 1400, 85.7m)
            }
        ]));
        var encabezados = cut.FindAll("[data-testid=tabla-tramos] th").Select(th => th.TextContent.Trim()).ToList();
        Assert.Equal(["Producto", "Desde–hasta", "Mangas real / obj.", "Pallets real", "Eficiencia", "Velocidad"], encabezados);
        Assert.Equal("30", cut.Find("[data-testid=tramo-PALLETS]").TextContent.Trim());
        Assert.Equal("1.200 / 1.400", cut.Find("[data-testid=tramo-MANGAS]").TextContent.Trim().Replace(",", "."));
    }

    [Fact]
    public void PresupuestoReal_ColumnasYTarjetas_DeLaLista()
    {
        var fila = new FilaPresupuestoRealDto
        {
            Clave = "1", TurnoProduccionId = 1, LineaNombre = "TANGO 2", TurnoNombre = "Turno 2", FechaProduccion = new DateOnly(2026, 12, 15),
            Produccion = [C("MANGAS", 1200, 1400, 85.7m), C("PALLETS", 30, null)], Eficiencia = C("MANGAS", 1200, 1400, 85.7m)
        };
        _indicadores.Responder(nameof(IIndicadoresService.GetProduccionAsync), _ => new PresupuestoRealDto
        {
            Desde = new DateOnly(2026, 12, 15), Hasta = new DateOnly(2026, 12, 15), Magnitudes = ["MANGAS", "PALLETS"],
            Filas = [fila],
            Total = new FilaPresupuestoRealDto { Clave = "total", Produccion = fila.Produccion, Eficiencia = fila.Eficiencia }
        });

        var cut = RenderComponent<PresupuestoReal>();

        var encabezados = cut.FindAll("thead th").Select(th => th.TextContent.Trim()).ToList();
        Assert.Contains("Mangas obj.", encabezados);
        Assert.Contains("Mangas real", encabezados);
        Assert.Contains("Pallets real", encabezados);
        Assert.DoesNotContain("Pallets obj.", encabezados);   // sin presupuesto: sólo el real
        Assert.DoesNotContain(encabezados, e => e.StartsWith("Bolsones"));
        Assert.Single(encabezados, e => e == "Eficiencia");
        Assert.Equal(["30", "30"], cut.FindAll("[data-testid=real-PALLETS]").Select(td => td.TextContent.Trim()));
        Assert.Contains("Sin objetivo", cut.Find("[data-testid=total-PALLETS]").TextContent);
        Assert.NotNull(cut.Find("[data-testid=total-MANGAS]"));
        Assert.Empty(cut.FindAll("[data-testid=eficiencia-sin-camara]"));
    }

    [Fact]
    public void PresupuestoReal_SinCamaraDeMangas_LaEficienciaDiceSinDatosYPorQue()
    {
        var sinCamara = new ComparacionProduccionDto { Magnitud = "MANGAS", Estado = "SIN_DATOS", SinCamaraOficial = true };
        _indicadores.Responder(nameof(IIndicadoresService.GetProduccionAsync), _ => new PresupuestoRealDto
        {
            Desde = new DateOnly(2026, 12, 15), Hasta = new DateOnly(2026, 12, 15), Magnitudes = ["BOLSONES"],
            Filas = [new FilaPresupuestoRealDto { Clave = "1", TurnoProduccionId = 1, Produccion = [C("BOLSONES", 300, 6500, 4.6m)], Eficiencia = sinCamara }],
            Total = new FilaPresupuestoRealDto { Clave = "total", Produccion = [C("BOLSONES", 300, 6500, 4.6m)], Eficiencia = sinCamara }
        });

        var cut = RenderComponent<PresupuestoReal>();

        Assert.Contains(EficienciaUi.TextoSinCamaraMangas, cut.Find("[data-testid=eficiencia-sin-camara]").TextContent);
        Assert.All(cut.FindAll("td[data-testid=eficiencia]"), td => Assert.Equal("Sin datos", td.TextContent.Trim()));
        Assert.DoesNotContain(cut.FindAll("thead th"), th => th.TextContent.Trim().StartsWith("Mangas"));
    }

    [Fact]
    public void Detalle_TarjetaPorMagnitud_YSinElSinCamara()
    {
        _indicadores.Responder(nameof(IIndicadoresService.GetTurnoAsync), _ => new IndicadoresTurnoDto
        {
            TurnoProduccionId = 7, FechaProduccion = new DateOnly(2026, 12, 15),
            Produccion = [C("MANGAS", 1200, 1400, 85.7m), C("BOLSONES", 300, 800m, 36.9m), C("PALLETS", 30, null)],
            Eficiencia = C("MANGAS", 1200, 1400, 85.7m),
            Tramos =
            [
                new TramoIndicadorDto
                {
                    ProductoNombre = "SH 30", Desde = DateTimeOffset.Now,
                    Magnitudes = [new() { Magnitud = "MANGAS", Real = 1200, Objetivo = 1400, TieneCamaraOficial = true },
                                  new() { Magnitud = "BOLSONES", Real = 300, Objetivo = 800m, TieneCamaraOficial = true },
                                  new() { Magnitud = "PALLETS", Real = 30, TieneCamaraOficial = true }],
                    Eficiencia = C("MANGAS", 1200, 1400, 85.7m)
                }
            ]
        });

        var cut = RenderComponent<DetalleTurnoModal>(p => p.Add(x => x.TurnoProduccionId, 7L));

        Assert.Contains("Pallets real", cut.Find("[data-testid=detalle-PALLETS]").TextContent);
        Assert.Contains("Sin objetivo", cut.Find("[data-testid=detalle-PALLETS]").TextContent);
        Assert.Contains("de 800", cut.Find("[data-testid=detalle-BOLSONES]").TextContent);
        Assert.DoesNotContain("(sin cámara)", cut.Markup);
        // La tabla de producción: una fila por magnitud del tramo (3).
        Assert.Contains("pallets", cut.Markup);
    }
}
