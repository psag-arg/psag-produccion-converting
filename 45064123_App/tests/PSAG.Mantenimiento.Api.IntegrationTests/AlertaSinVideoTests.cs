using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;
using PSAG.Mantenimiento.Infrastructure.Data;
using PSAG.Mantenimiento.Infrastructure.Repositories;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1253 alertas · Caso Tango 1, T1-CAM28 (sintético): la SIN_VIDEO del 24/12 12:30:57 quedó ABIERTA (el servicio se reinició con
/// ella abierta y nunca mandó el cierre) y el tablero del 29/12 seguía diciendo "pérdida de conexión". La API la cierra sola cuando
/// llegan minutos con video, con fin = el primer minuto con video posterior (no "ahora"), con histéresis para video inestable, sin
/// duplicar ni reabrir; SIN_DATOS / SIN_CONFIGURACION siguen igual. SQLite y SQL Server.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class AlertaSinVideoTests : IDisposable
{
    private const string Admin = "admin-t1253-al";
    private const string Codigo = "T1-CAM28";

    private static readonly TimeZoneInfo ZonaPlanta =
        TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");

    private readonly BaseDePrueba _base;
    private readonly MantenimientoDbContext _context;
    private readonly ConteoCamaraService _conteo;
    private readonly TableroService _tablero;
    private readonly TurnoProduccionService _turnos;
    private readonly Linea _tango1;
    private readonly Camara _camara;
    private DateTimeOffset _reloj = H(29, 10, 0);

    public AlertaSinVideoTests()
    {
        _base = BaseDePrueba.Crear();
        _context = _base.Context;
        _tango1 = new Linea { Codigo = "T1", Nombre = "Tango 1", Orden = 2, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _context.AddRange(_tango1, Turno("T1", 5, 13, 1), Turno("T2", 13, 21, 2), Turno("T3", 21, 5, 3));
        _context.SaveChanges();
        _camara = new Camara
        {
            LineaId = _tango1.LineaId, Codigo = Codigo, Nombre = "Cámara 28 Tango 1", Cuenta = true, Magnitud = MagnitudProduccion.Mangas,
            MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1, CuentaProduccionOficial = true, DetectaParadas = true,
            Habilitada = true, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
        };
        _context.Add(_camara);
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
        var unitOfWork = new UnitOfWork(_context);
        _turnos = new TurnoProduccionService(unitOfWork, ZonaPlanta, new TurnosProduccionOpciones(), NullLogger<TurnoProduccionService>.Instance, () => _reloj);
        _conteo = new ConteoCamaraService(unitOfWork, _turnos, ZonaPlanta, NullLogger<ConteoCamaraService>.Instance);
        _tablero = new TableroService(unitOfWork, new IndicadoresService(unitOfWork, ZonaPlanta, () => _reloj), ZonaPlanta, () => _reloj);
    }

    public void Dispose()
    {
        _context.Dispose();
        _base.Dispose();
    }

    private static Turno Turno(string codigo, int desde, int hasta, int orden) => new()
    {
        Codigo = codigo, Nombre = "Turno " + codigo, HoraInicio = new TimeOnly(desde, 0), HoraFin = new TimeOnly(hasta, 0), Orden = orden,
        CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
    };

    private static DateTimeOffset H(int dia, int hora, int minuto, int segundo = 0) => new(2026, 12, dia, hora, minuto, segundo, TimeSpan.FromHours(-3));

    private static readonly DateTimeOffset InicioCorte = H(24, 12, 30, 57);

    private static AlertaCamaraIngesta Apertura(DateTimeOffset inicio) => new() { Tipo = "SIN_VIDEO", Inicio = inicio, Detalle = "No llega video del grabador (pérdida de conexión de cámara)." };

    private static MinutoCamaraIngesta Min(DateTimeOffset m, int sinSenal) => new()
    {
        Minuto = m, Carril = 1, Rollos = sinSenal >= 60 ? 0 : 20, SegundosMarcha = 60 - sinSenal, SegundosSinSenal = sinSenal,
        Estado = sinSenal > 30 ? "SIN_SENAL" : "MARCHA"
    };

    private async Task<IngestaConteoCamaraRespuesta> IngestarAsync(List<MinutoCamaraIngesta>? minutos = null, List<AlertaCamaraIngesta>? alertas = null)
    {
        var r = await _conteo.IngestarAsync(new IngestaConteoCamaraRequest { PuntoControl = Codigo, Minutos = minutos ?? [], Alertas = alertas ?? [] });
        Assert.True(r.IsSuccess, r.ErrorMessage);
        _context.ChangeTracker.Clear();
        return r.Value!;
    }

    private Task<List<AlertaCamara>> AlertasAsync() => _context.AlertasCamara.AsNoTracking().OrderBy(a => a.AlertaCamaraId).ToListAsync();

    /// <summary>Lo que pasó: el 24/12 se abre la alerta, se corta 12:31–12:40 y vuelve el video a las 12:41 (minutos guardados).</summary>
    private async Task Corte2412Async()
    {
        await IngestarAsync(alertas: [Apertura(InicioCorte)]);
        var minutos = new List<MinutoCamaraIngesta> { Min(H(24, 12, 30), 3) };
        for (var m = H(24, 12, 31); m < H(24, 12, 41); m = m.AddMinutes(1)) minutos.Add(Min(m, 60));
        // Estos minutos llegaron sin cerrar la alerta (el servicio se había reiniciado): se cargan "como antes del arreglo".
        foreach (var m in minutos.Concat([Min(H(24, 12, 41), 0), Min(H(24, 12, 42), 0), Min(H(24, 12, 43), 0)]))
            _context.ConteosCamaraMinuto.Add(new ConteoCamaraMinuto
            {
                Minuto = m.Minuto, CamaraId = _camara.CamaraId, Carril = 1, Cantidad = m.Rollos ?? 0, SegundosMarcha = (short)m.SegundosMarcha,
                SegundosSinSenal = (short)m.SegundosSinSenal, Estado = Enum.Parse<EstadoCarrilCamara>(m.Estado), FechaHoraCreacion = m.Minuto
            });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        Assert.Null(Assert.Single(await AlertasAsync()).FechaHoraFin);    // huérfana: abierta
    }

    [Fact]
    public async Task CasoT1Cam28_AlertaViejaAbierta_SeCierraConElPrimerLoteConVideo_ConElFinCorrecto()
    {
        await Corte2412Async();

        var r = await IngestarAsync([Min(H(29, 9, 58), 0), Min(H(29, 9, 59), 0)]);   // primer lote después de instalar

        Assert.Equal(1, r.AlertasCerradas);
        var a = Assert.Single(await AlertasAsync());                                     // sin duplicados
        Assert.Equal(H(24, 12, 41), a.FechaHoraFin);                                       // cuando volvió el video, no "ahora"
        Assert.Equal(InicioCorte, a.FechaHoraInicio);
        Assert.Contains("Cerrada por la API", a.Detalle);

        // Idempotente: otro lote no la toca; el cierre o la apertura que mande el servicio después no la reabren ni duplican.
        await IngestarAsync([Min(H(29, 10, 0), 0)]);
        await IngestarAsync(alertas: [new AlertaCamaraIngesta { Tipo = "SIN_VIDEO", Inicio = InicioCorte, Fin = H(29, 10, 1), Detalle = "Volvió el video." }]);
        await IngestarAsync(alertas: [Apertura(InicioCorte)]);
        var otra = Assert.Single(await AlertasAsync());
        Assert.Equal(H(24, 12, 41), otra.FechaHoraFin);
    }

    [Fact]
    public async Task VideoInestable_MinutosSueltos_NoLaCierran_DosSeguidosSi()
    {
        await IngestarAsync(alertas: [Apertura(H(29, 9, 0, 30))]);

        await IngestarAsync([Min(H(29, 9, 1), 60), Min(H(29, 9, 2), 0), Min(H(29, 9, 3), 60), Min(H(29, 9, 4), 0), Min(H(29, 9, 5), 55)]);
        Assert.Null(Assert.Single(await AlertasAsync()).FechaHoraFin);

        await IngestarAsync([Min(H(29, 9, 6), 0)]);
        Assert.Null(Assert.Single(await AlertasAsync()).FechaHoraFin);                   // uno solo todavía no

        await IngestarAsync([Min(H(29, 9, 7), 0)]);
        Assert.Equal(H(29, 9, 6), Assert.Single(await AlertasAsync()).FechaHoraFin);      // fin = el primero de los dos
    }

    [Fact]
    public async Task LotesSinVideo_NoCierranNada()
    {
        await IngestarAsync(alertas: [Apertura(H(29, 9, 0, 30))]);
        await IngestarAsync([Min(H(29, 9, 1), 60), Min(H(29, 9, 2), 60)]);
        Assert.Null(Assert.Single(await AlertasAsync()).FechaHoraFin);
    }

    [Fact]
    public async Task SinDatosYSinConfiguracion_SiguenCerrandoseConElPrimerMinuto()
    {
        await IngestarAsync(alertas: [new AlertaCamaraIngesta { Tipo = "SIN_CONFIGURACION", Inicio = H(29, 8, 0) }]);
        await IngestarAsync([Min(H(29, 9, 1), 60)]);                                       // un minuto (aunque sea sin señal) es un dato
        var a = Assert.Single(await AlertasAsync());
        Assert.NotNull(a.FechaHoraFin);
        Assert.Equal(TipoAlertaCamara.SIN_CONFIGURACION, a.Tipo);
    }

    [Fact]
    public async Task Tablero_CartelConFechaDelCorteViejo_YSeVaAlCerrarse()
    {
        await Corte2412Async();
        _reloj = H(29, 10, 0);
        var turno = (await _turnos.AsegurarTurnoAsync(_tango1.LineaId, H(29, 9, 0)))!.TurnoProduccionId;
        _context.ChangeTracker.Clear();

        var antes = (await _tablero.ObtenerAsync(turno, soloLectura: true)).Value!;
        var cartel = Assert.Single(antes.Camara.Alertas);
        Assert.Equal("SIN_VIDEO", cartel.Tipo);
        Assert.Equal(InicioCorte, cartel.FechaHoraInicio);                                // la Web dice "desde el 24/12 12:30"

        await IngestarAsync([Min(H(29, 9, 58), 0), Min(H(29, 9, 59), 0)]);
        _context.ChangeTracker.Clear();
        Assert.Empty((await _tablero.ObtenerAsync(turno, soloLectura: true)).Value!.Camara.Alertas);
    }
}
