using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Infrastructure.Data;
using PSAG.Mantenimiento.Infrastructure.Repositories;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1253 · "Detenciones: mirar solo el rodillo", de la ingesta de la cámara a los indicadores, el tablero y el registro de
/// paradas (SQLite y SQL Server). Caso real (datos sintéticos): Tango 2, 29/12, paradas SIN_MANGAS de 05:01, 06:24 y 09:12 con
/// el rodillo girando: con el tilde no son detención ni microcorte; sin el tilde, como siempre.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class DetencionSoloRodilloTests : IDisposable
{
    private const string Admin = "admin-t1253";
    private const string Codigo = "T1253-CAM-10";

    private static readonly TimeZoneInfo ZonaPlanta =
        TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");

    private readonly BaseDePrueba _base;
    private readonly MantenimientoDbContext _context;
    private readonly ConteoCamaraService _conteo;
    private readonly IndicadoresService _indicadores;
    private readonly TableroService _tablero;
    private readonly Linea _tango2;
    private readonly Camara _camara;
    private DateTimeOffset _reloj = H(11, 30);

    public DetencionSoloRodilloTests()
    {
        _base = BaseDePrueba.Crear();
        _context = _base.Context;
        _tango2 = new Linea { Codigo = "T2", Nombre = "Tango 2", Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _context.AddRange(_tango2, Turno("T1", 5, 13, 1), Turno("T2", 13, 21, 2), Turno("T3", 21, 5, 3));
        _context.SaveChanges();
        _camara = new Camara
        {
            LineaId = _tango2.LineaId, Codigo = Codigo, Nombre = "Cámara 10 mangas", Cuenta = true, Magnitud = MagnitudProduccion.Mangas,
            MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1, CuentaProduccionOficial = true, DetectaParadas = true,
            CreaDetenciones = true, UmbralDetencionSegundos = 300, Habilitada = true, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
        };
        _context.Add(_camara);
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var unitOfWork = new UnitOfWork(_context);
        var turnos = new TurnoProduccionService(unitOfWork, ZonaPlanta, new TurnosProduccionOpciones(),
            NullLogger<TurnoProduccionService>.Instance, () => _reloj);
        _conteo = new ConteoCamaraService(unitOfWork, turnos, ZonaPlanta, NullLogger<ConteoCamaraService>.Instance);
        _indicadores = new IndicadoresService(unitOfWork, ZonaPlanta, () => _reloj);
        _tablero = new TableroService(unitOfWork, _indicadores, ZonaPlanta, () => _reloj);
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

    /// <summary>29/12/2026 en hora de planta (el caso de Tango 2).</summary>
    private static DateTimeOffset H(int hora, int minuto = 0, int segundo = 0) => new(2026, 12, 29, hora, minuto, segundo, TimeSpan.FromHours(-3));

    private static string Id(DateTimeOffset inicio) => $"{Codigo}-{inicio.UtcDateTime:yyyyMMddTHHmmss}Z";

    private static ParadaCamaraIngesta Cerrada(DateTimeOffset inicio, int segundos, string tipo = "SIN_MANGAS") => new()
    {
        IdentificadorExterno = Id(inicio), Inicio = inicio, Fin = inicio.AddSeconds(segundos), Tipo = tipo, Carriles = [1]
    };

    private static ParadaEnCursoIngesta EnCurso(DateTimeOffset inicio, int segundos, string tipo) => new()
    {
        IdentificadorExterno = Id(inicio), Inicio = inicio, Hasta = inicio.AddSeconds(segundos), Tipo = tipo
    };

    /// <summary>Las tres paradas SIN_MANGAS del 29/12 (rodillo girando): dos cortas y la de 09:12, de 7 min (pasa el umbral de 5).</summary>
    private static readonly (DateTimeOffset Inicio, int Segundos)[] Caso2912 = [(H(5, 1), 90), (H(6, 24), 120), (H(9, 12), 7 * 60)];

    private async Task TildarAsync(DateTimeOffset? desde)
    {
        var linea = await _context.Lineas.SingleAsync(l => l.LineaId == _tango2.LineaId);
        linea.DetencionSoloRodilloDesde = desde;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    private async Task<IngestaConteoCamaraRespuesta> IngestarAsync(List<ParadaCamaraIngesta>? cerradas = null, List<ParadaEnCursoIngesta>? enCurso = null)
    {
        var r = await _conteo.IngestarAsync(new IngestaConteoCamaraRequest { PuntoControl = Codigo, Paradas = cerradas ?? [], ParadasEnCurso = enCurso ?? [] });
        Assert.True(r.IsSuccess, r.ErrorMessage);
        _context.ChangeTracker.Clear();
        return r.Value!;
    }

    /// <summary>Como manda el servicio: la de 09:12 primero en curso (a los 6 min) y después todas cerradas.</summary>
    private async Task IngestarCaso2912Async()
    {
        await IngestarAsync(enCurso: [EnCurso(H(9, 12), 6 * 60, "SIN_MANGAS")]);
        await IngestarAsync(Caso2912.Select(c => Cerrada(c.Inicio, c.Segundos)).ToList());
    }

    private Task<List<Detencion>> DetencionesAsync() =>
        _context.Detenciones.IgnoreQueryFilters().AsNoTracking().Where(d => d.OrigenRegistro == OrigenRegistroDetencion.CAMARA).ToListAsync();

    private async Task<long> TurnoT1Async() =>
        (await _context.TurnosProduccion.AsNoTracking().Include(t => t.Turno).SingleAsync(t => t.Turno!.Codigo == "T1")).TurnoProduccionId;

    private async Task<(int? Microcortes, int MicroTablero, int RealesTablero, int MarcadasGrafico)> NumerosAsync()
    {
        var turno = await TurnoT1Async();
        var ind = await _indicadores.ObtenerTurnoAsync(turno, _reloj);
        Assert.True(ind.IsSuccess, ind.ErrorMessage);
        var tab = await _tablero.ObtenerAsync(turno, soloLectura: true);
        Assert.True(tab.IsSuccess, tab.ErrorMessage);
        var t = tab.Value!;
        Assert.Equal(ind.Value!.Microcortes, t.CifrasDetenciones.Microcortes.Cantidad);
        return (ind.Value.Microcortes, t.Microcortes.Cantidad, t.DetencionesReales.Cantidad, t.Velocidad.Rangos.Count(r => r.SuperaUmbral));
    }

    private async Task<List<ParadaCamaraDto>> RegistroAsync(bool? superaUmbral = null)
    {
        var r = await _conteo.ObtenerParadasAsync(new ParadasCamaraFiltroRequest
        {
            FechaDesde = new DateOnly(2026, 12, 29), FechaHasta = new DateOnly(2026, 12, 29), SuperaUmbral = superaUmbral
        });
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return r.Value!.Items;
    }

    [Fact]
    public async Task Caso2912_ConTilde_NiDetencionNiMicrocorte_PeroQuedanEnElRegistro()
    {
        await TildarAsync(H(0));

        await IngestarCaso2912Async();

        Assert.Empty(await DetencionesAsync());
        var guardadas = await _context.ParadasCamara.AsNoTracking().OrderBy(p => p.FechaHoraInicio).ToListAsync();
        Assert.Equal(3, guardadas.Count);                                      // el servicio registra todo (insert-only)
        Assert.All(guardadas, p => Assert.True(p.NoCuentaSoloRodillo));
        var (micro, microTablero, reales, _) = await NumerosAsync();
        Assert.Equal(0, micro);
        Assert.Equal(0, microTablero);
        Assert.Equal(0, reales);
        var registro = await RegistroAsync();
        Assert.Equal(3, registro.Count);
        Assert.All(registro, p => { Assert.True(p.NoCuenta); Assert.False(p.CreaDetencion); });
        Assert.Empty(await RegistroAsync(superaUmbral: false));               // filtro "microparadas"
        Assert.Empty(await RegistroAsync(superaUmbral: true));
    }

    [Fact]
    public async Task Caso2912_SinTilde_ComoHoy_UnaDetencionYDosMicrocortes()
    {
        await IngestarCaso2912Async();

        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(H(9, 12), d.FechaHoraParada);
        Assert.All(await _context.ParadasCamara.AsNoTracking().ToListAsync(), p => Assert.Null(p.NoCuentaSoloRodillo));
        var (micro, microTablero, reales, _) = await NumerosAsync();
        Assert.Equal(2, micro);
        Assert.Equal(2, microTablero);
        Assert.Equal(1, reales);
        Assert.All(await RegistroAsync(), p => Assert.False(p.NoCuenta));
    }

    [Fact]
    public async Task ConTilde_ParadaConRodilloQuietoSobreElUmbral_CreaDetencion_YLaCortaEsMicrocorte()
    {
        await TildarAsync(H(0));

        await IngestarAsync([Cerrada(H(7), 6 * 60, "PARADA"), Cerrada(H(8), 60, "PARADA"), Cerrada(H(9, 12), 7 * 60)]);

        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(H(7), d.FechaHoraParada);
        var (micro, _, reales, _) = await NumerosAsync();
        Assert.Equal(1, micro);
        Assert.Equal(1, reales);
    }

    [Fact]
    public async Task ConTilde_EnCursoSinMangasQuePasaAParada_CreaLaDetencionCuandoEsParada()
    {
        await TildarAsync(H(0));
        var inicio = H(9, 12);

        var r1 = await IngestarAsync(enCurso: [EnCurso(inicio, 6 * 60, "SIN_MANGAS")]);   // rodillo girando: nada
        Assert.Equal(0, r1.DetencionesCreadas);
        Assert.Equal(1, r1.ParadasNoCuentanSoloRodillo);
        Assert.Empty(await DetencionesAsync());

        var r2 = await IngestarAsync(enCurso: [EnCurso(inicio, 8 * 60, "PARADA")]);       // se paró el rodillo
        Assert.Equal(1, r2.DetencionesCreadas);
        var d = Assert.Single(await DetencionesAsync());
        Assert.Equal(inicio, d.FechaHoraParada);                                            // desde que dejaron de salir mangas
        Assert.Equal(EstadoDetencion.PENDIENTE_JUSTIFICACION, d.EstadoActual);

        var r3 = await IngestarAsync([Cerrada(inicio, 12 * 60, "PARADA")]);                  // arrancó: cierre como siempre (T-1226)
        Assert.Equal(0, r3.DetencionesCreadas);
        Assert.Equal(1, r3.DetencionesExistentes);
        Assert.Equal(inicio.AddMinutes(12), Assert.Single(await DetencionesAsync()).FechaHoraArranqueDetectada);
        Assert.False(Assert.Single(await _context.ParadasCamara.AsNoTracking().ToListAsync()).NoCuentaSoloRodillo);
    }

    [Fact]
    public async Task ParadasAnterioresAlTilde_SiguenContando()
    {
        await TildarAsync(H(7));                                    // tildado a las 07:00: lo de 05:01 y 06:24 cuenta

        await IngestarCaso2912Async();

        Assert.Empty(await DetencionesAsync());
        var (micro, _, reales, _) = await NumerosAsync();
        Assert.Equal(2, micro);
        Assert.Equal(0, reales);
    }

    [Fact]
    public async Task LoYaRegistrado_NoCambia_AlTildarNiAlDestildar()
    {
        await IngestarCaso2912Async();                              // con NO: 1 detención y 2 microcortes
        await TildarAsync(H(0));                                    // tildar después (con fecha anterior) no cambia lo registrado
        Assert.Single(await DetencionesAsync());
        Assert.Equal((2, 1), await MicroYRealesAsync());

        await TildarAsync(null);
        await IngestarAsync([Cerrada(H(10), 60)]);                  // con NO de nuevo: cuenta
        await TildarAsync(H(10, 30));
        await IngestarAsync([Cerrada(H(11), 60)]);                  // con SÍ: no cuenta
        await TildarAsync(null);                                    // destildar no hace contar a la de las 11
        Assert.Equal((3, 1), await MicroYRealesAsync());
    }

    private async Task<(int?, int)> MicroYRealesAsync()
    {
        var (micro, _, reales, _) = await NumerosAsync();
        return (micro, reales);
    }

    [Fact]
    public async Task Grafico_LaParadaLargaConRodilloGirando_NoSeMarca()
    {
        // Minutos de la cámara: marcha 09:00-09:11, sin marcha 09:12-09:18 (rodillo girando, ACUMULACION), marcha 09:19-09:30.
        for (var m = H(9); m < H(9, 30); m = m.AddMinutes(1))
        {
            var parado = m >= H(9, 12) && m < H(9, 19);
            _context.ConteosCamaraMinuto.Add(new ConteoCamaraMinuto
            {
                Minuto = m, CamaraId = _camara.CamaraId, Carril = 1, Cantidad = parado ? 0 : 20, SegundosMarcha = (short)(parado ? 0 : 60),
                SegundosAcumulacion = (short)(parado ? 60 : 0), Estado = parado ? EstadoCarrilCamara.ACUMULACION : EstadoCarrilCamara.MARCHA,
                FechaHoraCreacion = m
            });
        }
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await IngestarAsync([Cerrada(H(9, 12), 7 * 60)]);           // sin tilde: se marca (llega al umbral)
        Assert.Equal(1, (await NumerosAsync()).MarcadasGrafico);
        await _context.ParadasCamara.ExecuteDeleteAsync();
        await _context.Detenciones.IgnoreQueryFilters().Where(d => d.OrigenRegistro == OrigenRegistroDetencion.CAMARA).ExecuteDeleteAsync();

        await TildarAsync(H(0));
        await IngestarAsync([Cerrada(H(9, 12), 7 * 60)]);           // con tilde: no
        var tab = (await _tablero.ObtenerAsync(await TurnoT1Async(), soloLectura: true)).Value!;
        var parada = Assert.Single(tab.Velocidad.Rangos, r => r.Parada);
        Assert.False(parada.SuperaUmbral);
        Assert.True(parada.NoCuenta);
        Assert.Equal(0m, parada.MetrosPorMinuto);                   // la velocidad no cambia: esos minutos siguen en 0
    }
}

/// <summary>T-1253 · Maestros → Líneas guarda y limpia el tilde (API entera), con el aviso sin rodillo.</summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class DetencionSoloRodilloMaestrosTests : IDisposable
{
    private const string Admin = "usr-admin-t1253";

    private readonly BaseDePrueba _base;
    private readonly ApiDePrueba _api;
    private readonly HttpClient _admin;

    public DetencionSoloRodilloMaestrosTests()
    {
        _base = BaseDePrueba.Crear();
        _api = new ApiDePrueba(_base);
        _ = _api.Server;
        _admin = _api.Cliente(Admin, RolesSistema.Administrador);
    }

    public void Dispose()
    {
        _api.Dispose();
        _base.Dispose();
    }

    private sealed record LineaLeida(int LineaId, string Nombre, bool DetencionSoloRodillo, DateTimeOffset? DetencionSoloRodilloDesde, string? AvisoSoloRodillo);

    private async Task<LineaLeida> PutAsync(int id, object cuerpo)
    {
        var r = await _admin.PutAsJsonAsync($"api/catalogos/lineas/{id}", cuerpo);
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<LineaLeida>())!;
    }

    private async Task<DateTimeOffset?> DesdeEnBaseAsync(int id)
    {
        await using var ctx = _api.NuevoContexto();
        return (await ctx.Lineas.AsNoTracking().SingleAsync(l => l.LineaId == id)).DetencionSoloRodilloDesde;
    }

    [Fact]
    public async Task Tildar_PoneAhora_ConservaAlReeditar_SinMandarNoCambia_Destildar_Limpia()
    {
        var alta = await _admin.PostAsJsonAsync("api/catalogos/lineas", new { nombre = "Tango 9 T1253", orden = 9 });
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var id = (await alta.Content.ReadFromJsonAsync<LineaLeida>())!.LineaId;
        Assert.Null(await DesdeEnBaseAsync(id));

        var antes = DateTimeOffset.UtcNow.AddSeconds(-1);
        var tildada = await PutAsync(id, new { nombre = "Tango 9 T1253", orden = 9, activo = true, detencionSoloRodillo = true });
        Assert.True(tildada.DetencionSoloRodillo);
        var desde = await DesdeEnBaseAsync(id);
        Assert.NotNull(desde);
        Assert.True(desde >= antes && desde <= DateTimeOffset.UtcNow.AddSeconds(1));
        // Sin cámara que detecte paradas: avisa (no bloquea).
        Assert.Contains("no tiene una cámara", tildada.AvisoSoloRodillo);

        await PutAsync(id, new { nombre = "Tango 9 T1253 (ed)", orden = 9, activo = true, detencionSoloRodillo = true });
        Assert.Equal(desde, await DesdeEnBaseAsync(id));            // re-editar no mueve la fecha
        await PutAsync(id, new { nombre = "Tango 9 T1253", orden = 9, activo = true });
        Assert.Equal(desde, await DesdeEnBaseAsync(id));            // un cliente que no lo manda no lo cambia

        var lista = await _admin.GetFromJsonAsync<List<LineaLeida>>("api/catalogos/lineas");
        Assert.True(lista!.Single(l => l.LineaId == id).DetencionSoloRodillo);

        var destildada = await PutAsync(id, new { nombre = "Tango 9 T1253", orden = 9, activo = true, detencionSoloRodillo = false });
        Assert.False(destildada.DetencionSoloRodillo);
        Assert.Null(destildada.AvisoSoloRodillo);
        Assert.Null(await DesdeEnBaseAsync(id));
    }

    [Fact]
    public async Task Aviso_CamaraQueDetectaSinRodillo()
    {
        int id;
        await using (var ctx = _api.NuevoContexto())
        {
            var linea = new Linea { Codigo = "T3X", Nombre = "Tango 3 T1253", CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
            ctx.Lineas.Add(linea);
            await ctx.SaveChangesAsync();
            id = linea.LineaId;
            ctx.Camaras.Add(new Camara
            {
                LineaId = id, Codigo = "T1253-T3-CAM", Nombre = "Sin rodillo", Cuenta = true, Magnitud = MagnitudProduccion.Mangas,
                MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1, DetectaParadas = true, Habilitada = true,
                CalibracionJson = """{"Mangas":{"UsarRodillo":false}}""", CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
            });
            await ctx.SaveChangesAsync();
        }

        var l = await PutAsync(id, new { nombre = "Tango 3 T1253", activo = true, detencionSoloRodillo = true });
        Assert.True(l.DetencionSoloRodillo);                        // avisa, no bloquea
        Assert.Contains("T1253-T3-CAM", l.AvisoSoloRodillo);
    }

    [Fact]
    public async Task VelocidadMaxima_SeGuarda_SeValida_YVaciaEs700()
    {
        var alta = await _admin.PostAsJsonAsync("api/catalogos/lineas", new { nombre = "Tango 8 T1251", orden = 8, velocidadMaximaMetrosMinuto = 650 });
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var id = (await alta.Content.ReadFromJsonAsync<LineaLeida>())!.LineaId;
        await using (var ctx = _api.NuevoContexto())
            Assert.Equal(650m, (await ctx.Lineas.AsNoTracking().SingleAsync(l => l.LineaId == id)).VelocidadMaximaMetrosMinuto);

        var mala = await _admin.PutAsJsonAsync($"api/catalogos/lineas/{id}", new { nombre = "Tango 8 T1251", activo = true, velocidadMaximaMetrosMinuto = 5000 });
        Assert.Equal(HttpStatusCode.BadRequest, mala.StatusCode);
        Assert.Contains("entre 100 y 2000", await mala.Content.ReadAsStringAsync());

        await PutAsync(id, new { nombre = "Tango 8 T1251", activo = true });   // vacía: 700 por defecto (en el cálculo)
        await using (var ctx = _api.NuevoContexto())
            Assert.Null((await ctx.Lineas.AsNoTracking().SingleAsync(l => l.LineaId == id)).VelocidadMaximaMetrosMinuto);
    }
}
