using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages.Produccion;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · 2d rehecho (bUnit): UN solo tablero para el operador. En /produccion/tablero ve su turno (declara) y, en la misma
/// pantalla, "Ver otro turno" (fecha, SUS líneas —las que devuelve la API— y turno): otro turno en sólo lectura con el cartel
/// "Estás viendo …" y "Volver a mi turno", sin Declarar ni aviso de pendientes. El gerencial es otra página: navegar por el
/// menú de un tablero al otro cambia de modo (antes quedaba "pegado"), y el obligado no lo usa (menú ni dirección).
/// </summary>
public class TableroUnicoOperadorTests : TableroBunit
{
    private static readonly DateOnly Hoy = new(2026, 12, 22);

    private static TableroTurnoDto Turno(long id, int linea, string lineaNombre, string codigo, DateOnly fecha, bool abierto, bool soloLectura)
    {
        var t = ConPendiente(soloLectura, puedeDeclarar: !soloLectura);
        t.TurnoProduccionId = id;
        t.LineaId = linea;
        t.LineaNombre = lineaNombre;
        t.TurnoCodigo = codigo;
        t.FechaProduccion = fecha;
        t.Abierto = abierto;
        return t;
    }

    /// <summary>Obligado en su T2 de TANGO 2 (id 50); sus líneas: TANGO 2 (1) y FUTURA 1 (2).</summary>
    private IRenderedComponent<TableroOperador> OperadorConSusLineas()
    {
        Tablero.Responder(nameof(ITableroService.GetTurnosAsync), a => new TurnosTableroDto
        {
            Fecha = (DateOnly)a![0]!,
            Lineas = [new LineaTableroDto { LineaId = 1, Nombre = "TANGO 2" }, new LineaTableroDto { LineaId = 2, Nombre = "FUTURA 1" }],
            Turnos =
            [
                new TurnoTableroItemDto { TurnoProduccionId = 40, LineaId = 1, TurnoCodigo = "T1", InicioProgramado = DateTimeOffset.Now.AddHours(-16) },
                new TurnoTableroItemDto { TurnoProduccionId = 50, LineaId = 1, TurnoCodigo = "T2", Abierto = true, InicioProgramado = DateTimeOffset.Now.AddHours(-8) },
                new TurnoTableroItemDto { TurnoProduccionId = 61, LineaId = 2, TurnoCodigo = "T1", InicioProgramado = DateTimeOffset.Now.AddHours(-16) }
            ]
        });
        Tablero.Responder(nameof(ITableroService.GetTurnoGerencialAsync), a => (long)a![0]! switch
        {
            40 => Turno(40, 1, "TANGO 2", "T1", Hoy.AddDays(-1), abierto: false, soloLectura: true),
            61 => Turno(61, 2, "FUTURA 1", "T1", Hoy.AddDays(-1), abierto: false, soloLectura: true),
            _ => throw new HttpRequestException("Esa línea no está entre las tuyas.")
        });
        return DelOperador(Turno(50, 1, "TANGO 2", "T2", Hoy, abierto: true, soloLectura: false));
    }

    [Fact]
    public void Obligado_VeSuTurno_YVerOtroTurnoConSusLineas()
    {
        var cut = OperadorConSusLineas();

        // Su turno, como siempre: declara, sin filtros del gerencial
        Assert.NotNull(cut.Find("[data-testid=aviso-pendientes]"));
        Assert.Empty(cut.FindAll("[data-testid=selector-gerencial]"));
        Assert.Empty(cut.FindAll("[data-testid=cartel-otro-turno]"));

        cut.Find("[data-testid=boton-ver-otro]").Click();

        // Fecha de su turno; líneas: sólo las que da la API (sus líneas asignadas); turnos de la línea del turno que ve
        var pedido = Assert.Single(Tablero.Llamadas, l => l.Metodo == nameof(ITableroService.GetTurnosAsync));
        Assert.Equal(Hoy, (DateOnly)pedido.Argumentos![0]!);
        Assert.Equal(["TANGO 2", "FUTURA 1"], cut.FindAll("#otro-linea option").Select(o => o.TextContent));
        Assert.Equal("2026-12-22", cut.Find("#otro-fecha").GetAttribute("value"));
        var botones = cut.FindAll("[data-testid=otro-turnos] button").Select(b => b.TextContent.Trim()).ToList();
        Assert.Equal(["T1", "T2 ● (mío)"], botones);

        // Otra línea: sus turnos; otra fecha: vuelve a pedir la lista
        cut.Find("#otro-linea").Change("2");
        Assert.Equal(["T1"], cut.FindAll("[data-testid=otro-turnos] button").Select(b => b.TextContent.Trim()));
        cut.Find("#otro-fecha").Change("2026-12-20");
        Assert.Contains(Tablero.Llamadas, l => l.Metodo == nameof(ITableroService.GetTurnosAsync) && (DateOnly)l.Argumentos![0]! == new DateOnly(2026, 12, 20));
    }

