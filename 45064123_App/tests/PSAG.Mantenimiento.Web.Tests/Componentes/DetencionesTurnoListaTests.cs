using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · N6b (bUnit): el DETALLE del turno de Presupuesto vs. real lista las detenciones largas con hora de parada,
/// minutos, tipo de falla, equipo, detalle de falla y descripción; pendientes y programadas marcadas; el código abre el
/// modal de sólo lectura de N1.
/// </summary>
public class DetencionesTurnoListaTests : TestContext
{
    private readonly DetencionesServiceFalso _detenciones = new();
    private static readonly TimeSpan Planta = TimeSpan.FromHours(-3);

    public DetencionesTurnoListaTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IDetencionesService>(_detenciones);
    }

    private static List<DetencionTurnoDto> Lista() =>
    [
        new() { DetencionId = 1, Codigo = "DET-1", FechaHoraParada = new(2026, 12, 15, 14, 5, 0, Planta), FechaHoraArranque = new(2026, 12, 15, 14, 17, 0, Planta),
                MinutosEfectivos = 12, TipoFallaNombre = "FALLA PROCESO", EquipoNombre = "Cortadora", DetalleFallaNombre = "Cuchilla rota",
                Descripcion = "Se cambió la cuchilla", Cuenta = true },
        new() { DetencionId = 2, Codigo = "DET-2", FechaHoraParada = new(2026, 12, 15, 15, 0, 0, Planta), MinutosEfectivos = 0, SegundosDetectados = 600,
                PendienteDeclaracion = true, Cuenta = true },
        new() { DetencionId = 3, Codigo = "DET-3", MinutosEfectivos = 30, TipoFallaNombre = "PARADA PROGRAMADA", Programada = true, Descripcion = "Limpieza" }
    ];

    [Fact]
    public void Columnas_Marcas_YResumenCoherente()
    {
        var cut = RenderComponent<DetencionesTurnoLista>(p => p.Add(x => x.Detenciones, Lista()));
        var encabezados = cut.FindAll("[data-testid=tabla-detenciones-turno] th").Select(th => th.TextContent).ToList();
        Assert.Equal(["Código", "Hora de parada", "Minutos", "Tipo de falla", "Equipo", "Detalle de falla", "Descripción"], encabezados);

        var filas = cut.FindAll("[data-testid=fila-detencion]");
        Assert.Equal(3, filas.Count);
        var celdas = filas[0].QuerySelectorAll("td").Select(td => td.TextContent.Trim()).ToList();
        Assert.Equal(["DET-1", "14:05–14:17", "12 min", "FALLA PROCESO", "Cortadora", "Cuchilla rota", "Se cambió la cuchilla"], celdas);
        Assert.NotNull(filas[1].QuerySelector("[data-testid=marca-pendiente]"));
        Assert.Equal("10 min (a declarar)", filas[1].QuerySelector("[data-testid=minutos]")!.TextContent.Trim());
        Assert.NotNull(filas[2].QuerySelector("[data-testid=marca-programada]"));

        // Lo que cuenta: 12 (la programada no, la pendiente con 0 hasta declararla).
        var resumen = cut.Find("[data-testid=detenciones-turno-resumen]").TextContent;
        Assert.Contains("3 detenciones", resumen);
        Assert.Contains("12 min que cuentan", resumen);
        Assert.Contains("1 pendiente de declarar", resumen);
        Assert.Contains("1 programada (no cuenta)", resumen);
        // En el celular, tarjetas con los mismos datos.
        Assert.Equal(3, cut.FindAll("[data-testid=lista-detenciones-turno] .list-group-item").Count);
    }

    [Fact]
    public void ElCodigoAbreLaDetencionEnSoloLectura()
    {
        _detenciones.Detalles[1] = new DetencionDetalleDto { DetencionId = 1, Codigo = "DET-1", Descripcion = "Se cambió la cuchilla", EstadoActual = "REGISTRADA" };
        var cut = RenderComponent<DetencionesTurnoLista>(p => p.Add(x => x.Detenciones, Lista()));
        Assert.Empty(cut.FindAll("[data-testid=modal-detencion-resumen]"));
        cut.Find("[data-codigo=DET-1] .codigo-detencion").Click();
        Assert.Equal("true", cut.Find("[data-testid=modal-detencion-resumen]").GetAttribute("data-solo-lectura"));
        Assert.Equal([1L], _detenciones.Pedidas);
    }

    [Fact]
    public void UnaSola_EnSingular()
    {
        var cut = RenderComponent<DetencionesTurnoLista>(p => p.Add(x => x.Detenciones, Lista().Take(1).ToList()));
        Assert.StartsWith("1 detención ·", cut.Find("[data-testid=detenciones-turno-resumen]").TextContent.Trim());
    }

    [Fact]
    public void SinDetenciones_LoDice()
    {
        var cut = RenderComponent<DetencionesTurnoLista>(p => p.Add(x => x.Detenciones, new List<DetencionTurnoDto>()));
        Assert.NotNull(cut.Find("[data-testid=detenciones-turno-vacio]"));
    }

    [Fact]
    public void ElModalDeDetalleDelTurno_MuestraLaLista()
    {
        var (indicadores, control) = Falso<IIndicadoresService>.Crear();
        control.Responder(nameof(IIndicadoresService.GetTurnoAsync), _ => new IndicadoresTurnoDto { TurnoProduccionId = 9, Detenciones = Lista() });
        Services.AddSingleton(indicadores);
        var (camaras, _) = Falso<IConteoCamaraService>.Crear();
        Services.AddSingleton(camaras);
        var cut = RenderComponent<DetalleTurnoModal>(p => p.Add(x => x.TurnoProduccionId, 9L).Add(x => x.FechaProduccion, new DateOnly(2026, 12, 15)));
        Assert.Equal(3, cut.FindAll("[data-testid=modal-detalle-turno] [data-testid=fila-detencion]").Count);
        Assert.Contains("Detenciones del turno", cut.Find("[data-testid=modal-detalle-turno]").TextContent);
    }
}
