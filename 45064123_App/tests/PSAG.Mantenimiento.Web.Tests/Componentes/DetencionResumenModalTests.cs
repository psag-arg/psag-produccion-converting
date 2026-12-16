using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · N1 (bUnit): el modal de sólo lectura de una detención (lo abre el código DET-… del tablero gerencial, del
/// DETALLE de Presupuesto vs. real y de las declaraciones de la línea).
/// </summary>
public class DetencionResumenModalTests : TestContext
{
    private readonly DetencionesServiceFalso _detenciones = new();

    public DetencionResumenModalTests()
    {
        Services.AddSingleton<IDetencionesService>(_detenciones);
    }

    private static DetencionDetalleDto Declarada() => new()
    {
        DetencionId = 7, Codigo = "DET-20261215-000007", LineaNombre = "TANGO 2", TurnoNombre = "Turno 2",
        Fecha = new DateTime(2026, 12, 15), EstadoActual = "REGISTRADA", EstadoActualDescripcion = "Registrada",
        FechaHoraParada = new DateTimeOffset(2026, 12, 15, 14, 5, 0, TimeSpan.FromHours(-3)),
        FechaHoraArranque = new DateTimeOffset(2026, 12, 15, 14, 32, 0, TimeSpan.FromHours(-3)),
        MinutosEfectivos = 27, EquipoNombre = "Cortadora", TipoFallaNombre = "Mecánica", DetalleFallaNombre = "Cuchilla rota",
        Descripcion = "Se rompió la cuchilla, se cambió.", OrigenRegistro = "CAMARA", CreadoPorUsuarioNombre = "Oper Dos",
        FechaHoraCreacion = new DateTimeOffset(2026, 12, 15, 14, 5, 0, TimeSpan.FromHours(-3)),
        HistorialEstados = [new DetencionHistorialDto { EstadoNuevo = "REGISTRADA", EstadoNuevoDescripcion = "Registrada", FechaHora = DateTimeOffset.Now }]
    };

    [Fact]
    public void SinId_NoDibujaNada()
    {
        var cut = RenderComponent<DetencionResumenModal>(p => p.Add(x => x.DetencionId, null));
        Assert.Empty(cut.FindAll("[data-testid=modal-detencion-resumen]"));
        Assert.Empty(_detenciones.Pedidas);
    }

    [Fact]
    public void MuestraLosDatos_DescripcionYDetalleDeFalla_SinBotonesDeAccion()
    {
        _detenciones.Detalles[7] = Declarada();
        var cut = RenderComponent<DetencionResumenModal>(p => p.Add(x => x.DetencionId, 7L));

        var modal = cut.Find("[data-testid=modal-detencion-resumen]");
        Assert.Equal("true", modal.GetAttribute("data-solo-lectura"));
        Assert.Contains("DET-20261215-000007", cut.Find(".modal-title").TextContent);
        Assert.Equal("Cuchilla rota", cut.Find("[data-testid=resumen-detalle-falla]").TextContent.Trim());
        Assert.Equal("Se rompió la cuchilla, se cambió.", cut.Find("[data-testid=resumen-descripcion]").TextContent.Trim());
        Assert.Equal("14:05–14:32", cut.Find("[data-testid=resumen-horas]").TextContent.Trim());
        Assert.Equal("27 min", cut.Find("[data-testid=resumen-minutos]").TextContent.Trim());
        // Sólo lectura: ningún input, ni Analizar/Cerrar detención/Editar; un único botón "Cerrar" (más la X).
        Assert.Empty(cut.FindAll("input, textarea, select"));
        var botones = cut.FindAll("button").Select(b => b.TextContent.Trim()).Where(t => t.Length > 0).ToList();
        Assert.Equal(["Cerrar"], botones);
        Assert.Equal([7L], _detenciones.Pedidas);
    }

    [Fact]
    public void Pendiente_MuestraElAvisoYLaDuracionDetectada()
    {
        var d = Declarada();
        d.EstadoActual = "PENDIENTE_JUSTIFICACION";
        d.EstadoActualDescripcion = "Pendiente de justificación";
        d.Descripcion = string.Empty;
        d.DetalleFallaNombre = null;
        d.MinutosEfectivos = 0;
        d.SegundosDetectados = 600;
        _detenciones.Detalles[7] = d;
        var cut = RenderComponent<DetencionResumenModal>(p => p.Add(x => x.DetencionId, 7L));

        Assert.NotNull(cut.Find("[data-testid=resumen-pendiente]"));
        Assert.Contains("10 min", cut.Find("[data-testid=resumen-minutos]").TextContent);
        Assert.Equal("Sin descripción.", cut.Find("[data-testid=resumen-descripcion]").TextContent.Trim());
        Assert.Equal("No especificado", cut.Find("[data-testid=resumen-detalle-falla]").TextContent.Trim());
    }

    [Fact]
    public void SinAcceso_AvisaYNoRompe()
    {
        _detenciones.Prohibidas.Add(9);
        var cut = RenderComponent<DetencionResumenModal>(p => p.Add(x => x.DetencionId, 9L));
        Assert.Equal("No tenés acceso a esta detención.", cut.Find("[data-testid=resumen-error]").TextContent.Trim());
    }

    [Fact]
    public void Cerrar_AvisaAlQueLoAbrio()
    {
        _detenciones.Detalles[7] = Declarada();
        var cerrado = false;
        var cut = RenderComponent<DetencionResumenModal>(p => p
            .Add(x => x.DetencionId, 7L)
            .Add(x => x.AlCerrar, () => { cerrado = true; }));
        cut.Find(".modal-footer button").Click();
        Assert.True(cerrado);
    }

    [Fact]
    public void TextoDetalleDescripcion_JuntaDetalleYDescripcion()
    {
        Assert.Equal("Cuchilla rota — Se cambió", TableroUi.TextoDetalleDescripcion(new DetencionTableroDto { DetalleFallaNombre = "Cuchilla rota", Descripcion = "Se cambió" }));
        Assert.Equal("Se cambió", TableroUi.TextoDetalleDescripcion(new DetencionTableroDto { Descripcion = " Se cambió " }));
        Assert.Equal("Cuchilla rota", TableroUi.TextoDetalleDescripcion(new DetencionTableroDto { DetalleFallaNombre = "Cuchilla rota" }));
        Assert.Null(TableroUi.TextoDetalleDescripcion(new DetencionTableroDto()));
        Assert.Equal("sin hora", ProduccionUi.TextoHorasDetencion(null, null));
        Assert.Equal("14:05 (sigue)", ProduccionUi.TextoHorasDetencion(new DateTimeOffset(2026, 12, 15, 14, 5, 0, TimeSpan.Zero), null));
    }
}
