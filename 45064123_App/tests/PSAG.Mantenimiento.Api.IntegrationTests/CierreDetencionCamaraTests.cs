using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;
using PSAG.Mantenimiento.Application.DTOs.Detenciones;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;
using PSAG.Mantenimiento.Infrastructure.Data;
using PSAG.Mantenimiento.Infrastructure.Repositories;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1226 (hija de T-772): la cámara cerraba bien la parada (CAM_Paradas con fin) pero la detención que nació de ella
/// quedaba sin arranque detectado y "seguía parada" hasta el fin del turno (DET-20261222-000017, Tango 2: parada
/// 14:49 → 15:08:37, 19 min, mostraba 371 min hasta las 21:00). Causas: con fin incierto la API mandaba arranque null
/// (H1) y una detención ya declarada no se cerraba nunca. Más el control (job) que cierra las que hayan quedado.
/// Turno T2 13–21, planta UTC-3, contra SQLite o SQL Server.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class CierreDetencionCamaraTests : IDisposable
{
    private const string Admin = "admin-test";
    private const string Oper1 = "oper-1";

    private static readonly TimeZoneInfo ZonaPlanta =
        TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");

    private readonly BaseDePrueba _base;
    private readonly MantenimientoDbContext _context;
    private readonly TurnoProduccionService _turnos;
    private readonly ConteoCamaraService _conteo;
    private readonly DeclaracionDetencionService _declaracion;
    private DateTimeOffset _reloj;
    private readonly Linea _tango2;
    private readonly Camara _camara;

    public CierreDetencionCamaraTests()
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
            DetectaParadas = true, CreaDetenciones = true, UmbralDetencionSegundos = 300, Habilitada = true,
            CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
        };
        _context.AddRange(_camara,
            new OperadorLinea { UsuarioId = Oper1, LineaId = _tango2.LineaId, FechaAsignacion = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), AsignadoPorUsuarioId = Admin });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        _reloj = H(13, 5);
        var unitOfWork = new UnitOfWork(_context);
        _turnos = new TurnoProduccionService(unitOfWork, ZonaPlanta, new TurnosProduccionOpciones(), NullLogger<TurnoProduccionService>.Instance, () => _reloj);
        _conteo = new ConteoCamaraService(unitOfWork, _turnos, ZonaPlanta, NullLogger<ConteoCamaraService>.Instance);
        _declaracion = new DeclaracionDetencionService(unitOfWork, new DetencionService(unitOfWork, NullLogger<DetencionService>.Instance),
            ZonaPlanta, NullLogger<DeclaracionDetencionService>.Instance, () => _reloj);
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

    /// <summary>Hora de la planta (UTC-3) del 22/12/2026.</summary>
    private static DateTimeOffset H(int hora, int minuto, int segundo = 0) => new(2026, 12, 22, hora, minuto, segundo, TimeSpan.FromHours(-3));

    private static string IdParada(DateTimeOffset inicio) => $"T2-CAM10-{inicio.UtcDateTime:yyyyMMddTHHmmss}Z";

    private async Task EnCursoAsync(DateTimeOffset inicio, DateTimeOffset hasta)
    {
        var r = await _conteo.IngestarAsync(new IngestaConteoCamaraRequest
        {
            Camara = _camara.Codigo,
            ParadasEnCurso = [new ParadaEnCursoIngesta { IdentificadorExterno = IdParada(inicio), Inicio = inicio, Hasta = hasta, Tipo = "PARADA" }]
        });
        Assert.True(r.IsSuccess, r.ErrorMessage);
    }

    private async Task CerradaAsync(DateTimeOffset inicio, DateTimeOffset fin, bool finIncierto = false)
    {
        var r = await _conteo.IngestarAsync(new IngestaConteoCamaraRequest
        {
            Camara = _camara.Codigo,
            Paradas = [new ParadaCamaraIngesta { IdentificadorExterno = IdParada(inicio), Inicio = inicio, Fin = fin, Tipo = "PARADA", Carriles = [1], FinIncierto = finIncierto }]
        });
        Assert.True(r.IsSuccess, r.ErrorMessage);
    }

    private async Task<List<Detencion>> DetencionesAsync()
    {
        _context.ChangeTracker.Clear();
        return (await _context.Detenciones.IgnoreQueryFilters().Include(d => d.TurnoProduccion).Include(d => d.HistorialEstados).ToListAsync())
            .OrderBy(d => d.FechaHoraParada).ToList();
    }

    /// <summary>Lo que muestra la pantalla de la detención pendiente (detectado) después del fin del turno.</summary>
    private static int? SegundosMostrados(Detencion d, DateTimeOffset ahora) => DetencionCamaraReglas.SegundosDetectados(d, d.TurnoProduccion, ahora);

    // ===================== (a) El caso del 22/12 =====================

    [Fact]
    public async Task Caso22Dic_ParadaNaceEnCursoYLlegaCerrada_LaDetencionTerminaA_15_08_37_19Min_No371()
    {
        _reloj = H(14, 54, 30);
        await EnCursoAsync(H(14, 49), H(14, 54, 10));                      // llega al umbral (5 min): nace la detención
        _reloj = H(15, 9, 40);
        await CerradaAsync(H(14, 49), H(15, 8, 37));                       // 60 s de marcha después: llega la cerrada

        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(H(15, 8, 37), d.FechaHoraArranqueDetectada);

        // Cierra el turno a las 21:00: la detención sigue siendo de 19 min 37 s, no de 371 min.
        _reloj = H(21, 0);
        await _turnos.ProcesarAsync(_reloj);
        d = Assert.Single(await DetencionesAsync());
        Assert.Equal(H(15, 8, 37), d.FechaHoraArranqueDetectada);
        Assert.Equal(19 * 60 + 37, SegundosMostrados(d, H(21, 30)));
        Assert.Equal(EstadoDetencion.PENDIENTE_JUSTIFICACION, d.EstadoActual);
        Assert.Equal(0, d.MinutosEfectivos);                               // pendiente = 0 efectivos (trampa 2)
    }

    // ===================== (b) Arranque incierto (H1) =====================

    [Fact]
    public async Task FinIncierto_SeCierraConLaHoraDeLaCamara_YQuedaMarcadaComoDudosa()
    {
        _reloj = H(14, 54, 30);
        await EnCursoAsync(H(14, 49), H(14, 54, 10));
        _reloj = H(15, 9, 40);
        await CerradaAsync(H(14, 49), H(15, 8, 37), finIncierto: true);

        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(H(15, 8, 37), d.FechaHoraArranqueDetectada);          // antes: null → "seguía parada" hasta las 21:00
        Assert.Contains(d.HistorialEstados, h => h.Observacion != null && h.Observacion.Contains("DUDOSO") && h.Observacion.Contains("15:08:37"));
        Assert.All(d.HistorialEstados, h => Assert.Equal(EstadoDetencion.PENDIENTE_JUSTIFICACION, h.EstadoNuevo));

        var dto = (await _declaracion.ObtenerAsync(d.DetencionId)).Value!;
        Assert.True(dto.ArranqueDetectadoDudoso);
        Assert.False(dto.ParadaEnCurso);
        Assert.Equal(19 * 60 + 37, dto.SegundosDetectados);

        _reloj = H(21, 0);
        await _turnos.ProcesarAsync(_reloj);
        d = Assert.Single(await DetencionesAsync());
        Assert.Equal(19 * 60 + 37, SegundosMostrados(d, H(21, 30)));       // no 371 min
    }

    [Fact]
    public async Task FinCierto_NoQuedaDudosa_NiAgregaHistorial()
    {
        _reloj = H(14, 54, 30);
        await EnCursoAsync(H(14, 49), H(14, 54, 10));
        _reloj = H(15, 9, 40);
        await CerradaAsync(H(14, 49), H(15, 8, 37));

        var d = Assert.Single(await DetencionesAsync());
        Assert.Single(d.HistorialEstados);                                 // sólo el alta
        Assert.False((await _declaracion.ObtenerAsync(d.DetencionId)).Value!.ArranqueDetectadoDudoso);
    }

    // ===================== (c) H2: identificador estable =====================

    [Fact]
    public async Task LaCerradaConElMismoIdentificador_NoDuplica_YUnReenvioDeLaEnCursoNoLaReabre()
    {
        _reloj = H(14, 54, 30);
        await EnCursoAsync(H(14, 49), H(14, 54, 10));
        await EnCursoAsync(H(14, 49), H(14, 58));
        _reloj = H(15, 9, 40);
        await CerradaAsync(H(14, 49), H(15, 8, 37), finIncierto: true);
        await CerradaAsync(H(14, 49), H(15, 8, 37), finIncierto: true);    // reenvío del lote
        await EnCursoAsync(H(14, 49), H(15, 8, 37));                       // un lote viejo con la en curso, después

        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(H(15, 8, 37), d.FechaHoraArranqueDetectada);
        Assert.Single(d.HistorialEstados, h => h.Observacion?.Contains("DUDOSO") == true);   // idempotente
    }

    // ===================== (e) Declarada antes del cierre =====================

    [Fact]
    public async Task OperarioDeclaroAntesDelCierre_IgualSeCierra_YLoDeclaradoQueda()
    {
        _reloj = H(14, 54, 30);
        await EnCursoAsync(H(14, 49), H(14, 54, 10));
        var pendiente = Assert.Single(await DetencionesAsync());

        _reloj = H(15, 0);
        var declarada = await _declaracion.DeclararAsync(pendiente.DetencionId, new DeclararDetencionRequest
        {
            TipoFallaId = _context.TipoFallaDePrueba(), Descripcion = "Atasco en la rebobinadora", MinutosDeclarados = 20, RowVersion = pendiente.RowVersion
        }, Oper1, null);
        Assert.True(declarada.IsSuccess, declarada.ErrorMessage);

        _reloj = H(15, 9, 40);
        await CerradaAsync(H(14, 49), H(15, 8, 37));

        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(H(15, 8, 37), d.FechaHoraArranqueDetectada);          // antes: null para siempre
        Assert.Equal(EstadoDetencion.REGISTRADA, d.EstadoActual);
        Assert.Equal(20, d.MinutosEfectivos);
        Assert.Equal("Atasco en la rebobinadora", d.Descripcion);
        Assert.Null(d.FechaHoraArranque);                                  // la hora declarada no se toca
        Assert.Contains(d.HistorialEstados, h => h.Observacion?.Contains("ya estaba declarada") == true);
    }

    // ===================== (d) Control (job) =====================

    private static readonly ControlDetencionesCamaraOpciones Control = new() { HorasAtras = 24, MinutosSinActualizar = 15 };

    /// <summary>Una parada cerrada guardada como la guardaba la versión anterior (la detención quedó abierta).</summary>
    private async Task ParadaGuardadaAsync(DateTimeOffset inicio, DateTimeOffset fin, bool finIncierto, DateTimeOffset llegada)
    {
        _context.ParadasCamara.Add(new ParadaCamara
        {
            CamaraId = _camara.CamaraId, FechaHoraInicio = inicio, FechaHoraFin = fin, DuracionSegundos = (int)(fin - inicio).TotalSeconds,
            Tipo = TipoParadaCamara.PARADA, Carriles = "1", FinIncierto = finIncierto, IdentificadorExterno = IdParada(inicio),
            UmbralSegundos = 300, SuperaUmbral = true, FechaHoraCreacion = llegada
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Control_CierraLaAbiertaCuyaParadaYaTermino_YNoTocaLaQueSigueEnCurso()
    {
        _reloj = H(14, 54, 30);
        await EnCursoAsync(H(14, 49), H(14, 54, 10));                      // terminó, pero la detención quedó abierta
        await EnCursoAsync(H(16, 0), H(16, 6));                            // sigue en curso
        await ParadaGuardadaAsync(H(14, 49), H(15, 8, 37), finIncierto: true, llegada: H(15, 9, 40));

        _reloj = H(16, 10);
        var r = await _conteo.ControlarDetencionesAbiertasAsync(_reloj, Control, desdeLlegada: H(13, 0));
        Assert.Equal((1, 1), (r.Cerradas, r.Dudosas));
        Assert.Empty(r.SinActualizar);                                     // la en curso lleva 10 min: nada que avisar

        var ds = await DetencionesAsync();
        Assert.Equal(H(15, 8, 37), ds[0].FechaHoraArranqueDetectada);
        Assert.Contains(ds[0].HistorialEstados, h => h.Observacion?.Contains("DUDOSO") == true);
        Assert.Null(ds[1].FechaHoraArranqueDetectada);                     // la en curso no se toca

        // Idempotente: otra vuelta no hace nada.
        var otra = await _conteo.ControlarDetencionesAbiertasAsync(_reloj, Control, desdeLlegada: H(13, 0));
        Assert.Equal(0, otra.Cerradas);
        Assert.Single((await DetencionesAsync())[0].HistorialEstados, h => h.Observacion?.Contains("DUDOSO") == true);
    }

    [Fact]
    public async Task Control_NoTocaLoQueLlegoAntesDeInstalar_NiLoMasViejoQueElAlcance()
    {
        _reloj = H(14, 54, 30);
        await EnCursoAsync(H(14, 49), H(14, 54, 10));
        await ParadaGuardadaAsync(H(14, 49), H(15, 8, 37), finIncierto: true, llegada: H(15, 9, 40));

        // Instalado a las 16:00 (Desde null = arranque de la API): la parada llegó antes → no se toca.
        _reloj = H(16, 10);
        Assert.Equal(0, (await _conteo.ControlarDetencionesAbiertasAsync(_reloj, Control, desdeLlegada: H(16, 0))).Cerradas);
        // Fuera del alcance hacia atrás (24 h): tampoco.
        var dosDiasDespues = H(16, 10).AddDays(2);
        Assert.Equal(0, (await _conteo.ControlarDetencionesAbiertasAsync(dosDiasDespues, Control, desdeLlegada: H(13, 0))).Cerradas);
        Assert.Null(Assert.Single(await DetencionesAsync()).FechaHoraArranqueDetectada);
    }

    [Fact]
    public async Task Control_LaEnCursoSinNovedades_SoloSeAvisa_NoSeInventaElFin()
    {
        _reloj = H(16, 6, 30);
        await EnCursoAsync(H(16, 0), H(16, 6));
        var camara = await _context.Camaras.SingleAsync(c => c.CamaraId == _camara.CamaraId);
        camara.UltimoDatoRecibido = H(16, 7);                              // después la cámara dejó de mandar
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        _reloj = H(16, 40);
        var r = await _conteo.ControlarDetencionesAbiertasAsync(_reloj, Control, desdeLlegada: H(13, 0));
        Assert.Equal(0, r.Cerradas);
        var aviso = Assert.Single(r.SinActualizar);
        Assert.Contains("no manda datos desde las 16:07", aviso.Motivo);
        Assert.Null(Assert.Single(await DetencionesAsync()).FechaHoraArranqueDetectada);
    }
}
