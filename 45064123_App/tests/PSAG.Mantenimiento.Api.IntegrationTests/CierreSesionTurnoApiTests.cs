using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Application.DTOs.Auth;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;
using PSAG.Mantenimiento.Infrastructure.Identity;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1143 · 2b (opción B), con la API entera: la sesión del obligado a turno se cierra al vencer la tolerancia de su turno
/// (fin del último tramo + ABM_Turnos.ToleranciaCierreOperadorMinutos). Token con sesión de antes → 401 TURNO_TERMINADO en
/// todo (también en "Inicio de turno"), salvo el logout y la consulta del cierre. Con turno abierto o en la tolerancia, no
/// corta. Supervisor y administrador no se afectan. Un refresh no revive la sesión.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class CierreSesionTurnoApiTests : IDisposable
{
    private const string OperA = "oper-a";
    private const string OperB = "oper-b";

    private readonly BaseDePrueba _base;
    private readonly ApiDePrueba _api;
    private readonly int _linea1;

    public CierreSesionTurnoApiTests()
    {
        _base = BaseDePrueba.Crear();
        _api = new ApiDePrueba(_base);
        _ = _api.Server;

        using var ctx = _api.NuevoContexto();
        _linea1 = ctx.Lineas.OrderBy(l => l.Orden).Select(l => l.LineaId).First();
        var asignada = DateTimeOffset.UtcNow.AddDays(-1);
        ctx.OperadoresLinea.AddRange(
            new OperadorLinea { UsuarioId = OperA, LineaId = _linea1, FechaAsignacion = asignada, AsignadoPorUsuarioId = "admin" },
            new OperadorLinea { UsuarioId = OperB, LineaId = _linea1, FechaAsignacion = asignada, AsignadoPorUsuarioId = "admin" });
        ctx.SaveChanges();
    }

    public void Dispose()
    {
        _api.Dispose();
        _base.Dispose();
    }

    private static readonly DateTimeOffset Hace2Horas = DateTimeOffset.UtcNow.AddHours(-2);

    private HttpClient Operario(string id, DateTimeOffset inicioSesion) => _api.ClienteConSesion(id, inicioSesion, RolesSistema.Operario);

    private async Task<TurnoProduccionDto> AbrirAsync(string operario, bool relevar = false)
    {
        var r = await _api.Cliente(operario, RolesSistema.Operario).PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId = _linea1, relevar });
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<AperturaTurnoProduccionDto>())!.Turno!;
    }

    /// <summary>El turno de máquina cerró hace <paramref name="minutos"/> minutos (tolerancia de la semilla: 30).</summary>
    private async Task CerrarHaceAsync(long turnoProduccionId, int minutos)
    {
        using var ctx = _api.NuevoContexto();
        var t = await ctx.TurnosProduccion.SingleAsync(x => x.TurnoProduccionId == turnoProduccionId);
        t.Estado = EstadoTurnoProduccion.CERRADO_AUTOMATICO;
        t.FinReal = DateTimeOffset.UtcNow.AddMinutes(-minutos);
        await ctx.SaveChangesAsync();
    }

    private static async Task TurnoTerminado(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        var texto = await r.Content.ReadAsStringAsync();
        Assert.Contains(CierreSesionTurnoReglas.CodigoTurnoTerminado, texto);
        Assert.Contains("Terminó tu turno", texto);
    }

    [Fact]
    public async Task VencidaLaTolerancia_LaSesionDeAntes_401EnTodo_SalvoLogoutYLaConsultaDelCierre()
    {
        var turno = await AbrirAsync(OperA);
        await CerrarHaceAsync(turno.TurnoProduccionId, 40);   // límite = fin + 30 = hace 10 min

        var vieja = Operario(OperA, Hace2Horas);
        await TurnoTerminado(await vieja.GetAsync("api/detenciones"));
        await TurnoTerminado(await vieja.GetAsync("api/analisis/pendientes"));
        // También lo exento del turno obligatorio: el que llega no entra al turno con el login del anterior
        await TurnoTerminado(await vieja.GetAsync("api/turnos-produccion/mio"));
        await TurnoTerminado(await vieja.GetAsync("api/turnos-produccion/propuesta"));
        await TurnoTerminado(await vieja.PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId = _linea1 }));

        var cierre = await vieja.GetFromJsonAsync<CierreSesionDto>("api/turnos-produccion/mio/cierre-sesion");
        Assert.True(cierre!.Aplica);
        Assert.True(cierre.Vencida);
        Assert.Equal(0, cierre.SegundosRestantes);
        Assert.Equal(HttpStatusCode.NoContent, (await vieja.PostAsync("api/auth/logout", null)).StatusCode);

        // Vuelve a entrar (sesión nueva): como siempre, sin turno → 409 e Inicio de turno
        var nueva = Operario(OperA, DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Conflict, (await nueva.GetAsync("api/detenciones")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await nueva.GetAsync("api/turnos-produccion/mio")).StatusCode);
        Assert.False((await nueva.GetFromJsonAsync<CierreSesionDto>("api/turnos-produccion/mio/cierre-sesion"))!.Aplica);
    }

    [Fact]
    public async Task EnLaTolerancia_NoCorta_YElCierreDiceCuantoFalta()
    {
        var turno = await AbrirAsync(OperA);
        await CerrarHaceAsync(turno.TurnoProduccionId, 10);   // límite = dentro de 20 min

        var op = Operario(OperA, Hace2Horas);
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync("api/analisis/pendientes")).StatusCode);
        var cierre = await op.GetFromJsonAsync<CierreSesionDto>("api/turnos-produccion/mio/cierre-sesion");
        Assert.True(cierre!.Aplica);
        Assert.False(cierre.Vencida);
        Assert.InRange(cierre.SegundosRestantes!.Value, 19 * 60, 20 * 60);
        Assert.Equal(CierreSesionTurnoReglas.SegundosAviso, cierre.SegundosAviso);
    }

    [Fact]
    public async Task ConTurnoAbierto_NuncaCorta_YElCierrePrevistoEsElFinProgramadoMasLaTolerancia()
    {
        var turno = await AbrirAsync(OperA);
        var op = Operario(OperA, DateTimeOffset.UtcNow.AddHours(-10));
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync("api/detenciones")).StatusCode);
        var cierre = await op.GetFromJsonAsync<CierreSesionDto>("api/turnos-produccion/mio/cierre-sesion");
        Assert.True(cierre!.Aplica);
        Assert.False(cierre.Vencida);
        Assert.Equal(turno.FinProgramado.AddMinutes(30).ToUniversalTime(), cierre.Limite!.Value.ToUniversalTime());
    }

    [Fact]
    public async Task Relevo_ElRelevadoQuedaConElFinDeSuTramoMasLaTolerancia_ElQueEntraSigue()
    {
        var turno = await AbrirAsync(OperA);
        await AbrirAsync(OperB, relevar: true);   // B releva a A: el tramo de A termina ahora, el turno sigue abierto

        // Recién relevado: dentro de la tolerancia (A queda bloqueado como siempre, 409)
        Assert.Equal(HttpStatusCode.Conflict, (await Operario(OperA, Hace2Horas).GetAsync("api/detenciones")).StatusCode);

        // Pasada la tolerancia desde el relevo: su sesión vieja se corta; la de B (turno abierto) no
        using (var ctx = _api.NuevoContexto())
        {
            var tramo = await ctx.TurnosProduccionOperadores.SingleAsync(o => o.TurnoProduccionId == turno.TurnoProduccionId && o.OperadorUsuarioId == OperA);
            tramo.Hasta = DateTimeOffset.UtcNow.AddMinutes(-31);
            tramo.Desde = tramo.Hasta.Value.AddMinutes(-60);
            await ctx.SaveChangesAsync();
        }
        await TurnoTerminado(await Operario(OperA, Hace2Horas).GetAsync("api/detenciones"));
        Assert.Equal(HttpStatusCode.OK, (await Operario(OperB, Hace2Horas).GetAsync("api/detenciones")).StatusCode);
    }

    [Fact]
    public async Task SupervisorYAdministrador_NoSeAfectan()
    {
        using (var ctx = _api.NuevoContexto())
        {
            var turnoId = ctx.Turnos.Select(t => t.TurnoId).First();
            var viejo = ctx.TurnoProduccionId(_linea1, turnoId, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-3)));
            foreach (var usuario in new[] { "sup-1", "admin-1" })
            {
                ctx.TurnosProduccionOperadores.Add(new TurnoProduccionOperador
                {
                    TurnoProduccionId = viejo, OperadorUsuarioId = usuario, Desde = DateTimeOffset.UtcNow.AddDays(-3),
                    Hasta = DateTimeOffset.UtcNow.AddDays(-3).AddHours(8), Origen = OrigenTramoOperador.SUPERVISOR,
                    RegistradoPorUsuarioId = "admin", FechaHoraRegistro = DateTimeOffset.UtcNow, Motivo = "prueba"
                });
            }
            await ctx.SaveChangesAsync();
        }
        var sup = _api.ClienteConSesion("sup-1", DateTimeOffset.UtcNow.AddDays(-4), RolesSistema.Supervisor);
        var admin = _api.ClienteConSesion("admin-1", DateTimeOffset.UtcNow.AddDays(-4), RolesSistema.Administrador);
        Assert.Equal(HttpStatusCode.OK, (await sup.GetAsync("api/detenciones")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("api/detenciones")).StatusCode);
        Assert.False((await sup.GetFromJsonAsync<CierreSesionDto>("api/turnos-produccion/mio/cierre-sesion"))!.Aplica);
        Assert.False((await admin.GetFromJsonAsync<CierreSesionDto>("api/turnos-produccion/mio/cierre-sesion"))!.Aplica);
    }

    [Fact]
    public async Task Refresh_ConservaElInicioDeSesion_YNoReviveLaSesionVencida()
    {
        // Usuario real (login con clave): el token trae iat e inicio_sesion
        string usuarioId;
        using (var scope = _api.Services.CreateScope())
        {
            var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var u = new ApplicationUser
            {
                UserName = "oper.refresh", Email = "oper.refresh@psag.local", NombreCompleto = "Oper Refresh", Activo = true,
                RequiereCambioPassword = false, EmailConfirmed = true, FechaCreacion = DateTimeOffset.UtcNow
            };
            Assert.True((await um.CreateAsync(u, "Prueba123!")).Succeeded);
            Assert.True((await um.AddToRoleAsync(u, RolesSistema.Operario)).Succeeded);
            usuarioId = u.Id;
        }
        var anonimo = _api.CreateClient();
        var login = await (await anonimo.PostAsJsonAsync("api/auth/login", new { usuario = "oper.refresh", password = "Prueba123!" }))
            .Content.ReadFromJsonAsync<LoginResponse>();
        var token = new JwtSecurityTokenHandler().ReadJwtToken(login!.AccessToken);
        var inicio = long.Parse(token.Claims.Single(c => c.Type == CierreSesionTurnoReglas.ClaimInicioSesion).Value);
        Assert.NotNull(token.Claims.SingleOrDefault(c => c.Type == "iat"));

        // Sin turnos: el refresh anda y conserva el inicio de la sesión
        var r1 = await anonimo.PostAsJsonAsync("api/auth/refresh", new { refreshToken = login.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var renovado = (await r1.Content.ReadFromJsonAsync<LoginResponse>())!;
        var token2 = new JwtSecurityTokenHandler().ReadJwtToken(renovado.AccessToken);
        Assert.Equal(inicio, long.Parse(token2.Claims.Single(c => c.Type == CierreSesionTurnoReglas.ClaimInicioSesion).Value));

        // Su turno terminó hace 40 min (límite hace 10) y la sesión es de antes: el refresh no la revive y queda revocado
        using (var ctx = _api.NuevoContexto())
        {
            var turnoId = ctx.Turnos.Select(t => t.TurnoId).First();
            var tp = ctx.TurnoProduccionId(_linea1, turnoId, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)));
            ctx.TurnosProduccionOperadores.Add(new TurnoProduccionOperador
            {
                TurnoProduccionId = tp, OperadorUsuarioId = usuarioId, Desde = DateTimeOffset.UtcNow.AddHours(-8),
                Hasta = DateTimeOffset.UtcNow.AddMinutes(-40), Origen = OrigenTramoOperador.LOGIN,
                RegistradoPorUsuarioId = usuarioId, FechaHoraRegistro = DateTimeOffset.UtcNow
            });
            var u = await ctx.Users.SingleAsync(x => x.Id == usuarioId);
            u.UltimoAcceso = DateTimeOffset.UtcNow.AddHours(-9);
            await ctx.SaveChangesAsync();
        }
        await TurnoTerminado(await anonimo.PostAsJsonAsync("api/auth/refresh", new { refreshToken = renovado.RefreshToken }));
        using (var ctx = _api.NuevoContexto())
            Assert.Null((await ctx.Users.SingleAsync(x => x.Id == usuarioId)).RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonimo.PostAsJsonAsync("api/auth/refresh", new { refreshToken = renovado.RefreshToken })).StatusCode);

        // Login nuevo (después del límite): anda, y el refresh también
        var login2 = await (await anonimo.PostAsJsonAsync("api/auth/login", new { usuario = "oper.refresh", password = "Prueba123!" }))
            .Content.ReadFromJsonAsync<LoginResponse>();
        Assert.Equal(HttpStatusCode.OK, (await anonimo.PostAsJsonAsync("api/auth/refresh", new { refreshToken = login2!.RefreshToken })).StatusCode);
    }
}
