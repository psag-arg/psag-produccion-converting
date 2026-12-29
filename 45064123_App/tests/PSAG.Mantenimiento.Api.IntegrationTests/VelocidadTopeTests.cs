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
/// T-1251 ajuste · Gráfico de velocidad del tablero: no se muestran velocidades que la máquina no puede dar. Caso Tango 2 29/12
/// (sintético): 09:00–09:28 a 697 m/min (22,7 mangas × 30,7 m), 09:29 con 12 s de marcha y 6,8 mangas (1.044 m/min calculados) y
/// después una parada. El minuto de 09:29 no se dibuja, nada pasa 700, "Ahora" es el último minuto válido y la media del turno de los
/// indicadores (Presupuesto vs. real) no cambia. Los minutos guardados no se tocan.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class VelocidadTopeTests : IDisposable
{
    private const string Admin = "admin-t1251a";
    private const string Oper = "oper-t1251a";

    private static readonly TimeZoneInfo ZonaPlanta =
        TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");

    private readonly BaseDePrueba _base;
    private readonly MantenimientoDbContext _context;
    private readonly TurnoProduccionService _turnos;
    private readonly IndicadoresService _indicadores;
    private readonly TableroService _tablero;
    private readonly Linea _tango2;
    private readonly ProductoMaestro _producto;
    private readonly Camara _camara;
    private DateTimeOffset _reloj;

    public VelocidadTopeTests()
    {
        _base = BaseDePrueba.Crear();
        _context = _base.Context;
        _tango2 = new Linea { Codigo = "T2", Nombre = "Tango 2", Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _producto = new ProductoMaestro { Codigo = "SH-T1251A", Nombre = "Producto 30,7 m", MetrosPorManga = 30.7m, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _context.AddRange(_tango2, _producto, Turno("T1", 5, 13, 1), Turno("T2", 13, 21, 2), Turno("T3", 21, 5, 3));
        _context.SaveChanges();
        _camara = new Camara
        {
            LineaId = _tango2.LineaId, Codigo = "T1251A-CAM-10", Nombre = "Cámara 10 mangas", Cuenta = true, Magnitud = MagnitudProduccion.Mangas,
            MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1, CuentaProduccionOficial = true, Habilitada = true,
            CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
        };
        var desde = new DateOnly(2026, 12, 1);
        _context.AddRange(_camara,
            new ParametroLineaProducto { LineaId = _tango2.LineaId, ProductoMaestroId = _producto.ProductoMaestroId, VigenteDesde = desde, MangasObjetivoTurno = 10000 },
            new OperadorLinea { UsuarioId = Oper, LineaId = _tango2.LineaId, FechaAsignacion = desde.ToDateTime(TimeOnly.MinValue), AsignadoPorUsuarioId = Admin });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var unitOfWork = new UnitOfWork(_context);
        _turnos = new TurnoProduccionService(unitOfWork, ZonaPlanta, new TurnosProduccionOpciones(), NullLogger<TurnoProduccionService>.Instance, () => _reloj);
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

    private static DateTimeOffset H(int hora, int minuto = 0, int segundo = 0) => new(2026, 12, 29, hora, minuto, segundo, TimeSpan.FromHours(-3));

    private void Minuto(DateTimeOffset m, decimal mangas, int segundosMarcha)
    {
        _context.ConteosCamaraMinuto.Add(new ConteoCamaraMinuto
        {
            Minuto = m, CamaraId = _camara.CamaraId, Carril = 1, Cantidad = mangas, SegundosMarcha = (short)segundosMarcha,
            SegundosParada = (short)(60 - segundosMarcha), Estado = segundosMarcha == 0 ? EstadoCarrilCamara.PARADA : EstadoCarrilCamara.MARCHA,
            FechaHoraCreacion = m
        });
    }

    /// <summary>Turno 1 abierto a las 09:00 con el producto; minutos del caso 09:29 y, si hace falta, un minuto final parcial.</summary>
    private async Task<long> CasoAsync(bool terminaConParcial = false)
    {
        _reloj = H(9);
        var abierto = await _turnos.AbrirAsync(_tango2.LineaId, Oper, OrigenAperturaTurno.LOGIN, _producto.ProductoMaestroId, true,
            [RolesSistema.Operario], [_tango2.LineaId]);
        Assert.True(abierto.IsSuccess, abierto.ErrorMessage);
        var turno = abierto.Value!.Turno!.TurnoProduccionId;
        _context.ChangeTracker.Clear();
        for (var m = H(9); m < H(9, 29); m = m.AddMinutes(1))
            Minuto(m, 22.7m, 60);                          // 22,7 × 30,7 = 696,9 ≈ 697 m/min
        Minuto(H(9, 29), 6.8m, 12);                         // 6,8 × 30,7 ÷ 0,2 = 1.043,8 m/min
        for (var m = H(9, 30); m < H(9, 36); m = m.AddMinutes(1))
            Minuto(m, 0m, 0);                               // parada
        Minuto(H(9, 36), 22.7m, 60);
        Minuto(H(9, 37), 22.7m, 30);                        // 30 s: sí se dibuja (1.393,8 calculados → 700)
        if (terminaConParcial)
            Minuto(H(9, 38), 3m, 10);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        _reloj = terminaConParcial ? H(9, 39) : H(9, 38);
        return turno;
    }

    private async Task<TableroTurnoDto> TableroAsync(long turno)
    {
        _context.ChangeTracker.Clear();
        var r = await _tablero.ObtenerAsync(turno, soloLectura: true);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return r.Value!;
    }

    [Fact]
    public async Task Caso0929_NoSeDibuja_NadaPasa700_YElMaximoDelTurnoEs697()
    {
        var t = (await TableroAsync(await CasoAsync())).Velocidad;

        var parcial = Assert.Single(t.Rangos, r => r.Parcial);
        Assert.Equal(H(9, 29), parcial.Desde);
        Assert.Equal(12, parcial.SegundosMarcha);
        Assert.Equal(6.8m, parcial.Mangas);
        var dibujados = t.Rangos.Where(r => !r.Parada && !r.Parcial).ToList();
        Assert.Equal(696.9m, dibujados.Where(r => r.Desde < H(9, 29)).Max(r => r.MetrosPorMinuto));   // el 697 del turno, respetado
        Assert.All(t.Rangos, r => Assert.True(r.MetrosPorMinuto <= 700m));
        Assert.All(t.MetrosPorMinuto, x => Assert.True(x is null or <= 700m));
        var treinta = Assert.Single(t.Rangos, r => r.Desde == H(9, 37));
        Assert.False(treinta.Parcial);                       // 30 s sí se dibuja
        Assert.True(treinta.Topeada);
        Assert.Equal(700m, treinta.MetrosPorMinuto);
        Assert.Equal(700m, t.VelocidadMaxima);
        Assert.Equal(800m, t.TopeEscala);                    // el eje no se estira más que 700 × 1,1 a múltiplo de 50
        Assert.Equal(30, t.SegundosMinimosMinuto);
        Assert.Equal(700m, t.Actual);                        // el último minuto (30 s) es válido, topeado

        // Los minutos guardados no cambian.
        var minuto0929 = H(9, 29);
        var guardado = await _context.ConteosCamaraMinuto.AsNoTracking().SingleAsync(m => m.Minuto == minuto0929);
        Assert.Equal(6.8m, guardado.Cantidad);
        Assert.Equal(12, guardado.SegundosMarcha);
    }

    [Fact]
    public async Task Ahora_ConElUltimoMinutoParcial_TomaElUltimoValido_YLaMediaDeLosIndicadoresNoCambia()
    {
        var turno = await CasoAsync(terminaConParcial: true);
        var t = await TableroAsync(turno);

        Assert.True(t.Velocidad.Rangos[^1].Parcial);
        Assert.Equal(700m, t.Velocidad.Actual);             // el de 09:37 (30 s), no el de 09:38 (10 s)
        var ind = (await _indicadores.ObtenerTurnoAsync(turno, _reloj)).Value!;
        // Media = Σ mangas × m ÷ Σ minutos de corrida, con TODOS los minutos (los parciales pesan por sus segundos): no cambia.
        var mangas = 29 * 22.7m + 6.8m + 22.7m + 22.7m + 3m;
        var minutos = 29m + 12 / 60m + 1m + 0.5m + 10 / 60m;
        Assert.Equal(Math.Round(mangas * 30.7m / minutos, 1, MidpointRounding.AwayFromZero), ind.VelocidadMetrosMinuto);
        Assert.Equal(VelocidadVisibleReglasTope(ind.VelocidadMetrosMinuto), t.Velocidad.Promedio);
    }

    private static decimal? VelocidadVisibleReglasTope(decimal? v) => Domain.Services.VelocidadVisibleReglas.Topear(v, 700m);

    [Fact]
    public async Task MaximaDeLaLinea_CargadaEnMaestros_TopeaAEsa()
    {
        await _context.Lineas.Where(l => l.LineaId == _tango2.LineaId).ExecuteUpdateAsync(u => u.SetProperty(l => l.VelocidadMaximaMetrosMinuto, 650m));
        var t = (await TableroAsync(await CasoAsync())).Velocidad;

        Assert.Equal(650m, t.VelocidadMaxima);
        Assert.Equal(750m, t.TopeEscala);                    // 715 → 750
        Assert.All(t.Rangos, r => Assert.True(r.MetrosPorMinuto <= 650m));
        Assert.Equal(650m, t.Rangos.First().MetrosPorMinuto);
    }

    [Fact]
    public async Task SegundosMinimos_SeConfiguran()
    {
        var tablero = new TableroService(new UnitOfWork(_context), _indicadores, ZonaPlanta, () => _reloj,
            new TableroOpciones { SegundosMinimosMinutoVelocidad = 10 });
        var turno = await CasoAsync();
        var t = (await tablero.ObtenerAsync(turno, soloLectura: true)).Value!.Velocidad;
        Assert.DoesNotContain(t.Rangos, r => r.Parcial);    // con 10 s, el de 12 s ya se dibuja (topeado)
        Assert.Equal(700m, t.Rangos.Single(r => r.Desde == H(9, 29)).MetrosPorMinuto);
    }
}
