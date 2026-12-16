using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · 2b (bUnit): el timer del layout cierra la sesión del obligado a turno al vencer la tolerancia: avisa 60 s
/// antes, al llegar a 0 vuelve a preguntar a la API y, vencida, hace logout (API + local) y va al login con "Terminó tu
/// turno". Supervisor / admin (no obligados): nada.
/// </summary>
public class CierreSesionTurnoTests : TestContext
{
    private readonly Falso<ITurnoPropioService> _turnoPropio;
    private readonly Falso<ITurnosProduccionService> _turnos;
    private readonly Falso<IAuthService> _auth;
    private DateTime _ahora = new(2026, 12, 16, 17, 0, 0, DateTimeKind.Utc);

    public CierreSesionTurnoTests()
    {
        ITurnoPropioService turnoPropio; ITurnosProduccionService turnos; IAuthService auth;
        (turnoPropio, _turnoPropio) = Falso<ITurnoPropioService>.Crear();
        (turnos, _turnos) = Falso<ITurnosProduccionService>.Crear();
        (auth, _auth) = Falso<IAuthService>.Crear();
        Services.AddSingleton(turnoPropio);
        Services.AddSingleton(turnos);
        Services.AddSingleton(auth);
        _turnoPropio.Responder(nameof(ITurnoPropioService.ObtenerAsync), _ => new EstadoTurnoPropio(true, null));
    }

    private string Uri => Services.GetRequiredService<FakeNavigationManager>().Uri;

    private void ApiResponde(CierreSesionDto dto) => _turnos.Responder(nameof(ITurnosProduccionService.GetCierreSesionAsync), _ => dto);

    private IRenderedComponent<CierreSesionTurno> Render() => RenderComponent<CierreSesionTurno>(p => p
        .Add(x => x.Reloj, () => _ahora)
        .Add(x => x.Tic, TimeSpan.FromMilliseconds(20))
        .Add(x => x.Consulta, TimeSpan.FromHours(1)));

    private int Consultas() => _turnos.Llamadas.Count(l => l.Metodo == nameof(ITurnosProduccionService.GetCierreSesionAsync));

    private bool HizoLogout() => _auth.Llamadas.Any(l => l.Metodo == nameof(IAuthService.LogoutAsync));

    [Fact]
    public void Lejos_NoAvisa()
    {
        ApiResponde(new CierreSesionDto { Aplica = true, SegundosRestantes = 1800 });
        var cut = Render();
        Assert.Empty(cut.FindAll("[data-testid=aviso-cierre-sesion]"));
        Assert.Equal(1, Consultas());
    }

    [Fact]
    public void AvisaSesentaSegundosAntes_YAlVencerHaceLogoutYVaAlLoginConTerminoTuTurno()
    {
        ApiResponde(new CierreSesionDto { Aplica = true, SegundosRestantes = 90 });
        var cut = Render();
        Assert.Empty(cut.FindAll("[data-testid=aviso-cierre-sesion]"));

        _ahora = _ahora.AddSeconds(40);   // faltan 50 s
        cut.WaitForAssertion(() => Assert.Equal("50 s", cut.Find("[data-testid=segundos-cierre]").TextContent.Trim()));
        Assert.Contains("Terminó tu turno", cut.Find("[data-testid=aviso-cierre-sesion]").TextContent);
        Assert.False(HizoLogout());

        // Llegó a 0: vuelve a preguntar; la API dice que venció → logout y al login
        ApiResponde(new CierreSesionDto { Aplica = true, Vencida = true, SegundosRestantes = 0 });
        _ahora = _ahora.AddSeconds(55);
        cut.WaitForAssertion(() => Assert.EndsWith(RutasLogin.TurnoTerminado, Uri));
        Assert.True(HizoLogout());
        Assert.True(Consultas() >= 2);
    }

    [Fact]
    public void AlLlegarACero_SiEntroAOtroTurno_NoCierra()
    {
        ApiResponde(new CierreSesionDto { Aplica = true, SegundosRestantes = 10 });
        var cut = Render();
        Assert.NotNull(cut.Find("[data-testid=aviso-cierre-sesion]"));

        // Entró al turno siguiente: la API corre el cierre 8 h
        ApiResponde(new CierreSesionDto { Aplica = true, SegundosRestantes = 8 * 3600 });
        _ahora = _ahora.AddSeconds(15);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid=aviso-cierre-sesion]")));
        Assert.False(HizoLogout());
        Assert.DoesNotContain("login", Uri);
    }

    [Fact]
    public void YaVencida_AlAbrir_CierraEnseguida()
    {
        ApiResponde(new CierreSesionDto { Aplica = true, Vencida = true, SegundosRestantes = 0 });
        Render();
        Assert.True(HizoLogout());
        Assert.EndsWith(RutasLogin.TurnoTerminado, Uri);
    }

    [Fact]
    public void CerrarSesionAhora_DesdeElAviso()
    {
        ApiResponde(new CierreSesionDto { Aplica = true, SegundosRestantes = 30 });
        var cut = Render();
        cut.Find("[data-testid=cerrar-sesion-ahora]").Click();
        Assert.True(HizoLogout());
        Assert.EndsWith(RutasLogin.TurnoTerminado, Uri);
    }

    [Fact]
    public void NoObligado_SupervisorOAdmin_NiPregunta()
    {
        _turnoPropio.Responder(nameof(ITurnoPropioService.ObtenerAsync), _ => EstadoTurnoPropio.Libre);
        var cut = Render();
        Assert.Equal(0, Consultas());
        Assert.Empty(cut.FindAll("[data-testid=aviso-cierre-sesion]"));
        Assert.False(HizoLogout());
    }

    [Fact]
    public void Login_ConTurnoTerminado_MuestraElAviso()
    {
        Services.AddSingleton(Falso<IPermisosService>.Crear().Servicio);
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo(RutasLogin.TurnoTerminado);
        var cut = RenderComponent<Login>();
        Assert.Contains("Terminó tu turno", cut.Find("[data-testid=aviso-turno-terminado]").TextContent);
    }

    [Fact]
    public void PaginaProtegidaDespuesDelCierrePorTurno_VaAlLoginConTerminoTuTurno_NoASesionVencida()
    {
        // Llamadas y páginas en vuelo cuando se cerró la sesión por fin de turno (DEV: ganaba "sesión vencida").
        var proveedor = new CustomAuthStateProvider(Falso<Blazored.LocalStorage.ILocalStorageService>.Crear().Servicio, new HttpClient());
        proveedor.MarcarTurnoTerminado();
        Services.AddSingleton(proveedor);
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo("produccion/inicio-turno");
        RenderComponent<RedirectToLogin>();
        Assert.EndsWith(RutasLogin.TurnoTerminado, Uri);
    }
}
