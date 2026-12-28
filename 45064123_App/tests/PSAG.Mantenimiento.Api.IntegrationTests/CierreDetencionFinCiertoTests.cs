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
/// T-1226 (segunda causa): detenciones de cámara que quedan "abiertas" aunque su parada terminó con FIN CIERTO y sin
/// motivo declarado. Ej. de producción: Tango 2, 26/12, parada 05:33 → 05:43 en el T1 (05–13, abierto por el job a las
/// 05:00); la pantalla mostraba 447 min (= hasta las 13:00) y eran 10. Cada test arma un camino por el que la detención
/// puede quedar así y mira lo que se ve después del cierre del T1 (DetencionCamaraReglas.SegundosDetectados, la regla de
/// todas las pantallas). Turnos T1 05–13, T2 13–21, T3 21–05; planta UTC-3; contra SQLite o SQL Server.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class CierreDetencionFinCiertoTests : IDisposable
{
    private const string Admin = "admin-test";
    private const int Umbral = 300;

    private static readonly TimeZoneInfo ZonaPlanta =
        TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");

    private readonly BaseDePrueba _base;
    private readonly MantenimientoDbContext _context;
    private readonly TurnoProduccionService _turnos;
    private readonly ConteoCamaraService _conteo;
    private DateTimeOffset _reloj;
    private readonly Linea _tango2;
    private readonly Camara _camara;

    public CierreDetencionFinCiertoTests()
    {
        _base = BaseDePrueba.Crear();
        _context = _base.Context;

        _tango2 = new Linea { Codigo = "T2", Nombre = "TANGO 2", Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _context.AddRange(_tango2, Turno("T1", "Turno 1", 5, 13, 1), Turno("T2", "Turno 2", 13, 21, 2), Turno("T3", "Turno 3", 21, 5, 3));
        _context.SaveChanges();
        _camara = new Camara
        {
            LineaId = _tango2.LineaId, Codigo = "T2-CAM10", Nombre = "Rebobinadora Tango 2", Cuenta = true,
            Magnitud = MagnitudProduccion.Mangas, MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1,
            DetectaParadas = true, CreaDetenciones = true, UmbralDetencionSegundos = Umbral, Habilitada = true,
            CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
        };
        _context.Add(_camara);
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        _reloj = H(5, 0);
        var unitOfWork = new UnitOfWork(_context);
        _turnos = new TurnoProduccionService(unitOfWork, ZonaPlanta, new TurnosProduccionOpciones(), NullLogger<TurnoProduccionService>.Instance, () => _reloj);
        _conteo = new ConteoCamaraService(unitOfWork, _turnos, ZonaPlanta, NullLogger<ConteoCamaraService>.Instance);
    }

    public void Dispose()
    {
        _context.Dispose();
        _base.Dispose();
    }

    private static Turno Turno(string codigo, string nombre, int desde, int hasta, int orden) => new()
    {
        Codigo = codigo, Nombre = nombre, HoraInicio = new TimeOnly(desde, 0), HoraFin = new TimeOnly(hasta, 0), Orden = orden,
        CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
    };

    /// <summary>Hora de la planta (UTC-3) del 26/12/2026.</summary>
    private static DateTimeOffset H(int hora, int minuto, int segundo = 0) => new(2026, 12, 26, hora, minuto, segundo, TimeSpan.FromHours(-3));

    private static string IdParada(DateTimeOffset inicio) => $"T2-CAM10-{inicio.UtcDateTime:yyyyMMddTHHmmss}Z";

    private static readonly DateTimeOffset Inicio = H(5, 33);
    private static readonly DateTimeOffset Fin = H(5, 43);
    private const int DiezMinutos = 600;
    private const int HastaLas13 = 447 * 60;

    private async Task EnCursoAsync(DateTimeOffset inicio, DateTimeOffset hasta)
    {
        var r = await _conteo.IngestarAsync(new IngestaConteoCamaraRequest
        {
            Camara = _camara.Codigo,
            ParadasEnCurso = [new ParadaEnCursoIngesta { IdentificadorExterno = IdParada(inicio), Inicio = inicio, Hasta = hasta, Tipo = "SIN_MANGAS" }]
        });
        Assert.True(r.IsSuccess, r.ErrorMessage);
    }

    private async Task CerradaAsync(DateTimeOffset inicio, DateTimeOffset fin)
    {
        var r = await _conteo.IngestarAsync(new IngestaConteoCamaraRequest
        {
            Camara = _camara.Codigo,
            Paradas = [new ParadaCamaraIngesta { IdentificadorExterno = IdParada(inicio), Inicio = inicio, Fin = fin, Tipo = "SIN_MANGAS", Carriles = [1] }]
        });
        Assert.True(r.IsSuccess, r.ErrorMessage);
    }

    /// <summary>La cámara sigue mandando datos (el job sólo corta paradas de cámaras vivas).</summary>
    private async Task CamaraVivaAsync(DateTimeOffset ultimoDato)
    {
        var camara = await _context.Camaras.SingleAsync(c => c.CamaraId == _camara.CamaraId);
        camara.UltimoDatoRecibido = ultimoDato;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    /// <summary>El job de turnos (otra instancia del servicio, como en la API: su propio contexto).</summary>
    private async Task JobAsync(DateTimeOffset ahora)
    {
        _reloj = ahora;
        _context.ChangeTracker.Clear();
        var opciones = new DbContextOptionsBuilder<MantenimientoDbContext>();
        _base.ConfigurarOpciones(opciones);
        await using var contexto = new MantenimientoDbContext(opciones.Options);
        var job = new TurnoProduccionService(new UnitOfWork(contexto), ZonaPlanta, new TurnosProduccionOpciones(),
            NullLogger<TurnoProduccionService>.Instance, () => ahora);
        await job.ProcesarAsync(ahora);
    }

    private async Task<List<Detencion>> DetencionesAsync()
    {
        _context.ChangeTracker.Clear();
        return (await _context.Detenciones.IgnoreQueryFilters().Include(d => d.TurnoProduccion).Include(d => d.HistorialEstados).ToListAsync())
            .OrderBy(d => d.FechaHoraParada).ThenBy(d => d.DetencionId).ToList();
    }

    /// <summary>Lo que muestran las pantallas (tablero, pendientes, listado, detalle, análisis, presupuesto vs. real).</summary>
    private static int? Mostrado(Detencion d, DateTimeOffset ahora) => DetencionCamaraReglas.SegundosDetectados(d, d.TurnoProduccion, ahora);

    /// <summary>Paradas de cámara guardadas (CAM_Paradas), con su fin.</summary>
    private async Task<ParadaCamara> ParadaAsync(DateTimeOffset inicio)
    {
        _context.ChangeTracker.Clear();
        return await _context.ParadasCamara.SingleAsync(p => p.IdentificadorExterno == IdParada(inicio));
    }

    /// <summary>T1 abierto por el job a las 05:00 (como en producción) y la detención nacida de la parada en curso.</summary>
    private async Task T1DelJobYDetencionEnCursoAsync()
    {
        await JobAsync(H(5, 0, 20));
        var t1 = await _context.TurnosProduccion.SingleAsync(t => t.LineaId == _tango2.LineaId && t.Estado == EstadoTurnoProduccion.ABIERTO);
        Assert.Equal((EstadoTurnoProduccion.ABIERTO, OrigenAperturaTurno.SISTEMA), (t1.Estado, t1.OrigenApertura));
        _context.ChangeTracker.Clear();

        _reloj = H(5, 38, 30);
        await EnCursoAsync(Inicio, H(5, 38, 10));                           // llegó al umbral (5 min): nace la detención
        var d = Assert.Single(await DetencionesAsync());
        Assert.Null(d.FechaHoraArranqueDetectada);
    }

    // ===================== 1. El camino normal: la cerrada llega a tiempo =====================

    [Fact]
    public async Task Tango2_26Dic_T1DelJob_LaCerradaLlegaATiempo_Son10Min_No447()
    {
        await T1DelJobYDetencionEnCursoAsync();
        _reloj = H(5, 44);
        await CerradaAsync(Inicio, Fin);
        await CamaraVivaAsync(H(12, 59));
        await JobAsync(H(13, 0, 20));                                      // cierra el T1 a la hora

        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(Fin, d.FechaHoraArranqueDetectada);
        Assert.Equal(DiezMinutos, Mostrado(d, H(13, 30)));
    }

    // ===================== 2. La cerrada no supera el umbral (cambió el umbral entre la en curso y la cerrada) =====================

    [Fact]
    public async Task LaCerradaNoSuperaElUmbral_PeroLaDetencionYaExistia_IgualSeCierra()
    {
        await T1DelJobYDetencionEnCursoAsync();
        // Alguien sube el umbral en Maestros → Cámaras (15 min) mientras la máquina seguía parada.
        var camara = await _context.Camaras.SingleAsync(c => c.CamaraId == _camara.CamaraId);
        camara.UmbralDetencionSegundos = 900;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        _reloj = H(5, 44);
        await CerradaAsync(Inicio, Fin);                                   // 10 min < 15: antes no entraba a CrearDetencionesAsync
        Assert.False((await ParadaAsync(Inicio)).SuperaUmbral);
        await CamaraVivaAsync(H(12, 59));
        await JobAsync(H(13, 0, 20));

        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(Fin, d.FechaHoraArranqueDetectada);                   // antes: null
        Assert.Equal(DiezMinutos, Mostrado(d, H(13, 30)));                 // antes: 447 min
    }

    // ===================== 3. La parada quedó en CAM_Paradas pero la detención no se tocó (lote cortado a mitad) =====================

    [Fact]
    public async Task ParadaGuardadaSinCerrarLaDetencion_AlCerrarElTurno_SeCierraConElFinDeLaParada()
    {
        await T1DelJobYDetencionEnCursoAsync();
        // La ingesta guarda las paradas (SaveChangesAsync) ANTES de CrearDetencionesAsync, sin transacción común: si el paso
        // de las detenciones falla y el lote no se vuelve a procesar bien (409/400 → "rechazados" en el servicio), queda así.
        _context.ParadasCamara.Add(new ParadaCamara
        {
            CamaraId = _camara.CamaraId, TurnoProduccionId = (await DetencionesAsync())[0].TurnoProduccionId,
            FechaHoraInicio = Inicio, FechaHoraFin = Fin, DuracionSegundos = 600, Tipo = TipoParadaCamara.SIN_MANGAS, Carriles = "1",
            IdentificadorExterno = IdParada(Inicio), UmbralSegundos = Umbral, SuperaUmbral = true, FechaHoraCreacion = H(5, 44)
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await CamaraVivaAsync(H(12, 59));
        await JobAsync(H(13, 0, 20));                                      // el cierre del T1 la salteaba ("ya terminó")

        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(Fin, d.FechaHoraArranqueDetectada);                   // antes: null
        Assert.Equal(DiezMinutos, Mostrado(d, H(13, 30)));                 // antes: 447 min (hasta el FinReal del T1)
    }

    // ===================== 4. La cerrada llega DESPUÉS de que el job cortó la detención en el cambio de turno =====================

    [Fact]
    public async Task LaCerradaLlegaDespuesDelCorteDelTurno_ElArranqueVaALaParteQueLoContiene_No447()
    {
        await T1DelJobYDetencionEnCursoAsync();
        await CamaraVivaAsync(H(12, 59));
        await JobAsync(H(13, 0, 20));                                      // sin la cerrada: la corta a las 13:00 y sigue en el T2

        var partes = await DetencionesAsync();
        Assert.Equal(2, partes.Count);
        Assert.Equal(H(13, 0), partes[0].FechaHoraArranqueDetectada);

        _reloj = H(13, 5);
        await CerradaAsync(Inicio, Fin);                                   // llega tarde (lote atrasado o reenviado)

        partes = await DetencionesAsync();
        Assert.Equal(2, partes.Count);                                     // nada se borra
        Assert.Equal(Fin, partes[0].FechaHoraArranqueDetectada);           // antes: quedaba 13:00 → 447 min
        Assert.Equal(DiezMinutos, Mostrado(partes[0], H(13, 30)));
        Assert.Equal(0, Mostrado(partes[1], H(13, 30)));                   // la parte del T2 no corresponde: 0
        Assert.Contains(partes[1].HistorialEstados, h => h.Observacion?.Contains("no corresponde") == true);

        // Idempotente: un reenvío no cambia nada.
        await CerradaAsync(Inicio, Fin);
        var otra = await DetencionesAsync();
        Assert.Equal(Fin, otra[0].FechaHoraArranqueDetectada);
        Assert.Single(otra[1].HistorialEstados, h => h.Observacion?.Contains("no corresponde") == true);
    }

    // ===================== 5. El control del job: también fin cierto, y la cadena cortada =====================

    private static readonly ControlDetencionesCamaraOpciones Control = new() { HorasAtras = 24, MinutosSinActualizar = 15 };

    private async Task ParadaGuardadaAsync(DateTimeOffset llegada)
    {
        _context.ParadasCamara.Add(new ParadaCamara
        {
            CamaraId = _camara.CamaraId, FechaHoraInicio = Inicio, FechaHoraFin = Fin, DuracionSegundos = 600, Tipo = TipoParadaCamara.SIN_MANGAS,
            Carriles = "1", IdentificadorExterno = IdParada(Inicio), UmbralSegundos = Umbral, SuperaUmbral = true, FechaHoraCreacion = llegada
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Control_CierraLaAbiertaConParadaDeFinCierto_SinMarcarlaDudosa()
    {
        await T1DelJobYDetencionEnCursoAsync();
        await ParadaGuardadaAsync(llegada: H(5, 44));

        _reloj = H(5, 50);
        var r = await _conteo.ControlarDetencionesAbiertasAsync(_reloj, Control, desdeLlegada: H(5, 0));
        Assert.Equal((1, 0), (r.Cerradas, r.Dudosas));
        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(Fin, d.FechaHoraArranqueDetectada);
        Assert.DoesNotContain(d.HistorialEstados, h => h.Observacion?.Contains("DUDOSO") == true);
    }

    [Fact]
    public async Task Control_LaCadenaCortadaConParadaQueTerminoAntesDelCorte_CierraLaPrimeraParte()
    {
        await T1DelJobYDetencionEnCursoAsync();
        await CamaraVivaAsync(H(12, 59));
        await JobAsync(H(13, 0, 20));
        await ParadaGuardadaAsync(llegada: H(13, 5));                      // la cerrada quedó en CAM_Paradas sin pasar por la detención

        _reloj = H(13, 10);
        var r = await _conteo.ControlarDetencionesAbiertasAsync(_reloj, Control, desdeLlegada: H(5, 0));
        Assert.Equal(1, r.Cerradas);
        var partes = await DetencionesAsync();
        Assert.Equal(Fin, partes[0].FechaHoraArranqueDetectada);
        Assert.Equal(DiezMinutos, Mostrado(partes[0], H(13, 30)));
        Assert.Equal(0, Mostrado(partes[1], H(13, 30)));
    }
}
