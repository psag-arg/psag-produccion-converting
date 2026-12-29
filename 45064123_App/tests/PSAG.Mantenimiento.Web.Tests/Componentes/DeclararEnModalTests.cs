using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · N2 (bUnit): en el tablero gerencial (sólo lectura) declaran desde el modal los que pueden (PuedeDeclarar:
/// admin, supervisor); el que no (gerencia, operario mirando un tablero ajeno) lo ve en sólo lectura. Y en
/// /detenciones/pendientes "Declarar" abre el formulario en un modal, sin navegar, y avisa para refrescar la lista.
/// </summary>
public class DeclararEnModalTests : TableroBunit
{
    public DeclararEnModalTests()
    {
        Declaracion.Responder(nameof(IDeclaracionDetencionService.GetAsync), a => new DeclaracionDetencionDto
        {
            DetencionId = (long)a![0]!, Codigo = "DET-20261215-000011", LineaId = 1, LineaNombre = "TANGO 2", TurnoNombre = "Turno 2",
            EstadoActual = "PENDIENTE_JUSTIFICACION", EstadoActualDescripcion = "Pendiente", PendienteDeclaracion = true
        });
        // T-1253: el tipo de falla es obligatorio; el formulario necesita tipos para elegir.
        var (catalogos, control) = Falso<ICatalogosService>.Crear();
        control.Responder(nameof(ICatalogosService.GetTiposFallaAsync), _ => new List<TipoFallaDto> { new() { TipoFallaId = 3, Nombre = "Mecánica", Activo = true } });
        Services.AddSingleton(catalogos);
    }

    [Fact]
    public void Gerencial_ConPuedeDeclarar_ElAdminDeclaraEnElModalSinSalir()
    {
        var cut = Gerencial(ConPendiente(soloLectura: true, puedeDeclarar: true));
        cut.Find("[data-testid=cifra-pendientes]").Click();
        var modal = cut.Find("[data-testid=modal-detalle]");
        Assert.Equal("false", modal.GetAttribute("data-solo-lectura"));
        cut.Find(".boton-declarar").Click();

        // El formulario de declaración, en el mismo modal (no navega).
        Assert.Contains("Declarar detención", cut.Find("[data-testid=modal-detalle]").TextContent);
        Assert.Contains("DET-20261215-000011", cut.Find("[data-testid=modal-detalle]").TextContent);
        Assert.EndsWith("produccion/tablero/gerencial", Services.GetRequiredService<Bunit.TestDoubles.FakeNavigationManager>().Uri);
        Assert.Contains(Declaracion.Llamadas, l => l.Metodo == nameof(IDeclaracionDetencionService.GetAsync) && (long)l.Argumentos![0]! == 11);
    }

    [Fact]
    public void Gerencial_SinPuedeDeclarar_SoloLectura()
    {
        var cut = Gerencial(ConPendiente(soloLectura: true, puedeDeclarar: false));
        cut.Find("[data-testid=cifra-pendientes]").Click();
        Assert.Equal("true", cut.Find("[data-testid=modal-detalle]").GetAttribute("data-solo-lectura"));
        Assert.Empty(cut.FindAll(".boton-declarar"));
        Assert.NotNull(cut.Find("[data-testid=pendientes-solo-lectura]"));
    }

    [Fact]
    public void Operador_EnSuTurno_SigueDeclarando()
    {
        var cut = DelOperador(ConPendiente(soloLectura: false, puedeDeclarar: true));
        Assert.NotNull(cut.Find("[data-testid=aviso-pendientes]"));
        cut.Find("[data-testid=cifra-pendientes]").Click();
        Assert.Single(cut.FindAll(".boton-declarar"));
    }

    [Fact]
    public void Pendientes_DeclararAbreElModal_YAvisaAlGuardar()
    {
        var avisos = 0;
        var cut = RenderComponent<PendientesDeclaracion>(p => p
            .Add(x => x.Items, [new PendienteDeclaracionDto { DetencionId = 11, Codigo = "DET-20261215-000011", LineaNombre = "TANGO 2", TurnoNombre = "Turno 2" }])
            .Add(x => x.AlDeclarar, () => { avisos++; }));
        Assert.Empty(cut.FindAll("[data-testid=modal-declarar]"));

        cut.Find("[data-testid=tabla-pendientes-declaracion] button.btn-primary").Click();
        var modal = cut.Find("[data-testid=modal-declarar]");
        Assert.Contains("DET-20261215-000011", modal.TextContent);
        Assert.EndsWith("localhost/", Services.GetRequiredService<Bunit.TestDoubles.FakeNavigationManager>().Uri);   // no navegó

        // Guardar: el formulario declara y el componente avisa a la página (que refresca la lista).
        Declaracion.Responder(nameof(IDeclaracionDetencionService.DeclararAsync), _ =>
            ((DeclararDetencionResponse?)new DeclararDetencionResponse { DetencionId = 11, Codigo = "DET-20261215-000011", MinutosEfectivos = 6 }, (string?)null));
        cut.Find("[data-testid=modal-declarar] [data-testid=tipo-falla]").Change("3");
        cut.Find("[data-testid=modal-declarar] [data-testid=minutos]").Change("6");
        cut.Find("[data-testid=modal-declarar] [data-testid=descripcion]").Change("Se trabó la cortadora");
        cut.Find("[data-testid=guardar-declaracion]").Click();
        Assert.Equal(1, avisos);
        Assert.NotNull(cut.Find("[data-testid=declarada-ok]"));

        // "Volver a la lista" cierra el modal.
        cut.Find("[data-testid=declarada-ok] button").Click();
        Assert.Empty(cut.FindAll("[data-testid=modal-declarar]"));
    }
}

/// <summary>
/// T-1143 · 2d (bUnit): el operario (obligado a turno) con el permiso del tablero gerencial lo usa con fecha, línea y turno
/// (sólo sus líneas: la lista la arma la API) y, en un turno que no es el suyo, lo ve en sólo lectura y sin declarar.
/// </summary>
public class GerencialDelOperarioTests : TableroBunit
{
    [Fact]
    public void Operario_EnElGerencial_ConFiltros_SoloLectura_SinDeclarar()
    {
        TurnoPropio.Responder(nameof(ITurnoPropioService.ObtenerAsync), _ => new EstadoTurnoPropio(true, new TurnoProduccionDto { TurnoProduccionId = 99 }));
        var cut = Gerencial(ConPendiente(soloLectura: true, puedeDeclarar: false));

        // Filtros del gerencial (fecha, línea, turno), no el tablero fijo del operador
        var selector = cut.Find("[data-testid=selector-gerencial]");
        Assert.NotNull(selector.QuerySelector("#ger-fecha"));
        Assert.NotNull(selector.QuerySelector("#ger-linea"));
        Assert.Contains("Gerencial · sólo lectura", selector.TextContent);
        Assert.Contains(Tablero.Llamadas, l => l.Metodo == nameof(ITableroService.GetTurnoGerencialAsync));
        Assert.DoesNotContain(Tablero.Llamadas, l => l.Metodo == nameof(ITableroService.GetTurnoAsync));

        // Pendientes del turno: sólo lectura, sin Declarar
        cut.Find("[data-testid=cifra-pendientes]").Click();
        Assert.Equal("true", cut.Find("[data-testid=modal-detalle]").GetAttribute("data-solo-lectura"));
        Assert.Empty(cut.FindAll(".boton-declarar"));
        Assert.Empty(cut.FindAll("[data-testid=aviso-pendientes]"));
    }
}