    [Fact]
    public void Obligado_OtroTurno_CartelSoloLecturaSinDeclarar_YVolverASuTurnoEditable()
    {
        var cut = OperadorConSusLineas();
        cut.Find("[data-testid=boton-ver-otro]").Click();
        cut.Find("[data-testid=otro-turnos] button[data-turno='40']").Click();

        // Cartel visible y "Volver a mi turno"; sin aviso de pendientes ni Declarar (modales en sólo lectura)
        var cartel = cut.Find("[data-testid=cartel-otro-turno]");
        Assert.Contains("Estás viendo T1 del 21/12/2026 · TANGO 2 · sólo lectura", cartel.TextContent);
        Assert.Contains("Volver a mi turno", cut.Find("[data-testid=volver-mi-turno]").TextContent);
        Assert.Contains(Tablero.Llamadas, l => l.Metodo == nameof(ITableroService.GetTurnoGerencialAsync) && (long)l.Argumentos![0]! == 40);
        Assert.Empty(cut.FindAll("[data-testid=aviso-pendientes]"));
        cut.Find("[data-testid=cifra-pendientes]").Click();
        Assert.Equal("true", cut.Find("[data-testid=modal-detalle]").GetAttribute("data-solo-lectura"));
        Assert.Empty(cut.FindAll(".boton-declarar"));
        cut.Find("[data-testid=modal-detalle] .btn-close").Click();

        // Volver: su turno, editable (aviso y Declarar), sin cartel ni selector abierto
        var antes = Tablero.Llamadas.Count(l => l.Metodo == nameof(ITableroService.GetTurnoAsync));
        cut.Find("[data-testid=volver-mi-turno]").Click();
        Assert.Empty(cut.FindAll("[data-testid=cartel-otro-turno]"));
        Assert.Equal(antes + 1, Tablero.Llamadas.Count(l => l.Metodo == nameof(ITableroService.GetTurnoAsync)));
        Assert.NotNull(cut.Find("[data-testid=aviso-pendientes]"));
        Assert.NotNull(cut.Find("[data-testid=boton-ver-otro]"));
        cut.Find("[data-testid=cifra-pendientes]").Click();
        Assert.Equal("false", cut.Find("[data-testid=modal-detalle]").GetAttribute("data-solo-lectura"));
        Assert.Single(cut.FindAll(".boton-declarar"));
    }

    [Fact]
    public void Obligado_ElegirSuPropioTurno_EsVolverASuTurno()
    {
        var cut = OperadorConSusLineas();
        cut.Find("[data-testid=boton-ver-otro]").Click();
        cut.Find("[data-testid=otro-turnos] button[data-turno='40']").Click();
        Assert.NotNull(cut.Find("[data-testid=cartel-otro-turno]"));
        cut.Find("[data-testid=otro-turnos] button[data-turno='50']").Click();
        Assert.Empty(cut.FindAll("[data-testid=cartel-otro-turno]"));
        Assert.DoesNotContain(Tablero.Llamadas, l => l.Metodo == nameof(ITableroService.GetTurnoGerencialAsync) && (long)l.Argumentos![0]! == 50);
        Assert.NotNull(cut.Find("[data-testid=aviso-pendientes]"));
    }

    [Fact]
    public void Obligado_SiNoPuedeVerElTurno_SigueEnElSuyo()
    {
        var cut = OperadorConSusLineas();
        cut.Find("[data-testid=boton-ver-otro]").Click();
        cut.Find("#otro-linea").Change("2");
        // La API lo rechaza (p. ej. 403): no queda un cartel con datos de otro turno
        Tablero.Responder(nameof(ITableroService.GetTurnoGerencialAsync), _ => throw new HttpRequestException("Esa línea no está entre las tuyas."));
        cut.Find("[data-testid=otro-turnos] button[data-turno='61']").Click();
        Assert.Empty(cut.FindAll("[data-testid=cartel-otro-turno]"));
        Assert.NotNull(cut.Find("[data-testid=aviso-pendientes]"));
    }

