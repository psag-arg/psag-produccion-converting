using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages.Produccion;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 (P4) · bUnit: un turno SIN producto (abierto por el sistema, sin operador) muestra lo que cuenta la cámara: el
/// bloque PRODUCCIÓN y el medidor del tablero, la velocidad en mangas/min, la barra de turno y Presupuesto vs. real (fila y
/// total: el real suma, el objetivo no; la eficiencia "Sin datos (sin producto declarado)").
/// </summary>
public class SinProductoWebTests : TestContext
{
    private readonly Falso<IIndicadoresService> _indicadores;

    public SinProductoWebTests()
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

    private static ComparacionProduccionDto SinProducto(string magnitud, decimal real) => new()
    {
        Magnitud = magnitud, Real = real, Estado = "SIN_OBJETIVO", Provisorio = true, SinProducto = true, RealSinProducto = real
    };

    [Fact]
    public void BloqueProduccion_SinProducto_MuestraElConteoDeLaCamara()
    {
        var cut = RenderComponent<BarrasProduccion>(p => p.Add(x => x.Produccion, new ProduccionTableroDto
        {
            Barras = [new() { Magnitud = "MANGAS", Real = 1200, Estado = "SIN_OBJETIVO", Nivel = "SIN_DATO", Provisorio = true, SinProducto = true }]
        }));

        Assert.NotNull(cut.Find("[data-testid=barra-real-MANGAS]"));
        Assert.Contains("1.200", cut.Find("[data-testid=texto-MANGAS]").TextContent.Replace(",", "."));
        Assert.Contains(EficienciaUi.TextoCamaraSinProducto, cut.Find("[data-testid=texto-MANGAS]").TextContent);
        Assert.NotNull(cut.Find("[data-testid=produccion-sin-producto]"));
    }

    [Fact]
    public void Medidor_SinProducto_SinDatosConMotivoYElReal()
    {
        var cut = RenderComponent<MedidorEficiencia>(p => p.Add(x => x.Eficiencia,
            new EficienciaTableroDto { Estado = "SIN_DATOS", Nivel = "SIN_DATO", Real = 1200, SinProducto = true }));

        Assert.Contains("Sin datos", cut.Find("[data-testid=eficiencia-valor]").TextContent);
        var texto = cut.Find("[data-testid=eficiencia-sin-producto]").TextContent.Replace(",", ".");
        Assert.Contains("Sin producto declarado", texto);
        Assert.Contains("1.200", texto);
        Assert.Empty(cut.FindAll("[data-testid=eficiencia-turno]"));
        Assert.Empty(cut.FindAll("[data-testid=aguja]"));
    }

    [Fact]
    public void Velocidad_SinProducto_EnMangasPorMinuto_SinReferencia()
    {
        var desde = new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.FromHours(-3));
        var cut = RenderComponent<LineaVelocidad>(p => p.Add(x => x.Velocidad, new VelocidadTableroDto
        {
            Desde = desde, EjeDesde = desde, EjeHasta = desde.AddHours(8), MetrosPorMinuto = [20m, 20m, 20m],
            Rangos = [new() { Desde = desde, Minutos = 3, MetrosPorMinuto = 20m, Mangas = 60, MinutosCorrida = 3 }],
            Promedio = 20m, Actual = 20m, Referencia = 0, Unidad = "mangas/min", SinProducto = true
        }));

        Assert.Contains("mangas/min", cut.Find("[data-testid=velocidad-actual]").TextContent);
        Assert.Equal("mangas/min", cut.Find("[data-testid=velocidad-unidad]").TextContent.Trim());
        Assert.NotNull(cut.Find("[data-testid=velocidad-sin-producto]"));
        Assert.Empty(cut.FindAll("[data-testid=velocidad-raya-referencia]"));   // sin raya de referencia (T-1216)
        Assert.Contains("sin referencia", cut.Find("[data-testid=velocidad-sin-referencia]").TextContent);
    }

    [Fact]
    public void BarraDeTurno_SinProducto_DiceSinProductoYLasMangasDeLaCamara()
    {
        var turno = new TurnoProduccionDto
        {
            LineaNombre = "TANGO 2", TurnoCodigo = "T1", Estado = "ABIERTO", SinOperador = true,
            InicioProgramado = new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.FromHours(-3)),
            FinProgramado = new DateTimeOffset(2026, 12, 21, 13, 0, 0, TimeSpan.FromHours(-3))
        };
        var ind = new IndicadoresTurnoDto
        {
            ACompletar = true,
            Eficiencia = new ComparacionProduccionDto { Magnitud = "MANGAS", Real = 1200, Estado = "SIN_DATOS", SinProducto = true }
        };

        var partes = ProduccionUi.PartesBarra(turno, ind);

        Assert.Contains("Sin operador", partes);
        var eficiencia = partes[^1].Replace(",", ".");
        Assert.Contains("sin producto declarado", eficiencia);
        Assert.Contains("mangas 1.200", eficiencia);
        Assert.Contains("no oficial", eficiencia);
    }

    [Fact]
    public void PresupuestoReal_FilaSinProducto_ElRealSumaYElObjetivoNo()
    {
        var conProducto = new ComparacionProduccionDto
        {
            Magnitud = "MANGAS", Real = 9000, Objetivo = 11200, ObjetivoTurno = 11200, Porcentaje = 80.4m, Estado = "OK"
        };
        var sinProducto = SinProducto("MANGAS", 1200);
        var eficienciaSinProducto = new ComparacionProduccionDto { Magnitud = "MANGAS", Real = 1200, Estado = "SIN_DATOS", SinProducto = true };
        var total = new ComparacionProduccionDto
        {
            Magnitud = "MANGAS", Real = 10200, Objetivo = 11200, ObjetivoTurno = 11200, Porcentaje = 80.4m, Estado = "OK", RealSinProducto = 1200
        };
        _indicadores.Responder(nameof(IIndicadoresService.GetProduccionAsync), _ => new PresupuestoRealDto
        {
            Desde = new DateOnly(2026, 12, 21), Hasta = new DateOnly(2026, 12, 21), Magnitudes = ["MANGAS"],
            Filas =
            [
                new FilaPresupuestoRealDto { Clave = "1", TurnoProduccionId = 1, Turnos = 1, Produccion = [conProducto], Eficiencia = conProducto },
                new FilaPresupuestoRealDto { Clave = "2", TurnoProduccionId = 2, Turnos = 1, Produccion = [sinProducto], Eficiencia = eficienciaSinProducto }
            ],
            Total = new FilaPresupuestoRealDto { Clave = "total", Turnos = 2, Produccion = [total], Eficiencia = total }
        });

        var cut = RenderComponent<PresupuestoReal>();

        Assert.Single(cut.FindAll("[data-testid=fila-sin-producto]"));
        var eficiencias = cut.FindAll("td[data-testid=eficiencia]").Select(td => td.TextContent.Trim()).ToList();
        Assert.Equal(EficienciaUi.TextoSinDatosSinProducto, eficiencias[1]);
        var reales = cut.FindAll("td[data-testid=real-MANGAS]").Select(td => td.TextContent.Replace(",", ".")).ToList();
        Assert.Contains("1.200", reales[1]);
        Assert.Contains(EficienciaUi.TextoCamaraSinProducto, cut.FindAll("td[data-testid=real-MANGAS]")[1].TextContent);
        Assert.Contains("10.200", reales[2]);
        Assert.Contains("incluye 1.200 sin producto", reales[2]);
        Assert.Contains("incluye 1.200 sin producto", cut.Find("[data-testid=total-MANGAS]").TextContent.Replace(",", "."));
    }
}
