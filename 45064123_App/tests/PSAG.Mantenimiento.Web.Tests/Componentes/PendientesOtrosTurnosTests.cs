using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · 2a (bUnit): "Pendientes de otros turnos" del obligado a turno en /detenciones/pendientes. Lista aparte, SÓLO
/// VER (sin Declarar), con el motivo (suya / turno sin operador); el código abre el modal de sólo lectura (N1).
/// </summary>
public class PendientesOtrosTurnosTests : TestContext
{
    private readonly DetencionesServiceFalso _detenciones = new();

    public PendientesOtrosTurnosTests()
    {
        Services.AddSingleton<IDetencionesService>(_detenciones);
    }

    private static List<PendienteDeclaracionDto> Dos() =>
    [
        new() { DetencionId = 21, Codigo = "DET-20261214-000021", Fecha = new DateOnly(2026, 12, 14), LineaNombre = "TANGO 2", TurnoNombre = "Turno 1", MinutosEfectivos = 0, SegundosDetectados = 600 },
        new() { DetencionId = 22, Codigo = "DET-20261213-000022", Fecha = new DateOnly(2026, 12, 13), LineaNombre = "TANGO 2", TurnoNombre = "Turno 3", SinOperador = true }
    ];

    [Fact]
    public void ListaLasDeOtrosTurnos_ConElMotivo_SinBotonDeclarar()
    {
        var cut = RenderComponent<PendientesOtrosTurnos>(p => p.Add(x => x.Items, Dos()));

        var filas = cut.FindAll("[data-testid=tabla-pendientes-otros-turnos] tbody tr");
        Assert.Equal(2, filas.Count);
        Assert.Contains("Tuya", filas[0].TextContent);
        Assert.Contains("Turno sin operador", filas[1].TextContent);
        Assert.Contains("Sólo ver", cut.Find("[data-testid=pendientes-otros-turnos]").TextContent);
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Contains("Declarar"));
        Assert.Empty(cut.FindAll("[data-testid=modal-declarar]"));
    }

    [Fact]
    public void ElCodigoAbreLaDetencionEnSoloLectura()
    {
        _detenciones.Detalles[22] = new DetencionDetalleDto
        {
            DetencionId = 22, Codigo = "DET-20261213-000022", EstadoActual = "PENDIENTE_JUSTIFICACION",
            EstadoActualDescripcion = "Pendiente de declaración", LineaNombre = "TANGO 2", TurnoNombre = "Turno 3"
        };
        var cut = RenderComponent<PendientesOtrosTurnos>(p => p.Add(x => x.Items, Dos()));

        cut.FindAll("[data-testid=codigo-otro-turno]")[1].Click();

        var modal = cut.Find("[data-testid=modal-detencion-resumen]");
        Assert.Equal("true", modal.GetAttribute("data-solo-lectura"));
        Assert.Equal([22L], _detenciones.Pedidas);
    }

    [Fact]
    public void SinPendientes_AvisaQueNoHay()
    {
        var cut = RenderComponent<PendientesOtrosTurnos>(p => p.Add(x => x.Items, new List<PendienteDeclaracionDto>()));
        Assert.Contains("No tenés pendientes de otros turnos.", cut.Find("[data-testid=tabla-pendientes-otros-turnos]").TextContent);
    }
}