    [Fact]
    public void Obligado_QueEntraAlGerencialPorLaDireccion_VaASuTablero()
    {
        TurnoPropio.Responder(nameof(ITurnoPropioService.ObtenerAsync), _ => new EstadoTurnoPropio(true, new TurnoProduccionDto()));
        var nav = Services.GetRequiredService<FakeNavigationManager>();
        nav.NavigateTo("produccion/tablero/gerencial");
        RenderComponent<TableroGerencial>();
        Assert.EndsWith("/produccion/tablero", nav.Uri);
        Assert.DoesNotContain(Tablero.Llamadas, l => l.Metodo is nameof(ITableroService.GetTurnosAsync) or nameof(ITableroService.GetTurnoGerencialAsync));
    }

    /// <summary>El router de la app (como el menú: NavLink = navegar sin recargar).</summary>
    private IRenderedComponent<Router> ConRouter()
    {
        RenderFragment<RouteData> encontrada = datos => b =>
        {
            b.OpenComponent<RouteView>(0);
            b.AddAttribute(1, nameof(RouteView.RouteData), datos);
            b.CloseComponent();
        };
        return RenderComponent<Router>(p => p
            .Add(r => r.AppAssembly, typeof(TableroOperador).Assembly)
            .Add(r => r.Found, encontrada)
            .Add(r => r.NotFound, b => b.AddContent(0, "no encontrada")));
    }

    [Fact]
    public void Supervisor_NavegarPorElMenuDelTableroAlGerencial_CambiaDeModo_YVuelve()
    {
        // Supervisor (no obligado) con los dos tableros: un turno elegible en el gerencial
        Tablero.Responder(nameof(ITableroService.GetTurnosAsync), _ => new TurnosTableroDto
        {
            Lineas = [new LineaTableroDto { LineaId = 1, Nombre = "TANGO 2" }],
            Turnos = [new TurnoTableroItemDto { TurnoProduccionId = 50, LineaId = 1, TurnoCodigo = "T2", Abierto = true }]
        });
        Tablero.Responder(nameof(ITableroService.GetTurnoGerencialAsync), _ => Turno(50, 1, "TANGO 2", "T2", Hoy, abierto: true, soloLectura: true));
        var nav = Services.GetRequiredService<FakeNavigationManager>();
        nav.NavigateTo("produccion/tablero");
        var cut = ConRouter();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#tablero-linea")));
        Assert.Empty(cut.FindAll("[data-testid=selector-gerencial]"));

        // Menú → gerencial (mismo circuito, sin recargar): fecha, línea y turno
        nav.NavigateTo("produccion/tablero/gerencial");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid=selector-gerencial]")));
        Assert.Empty(cut.FindAll("#tablero-linea"));
        Assert.Contains(Tablero.Llamadas, l => l.Metodo == nameof(ITableroService.GetTurnosAsync));

        // Y de vuelta al tablero del turno
        nav.NavigateTo("produccion/tablero");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#tablero-linea")));
        Assert.Empty(cut.FindAll("[data-testid=selector-gerencial]"));
    }

    [Fact]
    public void ElOperadorNoTieneDosTableros_ElObligadoNoVeElGerencialEnElMenuAunqueTengaElPermiso()
    {
        static PermisosUsuario ConGerencial(string rol, bool obligado)
        {
            var dto = MenuDashboardsWebTests.PermisosDe(rol, obligado).Dto;
            dto.Opciones.Add(new OpcionPermitidaDto
            {
                Codigo = Opciones.ProduccionTableroGerencial, Nombre = "Tablero de producción (gerencial)", PadreCodigo = Opciones.Dashboard,
                Ruta = "produccion/tablero/gerencial", Orden = 99, Ver = true
            });
            return new PermisosUsuario(dto);
        }

        var obligado = ConGerencial("OPERARIO", obligado: true);
        Assert.Equal(["Presupuesto vs. real", "Tablero del turno"], MenuUi.ItemsDe(obligado, Opciones.Dashboard).Select(i => i.Texto));
        // El mismo permiso para un rol no obligado sí se ve (supervisión / gerencia)
        Assert.Contains(MenuUi.ItemsDe(ConGerencial("OPERARIO", obligado: false), Opciones.Dashboard), i => i.Codigo == Opciones.ProduccionTableroGerencial);
        Assert.Contains(MenuUi.ItemsDe(MenuDashboardsWebTests.PermisosDe("SUPERVISOR"), Opciones.Dashboard), i => i.Codigo == Opciones.ProduccionTableroGerencial);
    }
}
