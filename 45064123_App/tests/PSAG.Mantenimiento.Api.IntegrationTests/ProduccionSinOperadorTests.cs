using ClosedXML.Excel;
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
/// T-1143 (P4) · La producción de la cámara se ve aunque no haya operador ni producto. Tango 2, T1 05–13 del 21/12, cámara
/// oficial de mangas a 20 mangas/min. Contra SQLite o SQL Server (PSAG_TEST_MOTOR), reloj fijo (planta UTC-3).
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class ProduccionSinOperadorTests : IDisposable
{
    private const string Admin = "admin-p4";
    private const string Oper1 = "oper-p4-1";
    private static readonly string[] RolOperario = [RolesSistema.Operario];
    private static readonly DateOnly Dia = new(2026, 12, 21);

    private static readonly TimeZoneInfo ZonaPlanta =
        TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");

    private readonly BaseDePrueba _base;
    private readonly MantenimientoDbContext _context;
    private readonly TurnoProduccionService _turnos;
    private readonly IndicadoresService _indicadores;
    private readonly TableroService _tablero;
    private DateTimeOffset _reloj;

    private readonly Linea _tango2;
    private readonly ProductoMaestro _sh30;
    private readonly Camara _camara;

    public ProduccionSinOperadorTests()
    {
        _base = BaseDePrueba.Crear();
        _context = _base.Context;

        _tango2 = new Linea { Codigo = "T2", Nombre = "TANGO 2", Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _sh30 = new ProductoMaestro { Codigo = "SH 30", Nombre = "SH 30", MetrosPorManga = 30, Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _context.AddRange(_tango2, Turno("T1", "Turno 1", 5, 13, 1), Turno("T2", "Turno 2", 13, 21, 2), Turno("T3", "Turno 3", 21, 5, 3), _sh30);
        _context.SaveChanges();

        _camara = new Camara
        {
            LineaId = _tango2.LineaId, Codigo = "P4-CAM", Nombre = "Cámara mangas", Cuenta = true,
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

    private static DateTimeOffset H(int hora, int minuto = 0, int segundo = 0) => new(2026, 12, 21, hora, minuto, segundo, TimeSpan.FromHours(-3));

    private void Minutos(DateTimeOffset desde, int cantidadMinutos, decimal cantidad, long? turnoProduccionId)
    {
        for (var i = 0; i < cantidadMinutos; i++)
        {
            _context.ConteosCamaraMinuto.Add(new ConteoCamaraMinuto
            {
                Minuto = desde.AddMinutes(i), CamaraId = _camara.CamaraId, Carril = 1, Cantidad = cantidad, TurnoProduccionId = turnoProduccionId,
                SegundosMarcha = 60, SegundosParada = 0, Estado = EstadoCarrilCamara.MARCHA, FechaHoraCreacion = _reloj
            });
        }
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    private decimal SumaCamaraDelTurno(long turnoProduccionId)
    {
        _context.ChangeTracker.Clear();
        return _context.ConteosCamaraMinuto.Where(m => m.TurnoProduccionId == turnoProduccionId).Select(m => m.Cantidad).ToList().Sum();
    }

    /// <summary>El job (SISTEMA) abre el T1 a las 05:00 sin operador ni producto (A.2: el dato de la cámara lo abre).</summary>
    private async Task<long> TurnoDelSistemaAsync()
    {
        _reloj = H(5, 0, 30);
        var tp = await _turnos.AsegurarTurnoAsync(_tango2.LineaId, H(5));
        Assert.NotNull(tp);
        _context.ChangeTracker.Clear();
        return tp!.TurnoProduccionId;
    }

    private async Task<IndicadoresTurnoDto> IndicadoresAsync(long id)
    {
        _context.ChangeTracker.Clear();
        var r = await _indicadores.ObtenerTurnoAsync(id);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return r.Value!;
    }

    private async Task<PresupuestoRealDto> PresupuestoAsync(string agrupar = AgrupacionIndicadores.Turno)
    {
        _context.ChangeTracker.Clear();
        var r = await _indicadores.ObtenerProduccionAsync(new IndicadoresProduccionFiltro { Desde = Dia, Hasta = Dia, LineaId = _tango2.LineaId, Agrupar = agrupar });
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return r.Value!;
    }

    private async Task<decimal?> ExcelRealMangasAsync()
    {
        _context.ChangeTracker.Clear();
        var r = await _indicadores.ExportarProduccionXlsxAsync(new IndicadoresProduccionFiltro { Desde = Dia, Hasta = Dia, LineaId = _tango2.LineaId });
        Assert.True(r.IsSuccess, r.ErrorMessage);
        using var libro = new XLWorkbook(new MemoryStream(r.Value!));
        var hoja = libro.Worksheet("Turnos");
        var col = hoja.Row(PresupuestoRealXlsx.FilaEncabezado).CellsUsed().Single(c => c.GetString() == "Mangas real").Address.ColumnNumber;
        var celda = hoja.Cell(PresupuestoRealXlsx.FilaEncabezado + 1, col);
        return celda.DataType == XLDataType.Number ? (decimal)celda.GetDouble() : null;
    }

    [Fact]
    public async Task TurnoDelSistema_SinProductoNiOperador_SeVeElRealDeLaCamara_SinObjetivo()
    {
        var id = await TurnoDelSistemaAsync();
        Minutos(H(5), 60, 20, id);
        _reloj = H(6);

        var ind = await IndicadoresAsync(id);
        Assert.True(ind.Abierto);
        Assert.True(ind.ACompletar);
        var mangas = Assert.Single(ind.Produccion);
        Assert.Equal((1200m, (decimal?)null, EstadoIndicador.SinObjetivo, true, true, 1200m),
            (mangas.Real!.Value, mangas.Objetivo, mangas.Estado, mangas.Provisorio, mangas.SinProducto, mangas.RealSinProducto!.Value));
        Assert.Equal((EstadoIndicador.SinDatos, true, 1200m), (ind.Eficiencia.Estado, ind.Eficiencia.SinProducto, ind.Eficiencia.Real!.Value));
        Assert.Null(ind.VelocidadMetrosMinuto);
        Assert.Equal(SumaCamaraDelTurno(id), mangas.Real);

        // Tablero gerencial: abierto sin operador, con producción, eficiencia sin datos (sin producto) y mangas/min.
        _context.ChangeTracker.Clear();
        var t = (await _tablero.ObtenerAsync(id, soloLectura: true)).Value!;
        Assert.True(t.SinOperador);
        var barra = Assert.Single(t.Produccion.Barras);
        Assert.Equal((1200m, true, EstadoIndicador.SinObjetivo), (barra.Real!.Value, barra.SinProducto, barra.Estado));
        Assert.True(t.Eficiencia.SinProducto);
        Assert.Equal((VelocidadTableroDto.UnidadMangas, 0m, 20m), (t.Velocidad.Unidad, t.Velocidad.Referencia, t.Velocidad.Promedio!.Value));
        Assert.Equal(1200m, t.MangasPorHora.Sum(h => h.Real));

        // Presupuesto vs. real: la fila y el total suman el real; el objetivo no.
        var p = await PresupuestoAsync();
        var fila = Assert.Single(p.Filas);
        Assert.Equal((1200m, (decimal?)null, true), (fila.Produccion[0].Real!.Value, fila.Produccion[0].Objetivo, fila.Eficiencia.SinProducto));
        Assert.Equal((1200m, (decimal?)null), (p.Total.Produccion[0].Real!.Value, p.Total.Produccion[0].Objetivo));
        var porProducto = await PresupuestoAsync(AgrupacionIndicadores.Producto);
        Assert.Equal(1200m, porProducto.Filas.Single(f => f.Clave == "0").Produccion[0].Real);
        Assert.Equal(1200m, await ExcelRealMangasAsync());
    }

    [Fact]
    public async Task OperarioEntraTarde_DesdeAhora_ElRealIncluyeDesdeElInicio_YLaFilaOficialTambien()
    {
        var id = await TurnoDelSistemaAsync();
        Minutos(H(5), 20, 20, id);                      // 05:00–05:20 sin producto ni operador

        _reloj = H(5, 20);
        var r = await _turnos.AbrirAsync(_tango2.LineaId, Oper1, OrigenAperturaTurno.LOGIN, _sh30.ProductoMaestroId, true, RolOperario,
            [_tango2.LineaId], "AHORA", null);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.Equal(id, r.Value!.Turno!.TurnoProduccionId);
        Minutos(H(5, 20), 40, 20, id);                  // 05:20–06:00 con SH 30

        _reloj = H(6);
        var ind = await IndicadoresAsync(id);
        var tramo = Assert.Single(ind.Tramos);
        Assert.Equal(H(5, 20), tramo.Desde);
        var mangas = ind.Produccion.Single();
        Assert.Equal(1200m, mangas.Real);               // desde las 05:00 (asignado al tramo), no 800
        Assert.Equal(SumaCamaraDelTurno(id), mangas.Real);
        Assert.False(mangas.SinProducto);
        Assert.Null(mangas.RealSinProducto);
        Assert.Equal(EstadoIndicador.Ok, ind.Eficiencia.Estado);
        Assert.Equal(1400m, ind.Eficiencia.Objetivo);    // 11.200 × 60 / 480 (T-805: el hueco ya iba al tramo)
        Assert.Equal(600m, ind.VelocidadMetrosMinuto);  // 20 mangas × 30 m

        // Cierre del turno (13:00): fila CAMARA con TODOS los minutos (desde 05:00), cobertura 100 %.
        Minutos(H(6), 419, 20, id);                     // falta el 12:59: llega tarde (B1)
        _reloj = H(13);
        Assert.Equal(1, (await _turnos.ProcesarAsync(_reloj)).Cerrados);
        _context.ChangeTracker.Clear();
        var filas = await _context.ProduccionesTurno.Where(f => f.TurnoProduccionProducto.TurnoProduccionId == id).ToListAsync();
        var oficial = Assert.Single(filas);
        Assert.Equal((EstadoValidacionProduccion.PENDIENTE, 9580m, 479), (oficial.EstadoValidacion, oficial.CantidadOficial!.Value, oficial.MinutosConDatos!.Value));

        // B1: el minuto tardío entra con la misma ventana.
        _reloj = H(13, 1);
        Minutos(H(12, 59), 1, 20, id);
        Assert.Equal(1, (await _turnos.ProcesarAsync(_reloj)).ProduccionesRecalculadas);
        _context.ChangeTracker.Clear();
        var vigente = (await _context.ProduccionesTurno.Where(f => f.TurnoProduccionProducto.TurnoProduccionId == id && f.AnuladoPorId == null).ToListAsync()).Single();
        Assert.Equal((9600m, 480), (vigente.CantidadOficial!.Value, vigente.MinutosConDatos!.Value));

        // Coherencia: detalle = Presupuesto vs. real (fila y total) = suma de CAM_ConteosMinuto del turno = Excel.
        var cerrado = await IndicadoresAsync(id);
        var p = await PresupuestoAsync();
        var suma = SumaCamaraDelTurno(id);
        Assert.Equal(9600m, suma);
        Assert.Equal(suma, cerrado.Produccion.Single().Real);
        Assert.Equal(suma, p.Filas.Single(f => f.TurnoProduccionId == id).Produccion.Single().Real);
        Assert.Equal(suma, p.Total.Produccion.Single().Real);
        Assert.Equal(suma, await ExcelRealMangasAsync());
        Assert.Equal(85.7m, cerrado.Eficiencia.Porcentaje);   // 9.600 / 11.200
    }

    [Fact]
    public async Task TurnoAbierto_TramoCerradoSinSiguiente_ElHuecoDelFinalSeVeComoParcial()
    {
        var id = await TurnoDelSistemaAsync();
        _reloj = H(5);
        var r = await _turnos.AbrirAsync(_tango2.LineaId, Oper1, OrigenAperturaTurno.LOGIN, _sh30.ProductoMaestroId, true, RolOperario,
            [_tango2.LineaId], "INICIO", null);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Minutos(H(5), 120, 20, id);
        // El tramo se corta a las 06:00 (sin producto después, p. ej. corrección); la cámara sigue contando hasta las 07:00.
        _context.ChangeTracker.Clear();
        var tramo = await _context.Set<TurnoProduccionProducto>().SingleAsync(p => p.TurnoProduccionId == id && p.AnuladoPorId == null);
        tramo.Hasta = H(6);
        tramo.Producciones.Add(new ProduccionTurno
        {
            Magnitud = MagnitudProduccion.Mangas, CantidadCamara = 1200, MinutosConDatos = 60, CantidadOficial = 1200,
            Origen = OrigenProduccionTurno.CAMARA, EstadoValidacion = EstadoValidacionProduccion.PENDIENTE,
            RegistradoPorUsuarioId = TurnoProduccionService.UsuarioSistema, FechaHoraRegistro = H(6)
        });
        _context.SaveChanges();

        _reloj = H(7);
        var ind = await IndicadoresAsync(id);
        var mangas = ind.Produccion.Single();
        Assert.Equal(2400m, mangas.Real);                // 1.200 oficial + 1.200 del hueco (parcial)
        Assert.True(mangas.Provisorio);
        Assert.Equal(EstadoRealProduccion.Parcial, ind.Tramos.Single().Magnitudes.Single().EstadoReal);
    }
}
