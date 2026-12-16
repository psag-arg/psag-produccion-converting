using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages;
using PSAG.Mantenimiento.Web.Services;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>T-1143 · bUnit: arma /detenciones/pendientes (MisPendientes) con servicios de prueba.</summary>
public abstract class MisPendientesBunit : TestContext
{
    protected readonly Falso<IAnalisisService> Analisis;
    protected readonly DetencionesServiceFalso Detenciones = new();
    protected readonly TestAuthorizationContext Autorizacion;

    protected MisPendientesBunit()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        IAnalisisService analisis;
        (analisis, Analisis) = Falso<IAnalisisService>.Crear();
        Services.AddSingleton(analisis);
        Services.AddSingleton<IDetencionesService>(Detenciones);
        Services.AddSingleton(Falso<IConteoCamaraService>.Crear().Servicio);
        Services.AddSingleton(Falso<IDeclaracionDetencionService>.Crear().Servicio);
        Autorizacion = this.AddTestAuthorization();
    }

    protected IRenderedComponent<MisPendientes> Pagina(MisPendientesDto dto, string rol)
    {
        Autorizacion.SetAuthorized("usuario").SetRoles(rol);
        Analisis.Responder(nameof(IAnalisisService.GetMisPendientesAsync), _ => dto);
        return RenderComponent<MisPendientes>();
    }
}

/// <summary>
/// T-1143 · /detenciones/pendientes (bUnit) para el obligado a turno: 2a (pendientes de otros turnos, sólo ver, aparte de
/// las de su turno). El supervisor la ve como siempre.
/// </summary>
public class MisPendientesTests : MisPendientesBunit
{
    private static PendienteDeclaracionDto Pendiente(long id, bool sinOperador = false) => new()
    {
        DetencionId = id, Codigo = $"DET-20261214-{id:000000}", Fecha = new DateOnly(2026, 12, 14), LineaNombre = "TANGO 2",
        TurnoNombre = "Turno 1", SinOperador = sinOperador
    };

    [Fact]
    public void Obligado_VeSusPendientesDeOtrosTurnos_AparteDeLasDeSuTurno()
    {
        var cut = Pagina(new MisPendientesDto
        {
            VeDeclaracion = true, ObligadoATurno = true,
            ParaDeclarar = [Pendiente(1)],
            ParaDeclararOtrosTurnos = [Pendiente(2), Pendiente(3, sinOperador: true)]
        }, "OPERARIO");

        // Las de su turno: con Declarar
        Assert.Single(cut.FindAll("[data-testid=tabla-pendientes-declaracion] tbody tr"));
        Assert.Contains("Declarar", cut.Find("[data-testid=tabla-pendientes-declaracion]").TextContent);
        // Las de otros turnos: lista aparte, sin Declarar
        var otras = cut.Find("[data-testid=tabla-pendientes-otros-turnos]");
        Assert.Equal(2, otras.QuerySelectorAll("tbody tr").Length);
        Assert.DoesNotContain("Declarar", otras.TextContent);
    }

    [Fact]
    public void Supervisor_NoVeLaListaDeOtrosTurnos()
    {
        var cut = Pagina(new MisPendientesDto { VeDeclaracion = true, ParaDeclarar = [Pendiente(1)] }, "SUPERVISOR");
        Assert.Single(cut.FindAll("[data-testid=tabla-pendientes-declaracion] tbody tr"));
        Assert.Empty(cut.FindAll("[data-testid=pendientes-otros-turnos]"));
    }
}
