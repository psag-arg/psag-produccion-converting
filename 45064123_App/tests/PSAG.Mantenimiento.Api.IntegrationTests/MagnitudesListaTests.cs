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
/// T-1143 · Punto 4 / N5: producción e indicadores por LISTA de magnitudes, contra SQLite o SQL Server (planta UTC-3).
/// Tango 2 tiene cámaras de MANGAS, BOLSONES y PALLETS oficiales y habilitadas, una de PAQUETES oficial pero
/// DESHABILITADA y una de ROLLOS que cuenta pero no es oficial; Futura 2 sólo la de MANGAS. Turno 2 del 23/11 con SH 30
/// (11.200 mangas / 6.500 bolsones) de 13:00 a 14:00 (ese tramo cierra con el cambio a SH 50) y "ahora" 14:30.
/// <list type="bullet">
/// <item>Se muestran sólo las magnitudes de cámaras Activo + Habilitada + Cuenta + CuentaProduccionOficial, en orden.</item>
/// <item>PALLETS va SIN objetivo (antes el ternario le daba el de bolsones); MANGAS y BOLSONES con el suyo.</item>
/// <item>Coherencia: los totales por magnitud son iguales en el tablero, el detalle, la fila del turno y el total de
/// Presupuesto vs. real (por turno y por día); una fila de varias líneas suma cada magnitud sólo con las líneas que la tienen.</item>
/// <item>La producción oficial del tramo (B1) se graba sólo para las cámaras oficiales habilitadas.</item>
/// <item>Sin cámara oficial de mangas: MANGAS no aparece y la eficiencia queda SIN_DATOS "sin cámara".</item>
/// </list>
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class MagnitudesListaTests : IDisposable
{
    private const string Admin = "admin-t1143-p3";
    private const string Oper1 = "oper-t1143-p3a";
    private const string Oper2 = "oper-t1143-p3b";
    private static readonly string[] RolOperario = [RolesSistema.Operario];
    private static readonly DateOnly Dia = new(2026, 11, 23);

    private static readonly TimeZoneInfo ZonaPlanta =
        TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");

    private readonly BaseDePrueba _base;
    private readonly MantenimientoDbContext _context;
    private readonly TurnoProduccionService _turnos;
    private readonly IndicadoresService _indicadores;
    private readonly TableroService _tablero;
    private DateTimeOffset _reloj;

    private readonly Linea _tango2;
    private readonly Linea _futura2;
    private readonly ProductoMaestro _sh30;
    private readonly ProductoMaestro _sh50;
    private readonly Dictionary<string, Camara> _camarasTango = [];
    private readonly Camara _mangasFutura;

    public MagnitudesListaTests()
    {
        _base = BaseDePrueba.Crear();
        _context = _base.Context;

        _tango2 = new Linea { Codigo = "T2", Nombre = "Tango 2", Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _futura2 = new Linea { Codigo = "F2", Nombre = "Futura 2", Orden = 2, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _sh30 = Producto("HIGIENICO SH 30 MTS X 4", 30, 1);
        _sh50 = Producto("HIGIENICO SH 50 MTS X 4", 50, 2);
        _context.AddRange(_tango2, _futura2, Turno("T1", "Turno 1", 5, 13, 1), Turno("T2", "Turno 2", 13, 21, 2), Turno("T3", "Turno 3", 21, 5, 3), _sh30, _sh50);
        _context.SaveChanges();

        _camarasTango[MagnitudProduccion.Mangas] = Camara(_tango2, "P3-T2-MANGAS", MagnitudProduccion.Mangas);
        _camarasTango[MagnitudProduccion.Bolsones] = Camara(_tango2, "P3-T2-BOLSONES", MagnitudProduccion.Bolsones);
        _camarasTango[MagnitudProduccion.Pallets] = Camara(_tango2, "P3-T2-PALLETS", MagnitudProduccion.Pallets);
        _camarasTango[MagnitudProduccion.Paquetes] = Camara(_tango2, "P3-T2-PAQUETES", MagnitudProduccion.Paquetes, habilitada: false);
        _camarasTango[MagnitudProduccion.Rollos] = Camara(_tango2, "P3-T2-ROLLOS", MagnitudProduccion.Rollos, oficial: false);
        _mangasFutura = Camara(_futura2, "P3-F2-MANGAS", MagnitudProduccion.Mangas);
        _context.AddRange(_camarasTango.Values);
        _context.Add(_mangasFutura);
        var desde = new DateOnly(2026, 11, 1);
        foreach (var linea in new[] { _tango2, _futura2 })
        {
            _context.AddRange(
                new ParametroLineaProducto { LineaId = linea.LineaId, ProductoMaestroId = _sh30.ProductoMaestroId, VigenteDesde = desde, MangasObjetivoTurno = 11200, BolsonesObjetivoTurno = 6500 },
                new ParametroLineaProducto { LineaId = linea.LineaId, ProductoMaestroId = _sh50.ProductoMaestroId, VigenteDesde = desde, MangasObjetivoTurno = 6720, BolsonesObjetivoTurno = 4700 });
        }
        _context.AddRange(
            new OperadorLinea { UsuarioId = Oper1, LineaId = _tango2.LineaId, FechaAsignacion = desde.ToDateTime(TimeOnly.MinValue), AsignadoPorUsuarioId = Admin },
            new OperadorLinea { UsuarioId = Oper2, LineaId = _futura2.LineaId, FechaAsignacion = desde.ToDateTime(TimeOnly.MinValue), AsignadoPorUsuarioId = Admin });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var unitOfWork = new UnitOfWork(_context);
        _turnos = new TurnoProduccionService(unitOfWork, ZonaPlanta, new TurnosProduccionOpciones(),
            NullLogger<TurnoProduccionService>.Instance, () => _reloj);
        _indicadores = new IndicadoresService(unitOfWork, ZonaPlanta, () => _reloj);
        _tablero = new TableroService(unitOfWork, _indicadores, ZonaPlanta, () => _reloj);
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
        Codigo = nombre[..15], Nombre = nombre, MetrosPorManga = metros, Orden = orden, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
    };

    private static Camara Camara(Linea linea, string codigo, string magnitud, bool habilitada = true, bool oficial = true) => new()
    {
        LineaId = linea.LineaId, Codigo = codigo, Nombre = codigo, Cuenta = true, Magnitud = magnitud,
        MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1, CuentaProduccionOficial = oficial, Habilitada = habilitada,
        CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
    };

    private static DateTimeOffset H(int hora, int minuto = 0) => new(2026, 11, 23, hora, minuto, 0, TimeSpan.FromHours(-3));

    /// <summary>60 minutos (13:00–14:00) de una cámara con la misma cantidad por minuto.</summary>
    private void Minutos(Camara camara, decimal cantidad)
    {
        for (var i = 0; i < 60; i++)
        {
            _context.ConteosCamaraMinuto.Add(new ConteoCamaraMinuto
            {
                Minuto = H(13).AddMinutes(i), CamaraId = camara.CamaraId, Carril = 1, Cantidad = cantidad,
                SegundosMarcha = 60, SegundosParada = 0, Estado = EstadoCarrilCamara.MARCHA, FechaHoraCreacion = H(13)
            });
        }
    }

    /// <summary>Abre el T2 de las dos líneas a las 13:00 con SH 30 y cambia a SH 50 a las 14:00 (cierra el primer tramo).</summary>
    private async Task<(long Tango, long Futura)> TurnosAsync()
    {
        Minutos(_camarasTango[MagnitudProduccion.Mangas], 20);      // 1.200
        Minutos(_camarasTango[MagnitudProduccion.Bolsones], 5);     //   300
        Minutos(_camarasTango[MagnitudProduccion.Pallets], 0.5m);   //    30
        Minutos(_camarasTango[MagnitudProduccion.Paquetes], 7);     //   420 (deshabilitada: no se muestra ni se graba)
        Minutos(_camarasTango[MagnitudProduccion.Rollos], 3);       //   180 (no oficial)
        Minutos(_mangasFutura, 10);                                 //   600
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var tango = await AbrirYCambiarAsync(_tango2, Oper1);
        var futura = await AbrirYCambiarAsync(_futura2, Oper2);
        _reloj = H(14, 30);
        return (tango, futura);
    }

    private async Task<long> AbrirYCambiarAsync(Linea linea, string operador)
    {
        _reloj = H(13);
        var abierto = await _turnos.AbrirAsync(linea.LineaId, operador, OrigenAperturaTurno.LOGIN, _sh30.ProductoMaestroId, true, RolOperario, [linea.LineaId]);
        Assert.True(abierto.IsSuccess, abierto.ErrorMessage);
        var id = abierto.Value!.Turno!.TurnoProduccionId;
        _context.ChangeTracker.Clear();
        _reloj = H(14);
        var cambio = await _turnos.CambiarProductoAsync(id, new CambiarProductoTurnoRequest { ProductoMaestroId = _sh50.ProductoMaestroId },
            operador, RolOperario, [linea.LineaId]);
        Assert.True(cambio.IsSuccess, cambio.ErrorMessage);
        _context.ChangeTracker.Clear();
        return id;
    }

    private async Task<PresupuestoRealDto> PresupuestoAsync(string agrupar = AgrupacionIndicadores.Turno, int? lineaId = null)
    {
        _context.ChangeTracker.Clear();
        var r = await _indicadores.ObtenerProduccionAsync(new IndicadoresProduccionFiltro { Desde = Dia, Hasta = Dia, LineaId = lineaId, Agrupar = agrupar });
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return r.Value!;
    }

    private async Task<IndicadoresTurnoDto> DetalleAsync(long turno)
    {
        _context.ChangeTracker.Clear();
        var r = await _indicadores.ObtenerTurnoAsync(turno);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return r.Value!;
    }

    private async Task<TableroTurnoDto> TableroAsync(long turno, bool soloLectura)
    {
        _context.ChangeTracker.Clear();
        var r = await _tablero.ObtenerAsync(turno, soloLectura);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return r.Value!;
    }

    private static ComparacionProduccionDto De(IEnumerable<ComparacionProduccionDto> lista, string magnitud) => lista.Single(p => p.Magnitud == magnitud);

    [Fact]
    public async Task Lista_SoloCamarasOficialesHabilitadas_EnOrden_PalletsSinObjetivo_YMismosNumerosEnTodasLasPantallas()
    {
        var (tango, futura) = await TurnosAsync();

        var detalle = await DetalleAsync(tango);
        var operador = await TableroAsync(tango, soloLectura: false);
        var gerencial = await TableroAsync(tango, soloLectura: true);
        var pvr = await PresupuestoAsync();
        var fila = pvr.Filas.Single(f => f.TurnoProduccionId == tango);

        // Sólo las oficiales habilitadas, en el orden de MagnitudProduccion.Todas (PAQUETES deshabilitada y ROLLOS no oficial, afuera).
        string[] esperadas = [MagnitudProduccion.Mangas, MagnitudProduccion.Bolsones, MagnitudProduccion.Pallets];
        Assert.Equal(esperadas, detalle.Produccion.Select(p => p.Magnitud));
        Assert.All(detalle.Tramos, t => Assert.Equal(esperadas, t.Magnitudes.Select(m => m.Magnitud)));
        Assert.Equal(esperadas, operador.Produccion.Barras.Select(b => b.Magnitud));
        Assert.Equal(esperadas, pvr.Magnitudes);
        CoherenciaIndicadoresTests.TodoIgual(fila, detalle, operador, gerencial);

        // Objetivo: MANGAS y BOLSONES el suyo (snapshot); PALLETS sin objetivo (el ternario viejo le daba el de bolsones).
        // SH 30 13–14 (60 min) + SH 50 14–21 (420 min): mangas 11.200 × 60/480 + 6.720 × 420/480; bolsones 6.500 y 4.700.
        Assert.Equal(7280m, De(detalle.Produccion, MagnitudProduccion.Mangas).ObjetivoTurno);
        Assert.Equal(4925m, De(detalle.Produccion, MagnitudProduccion.Bolsones).ObjetivoTurno);
        var pallets = De(detalle.Produccion, MagnitudProduccion.Pallets);
        Assert.Null(pallets.Objetivo);
        Assert.Null(pallets.ObjetivoTurno);
        Assert.Null(pallets.Porcentaje);
        Assert.Equal(EstadoIndicador.SinObjetivo, pallets.Estado);
        Assert.Equal(30m, pallets.Real);
        Assert.All(detalle.Tramos, t => Assert.Null(t.Magnitudes.Single(m => m.Magnitud == MagnitudProduccion.Pallets).Objetivo));
        var barraPallets = operador.Produccion.Barras.Single(b => b.Magnitud == MagnitudProduccion.Pallets);
        Assert.Null(barraPallets.ObjetivoTurno);
        Assert.Equal(EstadoIndicador.SinObjetivo, barraPallets.Estado);

        // Reales del tramo cerrado (fila de la cámara al cambiar de producto): mangas 1.200, bolsones 300, pallets 30.
        Assert.Equal(1200m, De(detalle.Produccion, MagnitudProduccion.Mangas).Real);
        Assert.Equal(300m, De(detalle.Produccion, MagnitudProduccion.Bolsones).Real);
        Assert.Equal(De(detalle.Produccion, MagnitudProduccion.Mangas).Porcentaje, detalle.Eficiencia.Porcentaje);
        Assert.False(detalle.Eficiencia.SinCamaraOficial);
    }

    [Fact]
    public async Task Totales_PorMagnitud_SumanLasFilas_YCadaMagnitudSoloConLasLineasQueLaTienen()
    {
        var (tango, futura) = await TurnosAsync();

        var porTurno = await PresupuestoAsync();
        var porDia = await PresupuestoAsync(AgrupacionIndicadores.Dia);
        var filaFutura = porTurno.Filas.Single(f => f.TurnoProduccionId == futura);
        var detalleFutura = await DetalleAsync(futura);
        var detalleTango = await DetalleAsync(tango);

        // Futura 2 sólo tiene mangas: su fila no trae BOLSONES ni PALLETS (no suma objetivo ni "sin datos" a esas magnitudes).
        Assert.Equal([MagnitudProduccion.Mangas], filaFutura.Produccion.Select(p => p.Magnitud));
        Assert.Equal([MagnitudProduccion.Mangas], detalleFutura.Produccion.Select(p => p.Magnitud));

        foreach (var m in porTurno.Magnitudes)
        {
            var filas = porTurno.Filas.Select(f => f.Produccion.FirstOrDefault(p => p.Magnitud == m)).Where(p => p != null).ToList();
            var total = De(porTurno.Total.Produccion, m);
            Assert.Equal(filas.Sum(p => p!.Real ?? 0), total.Real ?? 0);
            Assert.Equal(filas.Where(p => p!.Objetivo != null).Sum(p => p!.Objetivo), total.Objetivo ?? 0);
            // El día (un solo día) y el total por día dan lo mismo que el total por turno.
            Assert.Equal(total.Real, De(porDia.Total.Produccion, m).Real);
            Assert.Equal(total.Objetivo, De(porDia.Total.Produccion, m).Objetivo);
            Assert.Equal(total.Real, De(Assert.Single(porDia.Filas).Produccion, m).Real);
            // Los detalles de los turnos suman lo mismo.
            var detalles = new[] { detalleTango, detalleFutura }.Select(d => d.Produccion.FirstOrDefault(p => p.Magnitud == m)).Where(p => p != null);
            Assert.Equal(total.Real ?? 0, detalles.Sum(p => p!.Real ?? 0));
        }
        Assert.Equal(1800m, De(porTurno.Total.Produccion, MagnitudProduccion.Mangas).Real);    // 1.200 + 600
        Assert.Equal(300m, De(porTurno.Total.Produccion, MagnitudProduccion.Bolsones).Real);   // sólo Tango 2
        Assert.Equal(30m, De(porTurno.Total.Produccion, MagnitudProduccion.Pallets).Real);     // sólo Tango 2
        Assert.Null(De(porTurno.Total.Produccion, MagnitudProduccion.Pallets).Objetivo);
        // El objetivo de bolsones del total es sólo el de Tango 2 (Futura 2 no tiene cámara de bolsones).
        Assert.Equal(De(detalleTango.Produccion, MagnitudProduccion.Bolsones).Objetivo, De(porTurno.Total.Produccion, MagnitudProduccion.Bolsones).Objetivo);
    }

    [Fact]
    public async Task ProduccionOficialDelTramo_SoloDeLasCamarasOficialesHabilitadas()
    {
        var (tango, _) = await TurnosAsync();

        var detalle = await DetalleAsync(tango);
        var cerrado = detalle.Tramos[0].TurnoProduccionProductoId;
        var filas = await _context.ProduccionesTurno.AsNoTracking().Where(p => p.TurnoProduccionProductoId == cerrado).ToListAsync();

        // B1 y el cierre del tramo usan el mismo filtro (GetOficialesAsync con Habilitada): ni PAQUETES (deshabilitada) ni ROLLOS.
        Assert.Equal(
            [MagnitudProduccion.Bolsones, MagnitudProduccion.Mangas, MagnitudProduccion.Pallets],
            filas.Select(f => f.Magnitud).OrderBy(m => m));
        Assert.Equal(30m, filas.Single(f => f.Magnitud == MagnitudProduccion.Pallets).CantidadCamara);
    }

    [Fact]
    public async Task SinCamaraOficialDeMangas_MangasNoSeMuestra_YLaEficienciaQuedaSinDatos()
    {
        var (tango, futura) = await TurnosAsync();
        // La de mangas de Futura 2 deja de estar habilitada (lo mismo da sacarle el tilde de oficial).
        var camara = await _context.Camaras.SingleAsync(c => c.CamaraId == _mangasFutura.CamaraId);
        camara.Habilitada = false;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var detalle = await DetalleAsync(futura);
        var tablero = await TableroAsync(futura, soloLectura: true);
        var pvr = await PresupuestoAsync();
        var fila = pvr.Filas.Single(f => f.TurnoProduccionId == futura);

        Assert.Empty(detalle.Produccion);
        Assert.All(detalle.Tramos, t => Assert.Empty(t.Magnitudes));
        Assert.Equal(EstadoIndicador.SinDatos, detalle.Eficiencia.Estado);
        Assert.True(detalle.Eficiencia.SinCamaraOficial);
        Assert.Null(detalle.Eficiencia.Porcentaje);
        Assert.Null(detalle.VelocidadMetrosMinuto);
        Assert.All(detalle.Tramos, t => Assert.True(t.Eficiencia.SinCamaraOficial));
        Assert.True(tablero.Eficiencia.SinCamaraOficial);
        Assert.Equal(EstadoIndicador.SinDatos, tablero.Eficiencia.Estado);
        Assert.Equal("SIN_DATO", tablero.Eficiencia.Nivel);
        Assert.Empty(tablero.Produccion.Barras);
        Assert.Empty(fila.Produccion);
        Assert.True(fila.Eficiencia.SinCamaraOficial);
        CoherenciaIndicadoresTests.TodoIgual(fila, detalle, tablero);

        // El total sigue con la eficiencia de la línea que sí tiene cámara de mangas (Tango 2).
        var tango2 = await DetalleAsync(tango);
        Assert.Equal(tango2.Eficiencia.Porcentaje, pvr.Total.Eficiencia.Porcentaje);
        Assert.Equal(1200m, pvr.Total.Eficiencia.Real);
        Assert.False(pvr.Total.Eficiencia.SinCamaraOficial);
    }
}
