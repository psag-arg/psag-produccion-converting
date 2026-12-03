using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;
using PSAG.Mantenimiento.Infrastructure.Data;
using PSAG.Mantenimiento.Infrastructure.Repositories;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1114 · Login del operario: "¿Desde qué hora corre este producto?", contra SQLite o SQL Server con reloj fijo (planta
/// UTC-3). Tango 2, T1 05–13 del 19/11 abierto por el SISTEMA con SH 30 HEREDADO del T3 del 18 (sin confirmar). SH 30:
/// 11.200 mangas por turno; SH 50: 8.960. Cámara oficial de mangas a 19 mangas/min desde las 05:00.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class DesdeProductoLoginTests : IDisposable
{
    private const string Admin = "admin-t1114";
    private const string Oper1 = "oper-t1114-1";
    private const string Oper2 = "oper-t1114-2";
    private static readonly string[] RolOperario = [RolesSistema.Operario];

    private static readonly TimeZoneInfo ZonaPlanta =
        TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");

    private readonly BaseDePrueba _base;
    private readonly MantenimientoDbContext _context;
    private readonly TurnoProduccionService _turnos;
    private readonly IndicadoresService _indicadores;
    private DateTimeOffset _reloj;

    private readonly Linea _tango2;
    private readonly Turno _t1;
    private readonly ProductoMaestro _sh30;
    private readonly ProductoMaestro _sh50;
    private readonly Camara _camara;

    public DesdeProductoLoginTests()
    {
        _base = BaseDePrueba.Crear();
        _context = _base.Context;

        _tango2 = new Linea { Codigo = "T2", Nombre = "TANGO 2", Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _t1 = Turno("T1", "Turno 1", 5, 13, 1);
        _sh30 = Producto("SH 30", 30, 1);
        _sh50 = Producto("SH 50", 50, 2);
        _context.AddRange(_tango2, _t1, Turno("T2", "Turno 2", 13, 21, 2), Turno("T3", "Turno 3", 21, 5, 3), _sh30, _sh50);
        _context.SaveChanges();

        var desde = new DateOnly(2026, 11, 1);
        var asignada = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        _camara = new Camara
        {
            LineaId = _tango2.LineaId, Codigo = "T1114-CAM", Nombre = "Cámara mangas", Cuenta = true,
            Magnitud = MagnitudProduccion.Mangas, MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1,
            CuentaProduccionOficial = true, Habilitada = true, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
        };
        _context.AddRange(
            _camara,
            new ParametroLineaProducto { LineaId = _tango2.LineaId, ProductoMaestroId = _sh30.ProductoMaestroId, VigenteDesde = desde, MangasObjetivoTurno = 11200, BolsonesObjetivoTurno = 6500 },
            new ParametroLineaProducto { LineaId = _tango2.LineaId, ProductoMaestroId = _sh50.ProductoMaestroId, VigenteDesde = desde, MangasObjetivoTurno = 8960, BolsonesObjetivoTurno = 5600 },
            new OperadorLinea { UsuarioId = Oper1, LineaId = _tango2.LineaId, FechaAsignacion = asignada, AsignadoPorUsuarioId = Admin },
            new OperadorLinea { UsuarioId = Oper2, LineaId = _tango2.LineaId, FechaAsignacion = asignada, AsignadoPorUsuarioId = Admin });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var unitOfWork = new UnitOfWork(_context);
        _turnos = new TurnoProduccionService(unitOfWork, ZonaPlanta, new TurnosProduccionOpciones(), NullLogger<TurnoProduccionService>.Instance, () => _reloj);
        _indicadores = new IndicadoresService(unitOfWork, ZonaPlanta, () => _reloj);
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

    private static ProductoMaestro Producto(string nombre, decimal metros, int orden) => new()
    {
        Codigo = nombre, Nombre = nombre, MetrosPorManga = metros, Orden = orden, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
    };

    private static DateTimeOffset H(int dia, int hora, int minuto = 0) => new(2026, 11, dia, hora, minuto, 0, TimeSpan.FromHours(-3));

    private void Minutos(DateTimeOffset desde, int cantidadMinutos, decimal cantidad)
    {
        for (var i = 0; i < cantidadMinutos; i++)
        {
            _context.ConteosCamaraMinuto.Add(new ConteoCamaraMinuto
            {
                Minuto = desde.AddMinutes(i), CamaraId = _camara.CamaraId, Carril = 1, Cantidad = cantidad,
                SegundosMarcha = 60, SegundosParada = 0, Estado = EstadoCarrilCamara.MARCHA, FechaHoraCreacion = desde
            });
        }
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    /// <summary>T3 del 18 con SH 30 (Oper1); a las 05:00 del 19 el job abre el T1 con SH 30 heredado sin confirmar. Cámara 05:00–05:30.</summary>
    private async Task<long> T1ConHeredadoAsync()
    {
        _reloj = H(18, 21, 10);
        Assert.True((await Entrar(Oper1, _sh30.ProductoMaestroId)).IsSuccess);
        _reloj = H(19, 5);
        await _turnos.ProcesarAsync(_reloj);
        Minutos(H(19, 5), 30, 19);
        var t1 = await TurnoAsync();
        Assert.True(Assert.Single(t1.Productos).SinConfirmar);
        return t1.TurnoProduccionId;
    }

    private async Task<Application.Common.Result<AperturaTurnoProduccionDto>> Entrar(string usuario, int productoId, string? desde = null, string? hora = null)
    {
        _context.ChangeTracker.Clear();
        return await _turnos.AbrirAsync(_tango2.LineaId, usuario, OrigenAperturaTurno.LOGIN, productoId, true, RolOperario, [_tango2.LineaId], desde, hora);
    }

    private async Task<TurnoProduccion> TurnoAsync()
    {
        _context.ChangeTracker.Clear();
        return await _context.TurnosProduccion.Include(t => t.Productos).ThenInclude(p => p.Producciones)
            .SingleAsync(t => t.LineaId == _tango2.LineaId && t.TurnoId == _t1.TurnoId && t.FechaProduccion == new DateOnly(2026, 11, 19));
    }

    private async Task<IndicadoresTurnoDto> IndicadoresAsync(long turno)
    {
        _context.ChangeTracker.Clear();
        var r = await _indicadores.ObtenerTurnoAsync(turno);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return r.Value!;
    }

    [Fact]
    public async Task Propuesta_TraeInicioDelTurno_DesdeDelVigente_YSugiereDesdeElInicio()
    {
        await T1ConHeredadoAsync();
        _reloj = H(19, 5, 20);
        _context.ChangeTracker.Clear();
        var propuesta = await _turnos.ObtenerPropuestaAsync(Oper2, RolOperario, true);
        var o = propuesta.Lineas.Single();
        Assert.Equal(H(19, 5), o.InicioTurno);
        Assert.Equal(H(19, 13), o.FinTurno);
        Assert.Equal(H(19, 5), o.ProductoActualDesde);
        Assert.Equal(H(19, 5), o.DesdeReemplazo);
        Assert.False(o.ProductoActualDeOtro);
        Assert.Equal(DeclaracionProductoReglas.Inicio, o.DesdeSugerido);
        Assert.Equal(H(19, 5, 20), propuesta.Ahora);
    }

    [Fact]
    public async Task DesdeElInicio_AnulaElHeredado_YElTurnoQuedaConElObjetivoDelSH50()
    {
        var turno = await T1ConHeredadoAsync();
        _reloj = H(19, 5, 20);
        var r = await Entrar(Oper2, _sh50.ProductoMaestroId, DeclaracionProductoReglas.Inicio);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.True(r.Value!.ProductoReemplazado);
        Assert.Equal("Declarado al entrar: corre desde el inicio del turno (05:00); reemplaza SH 30 (heredado, sin confirmar).", r.Value.ProductoDeclarado);

        var t = await TurnoAsync();
        var heredado = t.Productos.Single(p => p.Origen == OrigenTramoProducto.HEREDADO);
        var nuevo = t.Productos.Single(p => !p.Anulado);
        Assert.Equal(nuevo.TurnoProduccionProductoId, heredado.AnuladoPorId);
        Assert.Null(heredado.Hasta);                                         // insert-only: no se tocó más que AnuladoPorId
        Assert.Empty(heredado.Producciones);
        Assert.Equal((_sh50.ProductoMaestroId, H(19, 5), (DateTimeOffset?)null), (nuevo.ProductoMaestroId, nuevo.Desde, nuevo.Hasta));
        Assert.Equal((OrigenTramoProducto.LOGIN, Oper2, 8960, 50m), (nuevo.Origen, nuevo.DeclaradoPorUsuarioId, nuevo.MangasObjetivoTurno, nuevo.MetrosPorManga));
        Assert.Contains("desde el inicio del turno (05:00)", nuevo.Motivo);

        _reloj = H(19, 5, 30);
        var ind = await IndicadoresAsync(turno);
        Assert.Equal(8960m, ind.Mangas.ObjetivoTurno);                      // el del SH 50, el turno entero
        Assert.Equal(560m, ind.Mangas.Objetivo);                             // 8.960 × 30 / 480
        Assert.Equal(570m, ind.Mangas.Real);                                 // 30 min × 19
        Assert.Equal(101.8m, ind.Eficiencia.Porcentaje);
        Assert.Equal(950m, ind.VelocidadMetrosMinuto);                       // 19 × 50 (SH 50 desde las 05:00)
        Assert.Equal("SH 50", Assert.Single(ind.Tramos).ProductoNombre);
    }

    [Fact]
    public async Task DesdeAhora_ConfirmaElHeredadoHastaAhora_LoCorta_YRegistraSuProduccion()
    {
        var turno = await T1ConHeredadoAsync();
        _reloj = H(19, 5, 20);
        var r = await Entrar(Oper2, _sh50.ProductoMaestroId, DeclaracionProductoReglas.Ahora);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.False(r.Value!.ProductoReemplazado);

        var t = await TurnoAsync();
        Assert.All(t.Productos, p => Assert.False(p.Anulado));
        var tramos = t.Productos.OrderBy(p => p.Desde).ToList();
        Assert.Equal((H(19, 5), H(19, 5, 20)), (tramos[0].Desde, tramos[0].Hasta!.Value));
        Assert.Equal(Oper2, tramos[0].ConfirmadoPorUsuarioId);
        Assert.False(tramos[0].SinConfirmar);
        Assert.Equal(380m, Assert.Single(tramos[0].Producciones).CantidadCamara);    // 20 min × 19: producción oficial del tramo cortado
        Assert.Equal((OrigenTramoProducto.CAMBIO, H(19, 5, 20), (DateTimeOffset?)null), (tramos[1].Origen, tramos[1].Desde, tramos[1].Hasta));
        Assert.Contains("cambio de producto desde ahora (05:20)", tramos[1].Motivo);

        _reloj = H(19, 5, 30);
        var ind = await IndicadoresAsync(turno);
        // SH 30 20 min + SH 50 el resto del turno: 11.200 × 20/480 + 8.960 × 460/480
        Assert.Equal(Math.Round(11200m * 20 / 480 + 8960m * 460 / 480, 1), ind.Mangas.ObjetivoTurno);
        Assert.Equal(Math.Round(11200m * 20 / 480 + 8960m * 10 / 480, 1), ind.Mangas.Objetivo);
    }

    [Fact]
    public async Task DesdeOtraHora_CortaElHeredadoEnEsaHora()
    {
        var turno = await T1ConHeredadoAsync();
        _reloj = H(19, 5, 20);
        var r = await Entrar(Oper2, _sh50.ProductoMaestroId, DeclaracionProductoReglas.Hora, "05:10");
        Assert.True(r.IsSuccess, r.ErrorMessage);

        var tramos = (await TurnoAsync()).Productos.OrderBy(p => p.Desde).ToList();
        Assert.Equal(H(19, 5, 10), tramos[0].Hasta);
        Assert.Equal(Oper2, tramos[0].ConfirmadoPorUsuarioId);
        Assert.Equal(190m, Assert.Single(tramos[0].Producciones).CantidadCamara);
        Assert.Equal(H(19, 5, 10), tramos[1].Desde);
        Assert.True(TurnoProduccionReglas.SinSuperposicion(TurnoProduccionReglas.Intervalos(tramos)));

        _reloj = H(19, 5, 30);
        var ind = await IndicadoresAsync(turno);
        Assert.Equal(Math.Round(11200m * 10 / 480 + 8960m * 470 / 480, 1), ind.Mangas.ObjetivoTurno);
    }

    [Fact]
    public async Task HoraIgualAlInicioDelHeredado_LoReemplaza()
    {
        await T1ConHeredadoAsync();
        _reloj = H(19, 5, 20);
        var r = await Entrar(Oper2, _sh50.ProductoMaestroId, DeclaracionProductoReglas.Hora, "05:00");
        Assert.True(r.IsSuccess, r.ErrorMessage);
        var t = await TurnoAsync();
        Assert.Single(t.Productos, p => p.Anulado);
        Assert.Equal(H(19, 5), t.Productos.Single(p => !p.Anulado).Desde);
    }

    [Theory]
    [InlineData(DeclaracionProductoReglas.Hora, "04:50", DeclaracionProductoReglas.CodigoAnteriorAlTurno)]
    [InlineData(DeclaracionProductoReglas.Hora, "05:40", DeclaracionProductoReglas.CodigoFutura)]
    [InlineData(DeclaracionProductoReglas.Hora, null, DeclaracionProductoReglas.CodigoHoraRequerida)]
    [InlineData("AYER", null, DeclaracionProductoReglas.CodigoOpcionInvalida)]
    public async Task HorasInvalidas_Rechazadas_SinTocarNada(string opcion, string? hora, string codigo)
    {
        await T1ConHeredadoAsync();
        _reloj = H(19, 5, 20);
        var r = await Entrar(Oper2, _sh50.ProductoMaestroId, opcion, hora);
        Assert.Equal(codigo, r.ErrorCode);
        var t = await TurnoAsync();
        var tramo = Assert.Single(t.Productos);
        Assert.True(tramo.SinConfirmar);
        Assert.Null(tramo.Hasta);
    }

    [Fact]
    public async Task MismoProducto_ConfirmaSinPreguntar_AunqueVengaUnaHora()
    {
        await T1ConHeredadoAsync();
        _reloj = H(19, 5, 20);
        var r = await Entrar(Oper2, _sh30.ProductoMaestroId, DeclaracionProductoReglas.Hora, "04:00");
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.True(r.Value!.ProductoConfirmado);
        Assert.Null(r.Value.ProductoDeclarado);
        var tramo = Assert.Single((await TurnoAsync()).Productos);
        Assert.Equal(Oper2, tramo.ConfirmadoPorUsuarioId);
    }

    [Fact]
    public async Task Relevo_ProductoDeclaradoPorOtro_NoSeReescribe_ElLimiteEsSuDesde()
    {
        await T1ConHeredadoAsync();
        _reloj = H(19, 5, 20);
        Assert.True((await Entrar(Oper2, _sh50.ProductoMaestroId, DeclaracionProductoReglas.Hora, "05:10")).IsSuccess);

        // Oper1 lo releva a las 07:00 y dice que corre SH 30.
        _reloj = H(19, 7);
        _context.ChangeTracker.Clear();
        var o = (await _turnos.ObtenerPropuestaAsync(Oper1, RolOperario, true)).Lineas.Single();
        Assert.True(o.ProductoActualDeOtro);
        Assert.Null(o.DesdeReemplazo);
        Assert.Equal(H(19, 5, 10), o.DesdeMinimo);
        Assert.Equal(DeclaracionProductoReglas.Ahora, o.DesdeSugerido);

        Assert.Equal(DeclaracionProductoReglas.CodigoInicioNoDisponible, (await Entrar(Oper1, _sh30.ProductoMaestroId, DeclaracionProductoReglas.Inicio)).ErrorCode);
        Assert.Equal(DeclaracionProductoReglas.CodigoAnteriorAlTramo, (await Entrar(Oper1, _sh30.ProductoMaestroId, DeclaracionProductoReglas.Hora, "05:05")).ErrorCode);
        Assert.Equal(DeclaracionProductoReglas.CodigoAnteriorAlTramo, (await Entrar(Oper1, _sh30.ProductoMaestroId, DeclaracionProductoReglas.Hora, "05:10")).ErrorCode);

        var ok = await Entrar(Oper1, _sh30.ProductoMaestroId, DeclaracionProductoReglas.Hora, "06:30");
        Assert.True(ok.IsSuccess, ok.ErrorMessage);
        var vivos = (await TurnoAsync()).Productos.Where(p => !p.Anulado).OrderBy(p => p.Desde).ToList();
        Assert.Equal(3, vivos.Count);
        Assert.Equal((H(19, 5, 10), H(19, 6, 30)), (vivos[1].Desde, vivos[1].Hasta!.Value));   // lo de Oper2 sigue, cortado a las 06:30
        Assert.Equal(Oper2, vivos[1].DeclaradoPorUsuarioId);
        Assert.Equal((OrigenTramoProducto.CAMBIO, H(19, 6, 30)), (vivos[2].Origen, vivos[2].Desde));
    }

    [Fact]
    public async Task SinOpcion_ConHeredadoSinConfirmar_UsaLaSugerida_DesdeElInicio()
    {
        await T1ConHeredadoAsync();
        _reloj = H(19, 5, 20);
        var r = await Entrar(Oper2, _sh50.ProductoMaestroId);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.True(r.Value!.ProductoReemplazado);
        Assert.Equal(H(19, 5), (await TurnoAsync()).Productos.Single(p => !p.Anulado).Desde);
    }
}
