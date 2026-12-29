using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Api.Controllers;
using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Infrastructure.Repositories;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-610: ingesta del servicio de conteo por cámara (idempotente, todo o nada), cruce de las paradas con
/// detenciones y producción por hora. Reusa la base de calidad; la cámara es la de CAM_Camaras (T-798 etapa 4).
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class ConteoCamaraServiceTests : CalidadTestBase
{
    private readonly ConteoCamaraService _conteo;
    private readonly DateTimeOffset _dia;     // 10:00 de planta hace 2 días (turno mañana)

    public ConteoCamaraServiceTests()
    {
        _conteo = new ConteoCamaraService(new UnitOfWork(Context), NuevoTurnosProduccion(new UnitOfWork(Context)), ZonaPlanta, NullLogger<ConteoCamaraService>.Instance);
        var hoy = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ZonaPlanta).Date;
        _dia = new DateTimeOffset(hoy.AddDays(-2).AddHours(10), TimeSpan.FromHours(-3));
    }

    private static MinutoCamaraIngesta Minuto(DateTimeOffset m, int carril, decimal rollos = 166.8m, int marcha = 60, int parada = 0) => new()
    {
        Minuto = m, Carril = carril, Rollos = rollos, SegundosMarcha = marcha, SegundosParada = parada,
        SegundosAcumulacion = 0, SegundosSinSenal = 60 - marcha - parada,
        Estado = marcha >= parada ? "MARCHA" : "PARADA"
    };

    private ParadaCamaraIngesta Parada(DateTimeOffset inicio, int segundos, string tipo = "PARADA") => new()
    {
        IdentificadorExterno = $"TEST-CAM-T2-{inicio.UtcDateTime:yyyyMMddTHHmmss}Z",
        Inicio = inicio,
        Fin = inicio.AddSeconds(segundos),
        Tipo = tipo,
        Carriles = [4, 1, 2, 3, 2]
    };

    private IngestaConteoCamaraRequest Lote(params object[] items) => new()
    {
        PuntoControl = "test-cam-t2",
        Minutos = items.OfType<MinutoCamaraIngesta>().ToList(),
        Paradas = items.OfType<ParadaCamaraIngesta>().ToList()
    };

    [Fact]
    public async Task Ingesta_GuardaConLineaYTurno_YUnReenvioNoDuplica()
    {
        var lote = Lote(Minuto(_dia, 1), Minuto(_dia, 2), Minuto(_dia.AddMinutes(1), 1, 80, marcha: 30, parada: 30), Parada(_dia.AddMinutes(1).AddSeconds(30), 90));

        var primero = await _conteo.IngestarAsync(lote);
        var segundo = await _conteo.IngestarAsync(lote);

        Assert.True(primero.IsSuccess, primero.ErrorMessage);
        Assert.Equal(3, primero.Value!.MinutosNuevos);
        Assert.Equal(1, primero.Value.ParadasNuevas);
        Assert.Equal(0, segundo.Value!.MinutosNuevos);
        Assert.Equal(3, segundo.Value.MinutosDuplicados);
        Assert.Equal(1, segundo.Value.ParadasDuplicadas);

        Context.ChangeTracker.Clear();
        var minutos = await Context.ConteosCamaraMinuto.ToListAsync();
        Assert.Equal(3, minutos.Count);
        var fecha = DateOnly.FromDateTime(_dia.DateTime);
        var turno = await Context.TurnosProduccion.SingleAsync(t => t.FechaProduccion == fecha);
        Assert.Equal((Tango2.LineaId, TurnoManana.TurnoId, DateOnly.FromDateTime(_dia.DateTime)), (turno.LineaId, turno.TurnoId, turno.FechaProduccion));
        Assert.All(minutos, m =>
        {
            Assert.Equal(CamTango.CamaraId, m.CamaraId);
            Assert.Equal(turno.TurnoProduccionId, m.TurnoProduccionId);
        });
        var parada = await Context.ParadasCamara.SingleAsync();
        Assert.Equal("1,2,3,4", parada.Carriles);
        Assert.Equal(90, parada.DuracionSegundos);
        Assert.Equal(TipoParadaCamara.PARADA, parada.Tipo);
        Assert.Equal(turno.TurnoProduccionId, parada.TurnoProduccionId);
    }

    /// <summary>
    /// T-1218 (prod: T3-CAM28 → T3-CAM29). Un lote del servicio en el formato de disco (pendientes\lote-*.json) con el código
    /// viejo vuelve 400 después de renombrar. Reinyectado con "camara" = código nuevo entra, y lo que ya había entrado antes
    /// de renombrar (o un segundo reenvío) no se duplica: la ingesta es idempotente por cámara + minuto + carril.
    /// </summary>
    [Fact]
    public async Task Renombrar_LoteConCodigoViejo_SeRechaza_YReinyectadoConElNuevoEntraSinDuplicar()
    {
        string Archivo(string camara) => $$"""
            {"camara":"{{camara}}","minutos":[
              {"minuto":"{{_dia:yyyy-MM-ddTHH:mm:ss}}-03:00","carril":1,"cantidad":12,"segundosMarcha":60,"segundosParada":0,"segundosAcumulacion":0,"segundosSinSenal":0,"estado":"MARCHA"},
              {"minuto":"{{_dia.AddMinutes(1):yyyy-MM-ddTHH:mm:ss}}-03:00","carril":1,"cantidad":11,"segundosMarcha":58,"segundosParada":2,"segundosAcumulacion":0,"segundosSinSenal":0,"estado":"MARCHA"}],
             "paradas":[],"paradasEnCurso":[],"alertas":[]}
            """;
        static IngestaConteoCamaraRequest Leer(string json) =>
            System.Text.Json.JsonSerializer.Deserialize<IngestaConteoCamaraRequest>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;

        // El primer minuto entró antes de renombrar.
        Assert.True((await _conteo.IngestarAsync(Lote(Minuto(_dia, 1, 12)))).IsSuccess);
        var camara = await Context.Camaras.SingleAsync(c => c.CamaraId == CamTango.CamaraId);
        camara.Codigo = "TEST-CAM-T2B";
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var viejo = await _conteo.IngestarAsync(Leer(Archivo("TEST-CAM-T2")));
        Assert.True(viejo.IsFailure);
        Assert.Contains("No existe la cámara TEST-CAM-T2", viejo.ErrorMessage);

        var reinyectado = await _conteo.IngestarAsync(Leer(Archivo("TEST-CAM-T2B")));
        Assert.True(reinyectado.IsSuccess, reinyectado.ErrorMessage);
        Assert.Equal((1, 1), (reinyectado.Value!.MinutosNuevos, reinyectado.Value.MinutosDuplicados));
        var otraVez = await _conteo.IngestarAsync(Leer(Archivo("TEST-CAM-T2B")));
        Assert.Equal((0, 2), (otraVez.Value!.MinutosNuevos, otraVez.Value.MinutosDuplicados));

        Context.ChangeTracker.Clear();
        Assert.Equal([12m, 11m], await Context.ConteosCamaraMinuto.Where(m => m.CamaraId == CamTango.CamaraId)
            .OrderBy(m => m.Minuto).Select(m => m.Cantidad).ToListAsync());
    }

    [Fact]
    public async Task Ingesta_CamaraInexistente_Falla()
    {
        var lote = Lote(Minuto(_dia, 1));
        lote.PuntoControl = "NO-EXISTE";

        var r = await _conteo.IngestarAsync(lote);

        Assert.True(r.IsFailure);
        Assert.Contains("Maestros", r.ErrorMessage);
    }

    [Fact]
    public async Task Ingesta_UnMinutoInvalido_NoGuardaNadaDelLote()
    {
        var malo = Minuto(_dia.AddMinutes(1), 2);
        malo.SegundosSinSenal = 5;   // suma 65

        var r = await _conteo.IngestarAsync(Lote(Minuto(_dia, 1), malo, Parada(_dia, 60)));

        Assert.True(r.IsFailure);
        Assert.Contains("sumar 60", r.ErrorMessage);
        Assert.Equal(0, await Context.ConteosCamaraMinuto.CountAsync());
        Assert.Equal(0, await Context.ParadasCamara.CountAsync());
    }

    [Theory]
    [InlineData("OTRO", 60)]
    [InlineData("PARADA", 0)]
    public async Task Ingesta_ParadaInvalida_Falla(string tipo, int segundos)
    {
        var r = await _conteo.IngestarAsync(Lote(Parada(_dia, segundos, tipo)));
        Assert.True(r.IsFailure);
    }

    [Fact]
    public async Task Ingesta_FechaFutura_Falla()
    {
        var futuro = AMinuto(DateTimeOffset.UtcNow.AddHours(2));
        var r = await _conteo.IngestarAsync(Lote(Minuto(futuro, 1)));
        Assert.True(r.IsFailure);
    }

    [Fact]
    public async Task Paradas_SeCruzanConDetenciones()
    {
        // A: 10:00-10:05 sin nada. B: 11:00-11:10 con detención con horario 11:08-11:20. C: 12:00-12:02 con detención sin horario del mismo día y turno.
        // Otra línea (Futura) con horario a las 10:00: no cuenta para la Tango.
        await _conteo.IngestarAsync(Lote(Parada(_dia, 300), Parada(_dia.AddHours(1), 600), Parada(_dia.AddHours(2), 120)));
        var diaPlanta = DateOnly.FromDateTime(_dia.DateTime);
        Context.AddRange(
            NuevaDetencion("DET-T610-000001", Tango2.LineaId, diaPlanta, _dia.AddHours(1).AddMinutes(8), 12),
            NuevaDetencion("DET-T610-000002", Tango2.LineaId, diaPlanta, null, 5),
            NuevaDetencion("DET-T610-000003", Futura2.LineaId, diaPlanta, _dia, 5));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var todas = await _conteo.ObtenerParadasAsync(new ParadasCamaraFiltroRequest { FechaDesde = diaPlanta, FechaHasta = diaPlanta });
        var sin = await _conteo.ObtenerParadasAsync(new ParadasCamaraFiltroRequest { FechaDesde = diaPlanta, FechaHasta = diaPlanta, SoloSinDetencion = true });

        Assert.True(todas.IsSuccess, todas.ErrorMessage);
        var items = todas.Value!.Items.OrderBy(i => i.FechaHoraInicio).ToList();
        Assert.Equal(3, items.Count);
        // Con detención con horario gana sobre la posible; la sin horario del día queda como POSIBLE para A y C.
        Assert.Equal("POSIBLE", items[0].Cruce);
        Assert.Equal("CON_DETENCION", items[1].Cruce);
        Assert.Equal(["DET-T610-000001"], items[1].CodigosDetencion);
        Assert.Equal("POSIBLE", items[2].Cruce);
        Assert.Equal(TimeSpan.FromHours(-3), items[0].FechaHoraInicio.Offset);

        // Sin la detención sin horario, A y C quedan sin detención.
        Assert.Equal(0, sin.Value!.Total);
        var detencionSinHora = await Context.Detenciones.SingleAsync(d => d.Codigo == "DET-T610-000002");
        detencionSinHora.Eliminada = true;
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var sin2 = await _conteo.ObtenerParadasAsync(new ParadasCamaraFiltroRequest { FechaDesde = diaPlanta, FechaHasta = diaPlanta, SoloSinDetencion = true });
        Assert.Equal(2, sin2.Value!.Total);
        Assert.Equal(7, sin2.Value.MinutosSinDetencion);
        Assert.All(sin2.Value.Items, i => Assert.Equal("SIN_DETENCION", i.Cruce));
    }

    [Fact]
    public async Task Paradas_RangoInvalido_Falla()
    {
        var r = await _conteo.ObtenerParadasAsync(new ParadasCamaraFiltroRequest { FechaDesde = new DateOnly(2026, 10, 10), FechaHasta = new DateOnly(2026, 10, 1) });
        Assert.True(r.IsFailure);
    }

    [Fact]
    public async Task Produccion_SumaPorHoraYCarril()
    {
        await _conteo.IngestarAsync(Lote(
            Minuto(_dia, 1, 160), Minuto(_dia, 2, 170), Minuto(_dia.AddMinutes(59), 1, 100, marcha: 40, parada: 20),
            Minuto(_dia.AddHours(1), 1, 150)));

        var r = await _conteo.ObtenerProduccionAsync(DateOnly.FromDateTime(_dia.DateTime), Tango2.LineaId);

        Assert.True(r.IsSuccess);
        var cam = Assert.Single(r.Value!.Camaras);
        Assert.Equal("TEST-CAM-T2", cam.Codigo);
        Assert.Equal(580, cam.Total);
        Assert.Equal([1, 2], cam.Carriles);
        Assert.Equal("rollos", cam.Unidad);
        Assert.Equal(2, cam.Horas.Count);
        Assert.Equal(260, cam.Horas[0].CantidadPorCarril[1]);
        Assert.Equal(170, cam.Horas[0].CantidadPorCarril[2]);
        Assert.Equal(_dia, cam.Horas[0].Hora);
        Assert.Equal(3, cam.Horas[0].MinutosCarrilMarcha);
    }

    [Fact]
    public void Ingesta_UsaLaClaveDeServicioYNoLaSesion()
    {
        var tipo = typeof(ConteoCamaraIngestaController);
        Assert.NotNull(tipo.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.NotNull(tipo.GetCustomAttribute<ClaveIngestaCalidadAttribute>());
        Assert.NotNull(typeof(ConteoCamaraController).GetCustomAttribute<AuthorizeAttribute>());
        Assert.DoesNotContain(typeof(ConteoCamaraController).GetMethods(), m => m.GetCustomAttribute<Microsoft.AspNetCore.Mvc.HttpDeleteAttribute>() != null);
    }

    private static DateTimeOffset AMinuto(DateTimeOffset t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, t.Offset);

    private Detencion NuevaDetencion(string codigo, int lineaId, DateOnly fecha, DateTimeOffset? parada, int minutos) => new()
    {
        Codigo = codigo,
        LineaId = lineaId,
        TurnoProduccionId = Context.TurnoProduccionId(lineaId, TurnoManana.TurnoId, fecha),
        FechaHoraParada = parada,
        OrigenTiempo = parada.HasValue ? OrigenTiempo.CALCULADO : OrigenTiempo.DECLARADO,
        MinutosDeclarados = minutos,
        MinutosEfectivos = minutos,
        Descripcion = "Detención de prueba",
        EstadoActual = EstadoDetencion.REGISTRADA,
        CreadoPorUsuarioId = Admin,
        ModificadoPorUsuarioId = Admin
    };
}
