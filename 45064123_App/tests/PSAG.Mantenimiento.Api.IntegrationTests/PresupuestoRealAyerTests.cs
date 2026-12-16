using System.Net;
using System.Net.Http.Json;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1143 · N6a: GET api/indicadores/produccion sin fechas = AYER en hora de planta (la API decide, no el navegador), y
/// trae T1, T2 y T3 de esa fecha de producción (el T3 es el que empieza ese día a las 21:00). Con fechas, las que vengan.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class PresupuestoRealAyerTests : IDisposable
{
    private readonly BaseDePrueba _base;
    private readonly ApiDePrueba _api;

    public PresupuestoRealAyerTests()
    {
        _base = BaseDePrueba.Crear();
        _api = new ApiDePrueba(_base);
        _ = _api.Server;
    }

    public void Dispose()
    {
        _api.Dispose();
        _base.Dispose();
    }

    [Fact]
    public async Task SinFechas_EsAyerEnHoraDePlanta_ConT1T2YT3()
    {
        var zona = TimeZoneInfo.FindSystemTimeZoneById("America/Argentina/Buenos_Aires");
        var ayer = HoraPlanta.Ayer(zona);
        int linea;
        long[] esperados;
        using (var ctx = _api.NuevoContexto())
        {
            linea = ctx.Lineas.OrderBy(l => l.Orden).Select(l => l.LineaId).First();
            var turnos = ctx.Turnos.Where(t => t.Codigo == "T1" || t.Codigo == "T2" || t.Codigo == "T3").OrderBy(t => t.Codigo).ToList();
            Assert.Equal(3, turnos.Count);
            esperados = turnos.Select(t => ctx.TurnoProduccionId(linea, t.TurnoId, ayer)).ToArray();
            // Otros días: no entran (el T3 de anteayer termina ayer a las 05:00; el T1 de hoy).
            ctx.TurnoProduccionId(linea, turnos[2].TurnoId, ayer.AddDays(-1));
            ctx.TurnoProduccionId(linea, turnos[0].TurnoId, ayer.AddDays(1));
        }

        var admin = _api.Cliente("admin-n6a", RolesSistema.Administrador);
        var r = await admin.GetAsync($"api/indicadores/produccion?agrupar=turno&lineaId={linea}");
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        var dto = (await r.Content.ReadFromJsonAsync<PresupuestoRealDto>())!;
        Assert.Equal((ayer, ayer), (dto.Desde, dto.Hasta));
        Assert.Equal(esperados.OrderBy(x => x), dto.Filas.Select(f => f.TurnoProduccionId!.Value).OrderBy(x => x));
        Assert.Equal(["T1", "T2", "T3"], dto.Filas.Select(f => f.TurnoCodigo).OrderBy(c => c));

        // Con fechas: las que vengan (editable); con una sola, ese día.
        var dos = (await admin.GetFromJsonAsync<PresupuestoRealDto>($"api/indicadores/produccion?agrupar=turno&lineaId={linea}&desde={ayer.AddDays(-1):yyyy-MM-dd}&hasta={ayer:yyyy-MM-dd}"))!;
        Assert.Equal(4, dos.Filas.Count);
        var uno = (await admin.GetFromJsonAsync<PresupuestoRealDto>($"api/indicadores/produccion?agrupar=turno&lineaId={linea}&desde={ayer.AddDays(1):yyyy-MM-dd}"))!;
        Assert.Equal((ayer.AddDays(1), ayer.AddDays(1)), (uno.Desde, uno.Hasta));
    }
}
