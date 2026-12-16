using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Infrastructure.Data;
using PSAG.Mantenimiento.Infrastructure.Repositories;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1143 · B1: el job de cada minuto vuelve a contar la fila CAMARA de los tramos cerrados hace menos de 15 min con los
/// minutos de cámara que llegaron tarde (insert-only: fila nueva + AnuladoPorId en la vieja). Contra SQLite o SQL Server,
/// reloj fijo (planta UTC-3). Tango 2, T1 05–13 del 19/11 con SH 30; cámara oficial de mangas a 19 mangas/min.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class ProduccionTardiaTests : IDisposable
{
    private const string Admin = "admin-t1143";
    private const string Oper1 = "oper-t1143-1";
    private const string Super = "sup-t1143";
    private static readonly string[] RolOperario = [RolesSistema.Operario];
    private static readonly string[] RolSupervisor = [RolesSistema.Supervisor];

    private static readonly TimeZoneInfo ZonaPlanta =
        TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");

    private readonly BaseDePrueba _base;
    private readonly MantenimientoDbContext _context;
    private readonly TurnoProduccionService _turnos;
    private DateTimeOffset _reloj;

    private readonly Linea _tango2;
    private readonly Turno _t1;
    private readonly ProductoMaestro _sh30;
    private readonly Camara _camara;

    public ProduccionTardiaTests()
    {
        _base = BaseDePrueba.Crear();
        _context = _base.Context;

        _tango2 = new Linea { Codigo = "T2", Nombre = "TANGO 2", Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _t1 = Turno("T1", "Turno 1", 5, 13, 1);
        _sh30 = new ProductoMaestro { Codigo = "SH 30", Nombre = "SH 30", MetrosPorManga = 30, Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _context.AddRange(_tango2, _t1, Turno("T2", "Turno 2", 13, 21, 2), Turno("T3", "Turno 3", 21, 5, 3), _sh30);
        _context.SaveChanges();

        _camara = new Camara
        {
            LineaId = _tango2.LineaId, Codigo = "T1143-CAM", Nombre = "Cámara mangas", Cuenta = true,
            Magnitud = MagnitudProduccion.Mangas, MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1,
            CuentaProduccionOficial = true, Habilitada = true, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
        };
        _context.AddRange(
            _camara,
            new ParametroLineaProducto { LineaId = _tango2.LineaId, ProductoMaestroId = _sh30.ProductoMaestroId, VigenteDesde = new DateOnly(2026, 11, 1), MangasObjetivoTurno = 11200, BolsonesObjetivoTurno = 6500 },
            new OperadorLinea { UsuarioId = Oper1, LineaId = _tango2.LineaId, FechaAsignacion = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), AsignadoPorUsuarioId = Admin });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var unitOfWork = new UnitOfWork(_context);
        _turnos = new TurnoProduccionService(unitOfWork, ZonaPlanta, new TurnosProduccionOpciones(), NullLogger<TurnoProduccionService>.Instance, () => _reloj);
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

    private static DateTimeOffset H(int dia, int hora, int minuto = 0) => new(2026, 11, dia, hora, minuto, 0, TimeSpan.FromHours(-3));

    private void Minutos(DateTimeOffset desde, int cantidadMinutos, decimal cantidad)
    {
        for (var i = 0; i < cantidadMinutos; i++)
        {
            _context.ConteosCamaraMinuto.Add(new ConteoCamaraMinuto
            {
                Minuto = desde.AddMinutes(i), CamaraId = _camara.CamaraId, Carril = 1, Cantidad = cantidad,
                SegundosMarcha = 60, SegundosParada = 0, Estado = EstadoCarrilCamara.MARCHA, FechaHoraCreacion = _reloj
            });
        }
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    /// <summary>Oper1 entra a las 05:00 con SH 30; la cámara manda de 05:00 a <paramref name="minutosAntesDelCierre"/> minutos; el job cierra a las 13:00.</summary>
    private async Task<List<ProduccionTurno>> TurnoCerradoConAsync(int minutosAntesDelCierre)
    {
        _reloj = H(19, 5);
        var r = await _turnos.AbrirAsync(_tango2.LineaId, Oper1, OrigenAperturaTurno.LOGIN, _sh30.ProductoMaestroId, true, RolOperario, [_tango2.LineaId]);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Minutos(H(19, 5), minutosAntesDelCierre, 19);
        _reloj = H(19, 13);
        var job = await _turnos.ProcesarAsync(_reloj);
        Assert.Equal(1, job.Cerrados);
        Assert.Equal(0, job.ProduccionesRecalculadas);   // recién grabada: el recálculo de la misma vuelta no cambia nada
        return await FilasAsync();
    }

    private async Task<List<ProduccionTurno>> FilasAsync()
    {
        _context.ChangeTracker.Clear();
        var t = await _context.TurnosProduccion.Include(x => x.Productos).ThenInclude(p => p.Producciones)
            .SingleAsync(x => x.LineaId == _tango2.LineaId && x.TurnoId == _t1.TurnoId && x.FechaProduccion == new DateOnly(2026, 11, 19));
        return Assert.Single(t.Productos).Producciones.OrderBy(p => p.ProduccionTurnoId).ToList();
    }

    [Fact]
    public async Task MinutoTardio_DentroDeLos15Min_RecalculaLaFila_InsertOnly()
    {
        var filas = await TurnoCerradoConAsync(479);   // falta el minuto 12:59: llega tarde
        var original = Assert.Single(filas);
        Assert.Equal((OrigenProduccionTurno.CAMARA, EstadoValidacionProduccion.PENDIENTE, 9101m, 479),
            (original.Origen, original.EstadoValidacion, original.CantidadCamara!.Value, original.MinutosConDatos!.Value));

        _reloj = H(19, 13, 1);
        Minutos(H(19, 12, 59), 1, 19);
        var job = await _turnos.ProcesarAsync(_reloj);
        Assert.Equal(1, job.ProduccionesRecalculadas);

        filas = await FilasAsync();
        Assert.Equal(2, filas.Count);
        var vieja = filas[0];
        var nueva = filas[1];
        Assert.Equal(original.ProduccionTurnoId, vieja.ProduccionTurnoId);
        Assert.Equal(nueva.ProduccionTurnoId, vieja.AnuladoPorId);              // insert-only: sólo se marca la vieja
        Assert.Equal((9101m, 9101m, 479), (vieja.CantidadCamara!.Value, vieja.CantidadOficial!.Value, vieja.MinutosConDatos!.Value));
        Assert.Null(nueva.AnuladoPorId);
        Assert.Equal((OrigenProduccionTurno.CAMARA, EstadoValidacionProduccion.PENDIENTE, 9120m, 9120m, 480),
            (nueva.Origen, nueva.EstadoValidacion, nueva.CantidadCamara!.Value, nueva.CantidadOficial!.Value, nueva.MinutosConDatos!.Value));
        Assert.Equal((TurnoProduccionService.UsuarioSistema, H(19, 13, 1)), (nueva.RegistradoPorUsuarioId, nueva.FechaHoraRegistro));
        Assert.Null(nueva.ValidadoPorUsuarioId);

        // Sin minutos nuevos no se vuelve a grabar.
        _reloj = H(19, 13, 2);
        Assert.Equal(0, (await _turnos.ProcesarAsync(_reloj)).ProduccionesRecalculadas);
        Assert.Equal(2, (await FilasAsync()).Count);
    }

    [Fact]
    public async Task EnvioDiferido_SinDatosPasaAPendiente()
    {
        var filas = await TurnoCerradoConAsync(300);   // 300 de 480 min (62 %): SIN_DATOS
        var original = Assert.Single(filas);
        Assert.Equal(EstadoValidacionProduccion.SIN_DATOS, original.EstadoValidacion);
        Assert.Null(original.CantidadOficial);

        _reloj = H(19, 13, 10);
        Minutos(H(19, 10), 180, 19);                    // la cámara reenvía lo atrasado
        Assert.Equal(1, (await _turnos.ProcesarAsync(_reloj)).ProduccionesRecalculadas);

        var vigente = (await FilasAsync()).Single(f => f.AnuladoPorId == null);
        Assert.Equal((EstadoValidacionProduccion.PENDIENTE, 9120m, 480), (vigente.EstadoValidacion, vigente.CantidadOficial!.Value, vigente.MinutosConDatos!.Value));
    }

    [Fact]
    public async Task FilaValidada_NoSeTocaAunqueLleguenMinutos()
    {
        var filas = await TurnoCerradoConAsync(479);
        var tramoId = Assert.Single(filas).TurnoProduccionProductoId;
        var t = (await _context.TurnosProduccion.SingleAsync(x => x.TurnoId == _t1.TurnoId)).TurnoProduccionId;
        _context.ChangeTracker.Clear();
        _reloj = H(19, 13, 0);
        var validada = await _turnos.RegistrarProduccionAsync(t,
            new RegistrarProduccionTurnoRequest { TurnoProduccionProductoId = tramoId, Magnitud = MagnitudProduccion.Mangas, Accion = AccionProduccionTurno.Validar },
            Super, RolSupervisor, [_tango2.LineaId]);
        Assert.True(validada.IsSuccess, validada.ErrorMessage);

        _reloj = H(19, 13, 1);
        Minutos(H(19, 12, 59), 1, 19);
        Assert.Equal(0, (await _turnos.ProcesarAsync(_reloj)).ProduccionesRecalculadas);

        filas = await FilasAsync();
        Assert.Equal(2, filas.Count);                    // la de cámara (anulada por la validación) y la validada
        var vigente = filas.Single(f => f.AnuladoPorId == null);
        Assert.Equal((EstadoValidacionProduccion.VALIDADA, 9101m), (vigente.EstadoValidacion, vigente.CantidadOficial!.Value));
    }

    [Fact]
    public async Task FilaCorregida_NoSeToca()
    {
        var filas = await TurnoCerradoConAsync(479);
        var tramoId = Assert.Single(filas).TurnoProduccionProductoId;
        var t = (await _context.TurnosProduccion.SingleAsync(x => x.TurnoId == _t1.TurnoId)).TurnoProduccionId;
        _context.ChangeTracker.Clear();
        var corregida = await _turnos.RegistrarProduccionAsync(t,
            new RegistrarProduccionTurnoRequest
            {
                TurnoProduccionProductoId = tramoId, Magnitud = MagnitudProduccion.Mangas, Accion = AccionProduccionTurno.Corregir,
                Cantidad = 9000, Motivo = "Contador de la máquina"
            },
            Super, RolSupervisor, [_tango2.LineaId]);
        Assert.True(corregida.IsSuccess, corregida.ErrorMessage);

        _reloj = H(19, 13, 1);
        Minutos(H(19, 12, 59), 1, 19);
        Assert.Equal(0, (await _turnos.ProcesarAsync(_reloj)).ProduccionesRecalculadas);
        var vigente = (await FilasAsync()).Single(f => f.AnuladoPorId == null);
        Assert.Equal((OrigenProduccionTurno.CAMARA_CORREGIDA, 9000m), (vigente.Origen, vigente.CantidadOficial!.Value));
    }

    [Fact]
    public async Task PasadosLos15Min_NoSeToca()
    {
        await TurnoCerradoConAsync(479);
        _reloj = H(19, 13, 15);                          // 15 min exactos desde el cierre: fuera de la ventana
        Minutos(H(19, 12, 59), 1, 19);
        Assert.Equal(0, (await _turnos.ProcesarAsync(_reloj)).ProduccionesRecalculadas);
        _reloj = H(19, 14);
        Assert.Equal(0, (await _turnos.ProcesarAsync(_reloj)).ProduccionesRecalculadas);
        var fila = Assert.Single(await FilasAsync());
        Assert.Equal((9101m, 479, (long?)null), (fila.CantidadOficial!.Value, fila.MinutosConDatos!.Value, fila.AnuladoPorId));
    }

    [Fact]
    public async Task VentanaEnCero_ApagaElRecalculo()
    {
        await TurnoCerradoConAsync(479);
        _context.ChangeTracker.Clear();
        var sinRecalculo = new TurnoProduccionService(new UnitOfWork(_context), ZonaPlanta,
            new TurnosProduccionOpciones { MinutosRecalculoProduccionTardia = 0 }, NullLogger<TurnoProduccionService>.Instance, () => _reloj);
        _reloj = H(19, 13, 1);
        Minutos(H(19, 12, 59), 1, 19);
        Assert.Equal(0, await sinRecalculo.RecalcularProduccionTardiaAsync(_reloj));
        Assert.Single(await FilasAsync());
    }
}
