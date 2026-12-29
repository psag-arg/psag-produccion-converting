using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.Dashboard;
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
/// T-770 iteración 2 · Los 4 bloques del tablero (TableroService contra SQLite o SQL Server, reloj movible, planta UTC-3).
/// Turno 2 del 19/11 (13–21) en Tango 2: SH 30 (30 m/manga, 11.200 mangas y 6.500 bolsones por turno) de 13 a 16 y SH 50
/// (50 m/manga, 6.720 y 4.700) desde las 16; "ahora" 17:00.
/// <list type="bullet">
/// <item>Eficiencia: aguja contra el objetivo a la hora (5.040) con los cortes 65/85; objetivo del turno completo 8.400.</item>
/// <item>Producción: mangas contra 8.400; bolsones sin cámara = "Sin datos" (nunca 0 %).</item>
/// <item>Velocidad: 600 m/min con SH 30, parada en 0, 650 m/min con SH 50, minutos sin fila = null.</item>
/// <item>Detenciones: por tipo del maestro, programadas aparte, pendientes con los minutos de la parada de cámara.</item>
/// </list>
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class TableroIndicadoresTests : IDisposable
{
    private const string Admin = "admin-t770-2";
    private const string Oper1 = "oper-t770-2";
    private static readonly string[] RolOperario = [RolesSistema.Operario];

    private static readonly TimeZoneInfo ZonaPlanta =
        TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");

    private readonly BaseDePrueba _base;
    private readonly MantenimientoDbContext _context;
    private readonly UnitOfWork _unitOfWork;
    private readonly TurnoProduccionService _turnos;
    private readonly TableroService _tablero;
    private DateTimeOffset _reloj;

    private readonly Linea _tango2;
    private readonly ProductoMaestro _sh30;
    private readonly ProductoMaestro _sh50;
    private readonly Camara _camaraMangas;
    private readonly TipoFalla _proceso;
    private readonly TipoFalla _equipo;
    private readonly TipoFalla _programada;

    public TableroIndicadoresTests()
    {
        _base = BaseDePrueba.Crear();
        _context = _base.Context;

        _tango2 = new Linea { Codigo = "T2", Nombre = "Tango 2", Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _sh30 = Producto("HIGIENICO SH 30 MTS X 4", 30, 1);
        _sh50 = Producto("HIGIENICO SH 50 MTS X 4", 50, 2);
        _proceso = Tipo("FP", "FALLA PROCESO", 1, true);
        _equipo = Tipo("FE", "FALLA EQUIPO", 2, true);
        _programada = Tipo("PP", "PARADA PROGRAMADA", 3, false);
        _context.AddRange(_tango2, Turno("T1", "Turno 1", 5, 13, 1), Turno("T2", "Turno 2", 13, 21, 2), Turno("T3", "Turno 3", 21, 5, 3),
            _sh30, _sh50, _proceso, _equipo, _programada, new TipoFalla { Codigo = "VJ", Nombre = "VIEJO", Orden = 9, Activo = false, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin });
        _context.SaveChanges();

        var desde = new DateOnly(2026, 11, 1);
        _camaraMangas = new Camara
        {
            LineaId = _tango2.LineaId, Codigo = "T770-CAM-10", Nombre = "Cámara 10 mangas", Cuenta = true,
            Magnitud = MagnitudProduccion.Mangas, MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1,
            CuentaProduccionOficial = true, Habilitada = true, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
        };
        _context.AddRange(
            _camaraMangas,
            new ParametroLineaProducto { LineaId = _tango2.LineaId, ProductoMaestroId = _sh30.ProductoMaestroId, VigenteDesde = desde, MangasObjetivoTurno = 11200, BolsonesObjetivoTurno = 6500 },
            new ParametroLineaProducto { LineaId = _tango2.LineaId, ProductoMaestroId = _sh50.ProductoMaestroId, VigenteDesde = desde, MangasObjetivoTurno = 6720, BolsonesObjetivoTurno = 4700 },
            new OperadorLinea { UsuarioId = Oper1, LineaId = _tango2.LineaId, FechaAsignacion = desde.ToDateTime(TimeOnly.MinValue), AsignadoPorUsuarioId = Admin });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        _reloj = H(13);
        _unitOfWork = new UnitOfWork(_context);
        _turnos = new TurnoProduccionService(_unitOfWork, ZonaPlanta, new TurnosProduccionOpciones(),
            NullLogger<TurnoProduccionService>.Instance, () => _reloj);
        _tablero = new TableroService(_unitOfWork, new IndicadoresService(_unitOfWork, ZonaPlanta, () => _reloj), ZonaPlanta, () => _reloj);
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

    private static TipoFalla Tipo(string codigo, string nombre, int orden, bool cuenta) => new()
    {
        Codigo = codigo, Nombre = nombre, Orden = orden, CuentaParaIndicadores = cuenta, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
    };

    private static DateTimeOffset H(int hora, int minuto = 0) => new(2026, 11, 19, hora, minuto, 0, TimeSpan.FromHours(-3));

    private void Minutos(DateTimeOffset desde, int cantidadMinutos, decimal cantidad, short segundosMarcha = 60)
    {
        for (var i = 0; i < cantidadMinutos; i++)
        {
            _context.ConteosCamaraMinuto.Add(new ConteoCamaraMinuto
            {
                Minuto = desde.AddMinutes(i), CamaraId = _camaraMangas.CamaraId, Carril = 1, Cantidad = cantidad,
                SegundosMarcha = segundosMarcha, SegundosParada = (short)(60 - segundosMarcha),
                Estado = segundosMarcha > 0 ? EstadoCarrilCamara.MARCHA : EstadoCarrilCamara.PARADA, FechaHoraCreacion = desde
            });
        }
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    private Detencion Det(string codigo, long turno, TipoFalla? tipo, int minutos) => new()
    {
        Codigo = codigo, LineaId = _tango2.LineaId, TurnoProduccionId = turno, TipoFallaId = tipo?.TipoFallaId,
        MinutosDeclarados = minutos, MinutosEfectivos = minutos, OrigenTiempo = OrigenTiempo.DECLARADO, Descripcion = "Prueba T-770",
        EstadoActual = EstadoDetencion.REGISTRADA, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
    };

    private Detencion Pendiente(string codigo, long turno, DateTimeOffset parada, DateTimeOffset? arranque) => new()
    {
        Codigo = codigo, LineaId = _tango2.LineaId, TurnoProduccionId = turno, FechaHoraParada = parada, FechaHoraArranqueDetectada = arranque,
        OrigenTiempo = OrigenTiempo.CALCULADO, MinutosEfectivos = 0, Descripcion = string.Empty,
        EstadoActual = EstadoDetencion.PENDIENTE_JUSTIFICACION, OrigenRegistro = OrigenRegistroDetencion.CAMARA,
        IdentificadorParadaCamara = codigo, CamaraId = _camaraMangas.CamaraId, CreadoPorUsuarioId = "SISTEMA", ModificadoPorUsuarioId = "SISTEMA"
    };

    /// <summary>Turno 2 con SH 30 de 13 a 16 y SH 50 desde las 16; cámara, detenciones; reloj 17:00.</summary>
    private async Task<long> TurnoConDatosAsync()
    {
        Minutos(H(13), 60, 20);          // 13:00–14:00 SH 30: 20 mangas/min = 600 m/min
        Minutos(H(14), 10, 0, 0);        // 14:00–14:10 parada (filas en 0)
        Minutos(H(14, 10), 110, 20);     // 14:10–16:00
        Minutos(H(16), 30, 13);          // 16:00–16:30 SH 50: 13 mangas/min = 650 m/min
        // 16:30–16:35 sin filas (cámara sin datos)
        Minutos(H(16, 35), 25, 13);      // 16:35–17:00

        _reloj = H(13);
        var abierto = await _turnos.AbrirAsync(_tango2.LineaId, Oper1, OrigenAperturaTurno.LOGIN, _sh30.ProductoMaestroId, true, RolOperario, [_tango2.LineaId]);
        Assert.True(abierto.IsSuccess, abierto.ErrorMessage);
        var turno = abierto.Value!.Turno!.TurnoProduccionId;
        _reloj = H(16);
        var cambio = await _turnos.CambiarProductoAsync(turno, new CambiarProductoTurnoRequest { ProductoMaestroId = _sh50.ProductoMaestroId },
            Oper1, RolOperario, [_tango2.LineaId]);
        Assert.True(cambio.IsSuccess, cambio.ErrorMessage);
        _context.ChangeTracker.Clear();

        _context.Detenciones.AddRange(
            Det("DET-T770-P1", turno, _proceso, 12),
            Det("DET-T770-P2", turno, _proceso, 8),
            Det("DET-T770-E1", turno, _equipo, 5),
            Det("DET-T770-PP", turno, _programada, 30),
            Pendiente("DET-T770-PEN1", turno, H(14), H(14, 10)),   // la cámara la vio arrancar: 10 min
            Pendiente("DET-T770-PEN2", turno, H(16, 50), null));   // sigue parada: hasta ahora
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
        _reloj = H(17);
        return turno;
    }

    private async Task<TableroTurnoDto> TableroAsync(long turno)
    {
        _context.ChangeTracker.Clear();
        var r = await _tablero.ObtenerAsync(turno, soloLectura: false);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        return r.Value!;
    }

    /// <summary>
    /// T-1218 · Conteo provisional (minuto en curso) en el tablero del turno ABIERTO: suma a la cantidad (real, eficiencia,
    /// mangas por hora) lo que todavía no está en la base; un minuto que ya está en la base gana (sin doble conteo); al llegar
    /// el minuto cerrado los totales son los mismos con y sin parciales; la velocidad (por minuto de corrida, T-1251) no cambia; nada va a
    /// la base. Turno cerrado: no toma parciales.
    /// </summary>
    [Fact]
    public async Task T1218_Parcial_TableroDelTurnoAbierto_ReemplazadoAlCerrarElMinuto_SinDobleConteo()
    {
        var turno = await TurnoConDatosAsync();
        var parciales = new ParcialesConteo(() => _reloj);
        var conParciales = new TableroService(_unitOfWork, new IndicadoresService(_unitOfWork, ZonaPlanta, () => _reloj), ZonaPlanta, () => _reloj, parciales);
        async Task<TableroTurnoDto> Con()
        {
            _context.ChangeTracker.Clear();
            var r = await conParciales.ObtenerAsync(turno, soloLectura: false);
            Assert.True(r.IsSuccess, r.ErrorMessage);
            return r.Value!;
        }

        _reloj = H(17).AddSeconds(40);
        var sin = await TableroAsync(turno);
        var filasAntes = await _context.ConteosCamaraMinuto.CountAsync();
        // El servicio manda: 16:59 (ya en la base con 13: se ignora) y 17:00 en curso con 9 mangas.
        parciales.Guardar(_camaraMangas.CamaraId,
            [new MinutoConteo(_camaraMangas.CamaraId, H(16, 59), 99, 60), new MinutoConteo(_camaraMangas.CamaraId, H(17), 9, 40)]);
        var con = await Con();

        Assert.Equal(sin.Eficiencia.Real + 9, con.Eficiencia.Real);
        Assert.Equal(con.Eficiencia.Real, con.Produccion.Barras.Single().Real);
        Assert.True(con.Eficiencia.Porcentaje > sin.Eficiencia.Porcentaje);
        var hora17 = con.MangasPorHora.Single(h => h.Hora == H(17));
        Assert.Equal(9m, hora17.Real);
        Assert.Equal(sin.MangasPorHora.Where(h => h.Hora < H(17)).Select(h => h.Real), con.MangasPorHora.Where(h => h.Hora < H(17)).Select(h => h.Real));
        // La velocidad sigue con los minutos cerrados (T-1115).
        Assert.Equal(sin.Velocidad.MetrosPorMinuto, con.Velocidad.MetrosPorMinuto);
        Assert.Equal(sin.Velocidad.Actual, con.Velocidad.Actual);
        Assert.Equal(sin.Velocidad.Promedio, con.Velocidad.Promedio);
        // Nada en la base.
        Assert.Equal(filasAntes, await _context.ConteosCamaraMinuto.CountAsync());

        // Llega el minuto cerrado (13, el oficial): el parcial de ese minuto se ignora; con y sin parciales, lo mismo.
        Minutos(H(17), 1, 13);
        _reloj = H(17, 1).AddSeconds(5);
        var oficialSin = await TableroAsync(turno);
        var oficialCon = await Con();
        Assert.Equal(sin.Eficiencia.Real + 13, oficialCon.Eficiencia.Real);
        Assert.Equal(oficialSin.Eficiencia.Real, oficialCon.Eficiencia.Real);
        Assert.Equal(oficialSin.Eficiencia.Porcentaje, oficialCon.Eficiencia.Porcentaje);
        Assert.Equal(oficialSin.MangasPorHora.Select(h => h.Real), oficialCon.MangasPorHora.Select(h => h.Real));

        // Turno cerrado: no toma parciales aunque haya uno de un minuto del turno sin fila.
        _reloj = H(21, 5);
        Assert.Equal(1, await _turnos.CerrarVencidosAsync(H(21, 5)));
        _reloj = H(21, 5).AddSeconds(10);
        parciales.Guardar(_camaraMangas.CamaraId, [new MinutoConteo(_camaraMangas.CamaraId, H(20, 59), 50, 60)]);
        var cerradoCon = await Con();
        var cerradoSin = await TableroAsync(turno);
        Assert.False(cerradoCon.Abierto);
        Assert.Equal(cerradoSin.Eficiencia.Real, cerradoCon.Eficiencia.Real);
        Assert.Equal(cerradoSin.MangasPorHora.Select(h => h.Real), cerradoCon.MangasPorHora.Select(h => h.Real));
    }

    /// <summary>
    /// T-1218 · POST api/conteo-camara/parcial: valida, guarda en memoria (nada en la base) y devuelve el turno ABIERTO de la
    /// línea para avisarle al tablero; sin turno abierto, null (un turno cerrado no recibe parciales ni avisos).
    /// </summary>
    [Fact]
    public async Task T1218_ServicioParcial_SoloAvisaAlTurnoAbierto_YNoEscribeEnLaBase()
    {
        var parciales = new ParcialesConteo(() => _reloj);
        var servicio = new ParcialConteoCamaraService(_unitOfWork, parciales, () => _reloj);
        PSAG.Mantenimiento.Application.DTOs.ConteoCamara.ParcialConteoCamaraRequest Pedido(string camara, DateTimeOffset minuto) => new()
        {
            Camara = camara,
            Minutos = [new() { Minuto = minuto, Carril = 1, Cantidad = 7, SegundosMarcha = 30, SegundosSinSenal = 30, Estado = "MARCHA" }]
        };

        _reloj = H(12, 30);
        var sinTurno = await servicio.GuardarAsync(Pedido("t770-cam-10", H(12, 30)));
        Assert.True(sinTurno.IsSuccess, sinTurno.ErrorMessage);
        Assert.Null(sinTurno.Value);

        var turno = await TurnoConDatosAsync();                      // abre el turno (13 a 21); reloj 17:00
        _reloj = H(17).AddSeconds(30);
        parciales.RecordarTurno(_tango2.LineaId, null);              // (caché de 20 s del "sin turno" de arriba)
        _reloj = _reloj.AddSeconds(21);
        var abierto = await servicio.GuardarAsync(Pedido("T770-CAM-10", H(17)));
        Assert.Equal(turno, abierto.Value);
        Assert.Equal("VALIDATION", (await servicio.GuardarAsync(Pedido("NO-EXISTE", H(17)))).ErrorCode);
        Assert.Equal("VALIDATION", (await servicio.GuardarAsync(Pedido("T770-CAM-10", H(16)))).ErrorCode);   // > 10 min atrás
        var h17 = H(17);
        Assert.Equal(0, await _context.ConteosCamaraMinuto.CountAsync(m => m.Minuto >= h17));
        Assert.Equal(7m, parciales.Completar([], [_camaraMangas.CamaraId], H(17), H(18)).Single().Cantidad);
    }

    [Fact]
    public async Task Eficiencia_AgujaContraElObjetivoALaHora_ConLosCortesNuevos_YElObjetivoDelTurno()
    {
        var t = await TableroAsync(await TurnoConDatosAsync());
        var e = t.Eficiencia;

        // Objetivo a la hora: SH 30 3 h (4.200) + SH 50 1 h (840); del turno completo: 4.200 + SH 50 5 h (4.200)
        Assert.Equal(5040m, e.ObjetivoALaHora);
        Assert.Equal(8400m, e.ObjetivoTurno);
        Assert.Equal(t.Indicadores.Mangas.Real, e.Real);
        Assert.Equal(t.Indicadores.Eficiencia.Porcentaje, e.Porcentaje);
        Assert.Equal("OK", e.Estado);
        Assert.Equal(65m, e.UmbralRojo);
        Assert.Equal(85m, e.UmbralVerde);
        Assert.Equal(TableroIndicadoresReglas.NivelEficiencia(e.Porcentaje), e.Nivel);
        Assert.InRange(e.Porcentaje!.Value, 65m, 85m);            // ~81 %: con los cortes viejos (95/85) era rojo
        Assert.Equal("AMARILLO", e.Nivel);
        Assert.Equal(TableroIndicadoresReglas.Porcentaje(e.Real, 8400m), e.PorcentajeTurno);
    }

    [Fact]
    public async Task Produccion_MangasContraElObjetivoDelTurno_YBolsonesSinCamaraSinDatos()
    {
        var t = await TableroAsync(await TurnoConDatosAsync());
        var p = t.Produccion;

        Assert.Equal(_sh50.Nombre, p.ProductoNombre);
        Assert.Equal([_sh30.Nombre, _sh50.Nombre], p.Productos);

        // T-1143 (punto 4): una barra por magnitud con cámara oficial; la línea sólo tiene la de mangas.
        var mangas = Assert.Single(p.Barras);
        Assert.Equal("MANGAS", mangas.Magnitud);
        Assert.Equal(8400m, mangas.ObjetivoTurno);
        Assert.Equal(5040m, mangas.ObjetivoALaHora);
        Assert.Equal("OK", mangas.Estado);
        Assert.NotNull(mangas.Real);
        Assert.Equal(TableroIndicadoresReglas.Porcentaje(mangas.Real, 8400m), mangas.PorcentajeTurno);
        Assert.Equal("AMARILLO", mangas.Nivel);

        // Bolsones sin cámara oficial: no hay barra (antes: objetivo 5.375 y "Sin datos"). El campo obsoleto, sin datos.
#pragma warning disable CS0618
        Assert.Null(p.Bolsones.ObjetivoTurno);
        Assert.Null(p.Bolsones.Real);
        Assert.Equal("SIN_DATOS", p.Bolsones.Estado);
        Assert.Equal("SIN_DATO", p.Bolsones.Nivel);
        Assert.Equal(8400m, p.Mangas.ObjetivoTurno);
#pragma warning restore CS0618
    }

    [Fact]
    public async Task Velocidad_PorMinuto_DosProductosDeDistintoMetraje_ParadaEnCero_YHuecoSinDatos()
    {
        var t = await TableroAsync(await TurnoConDatosAsync());
        var v = t.Velocidad;

        Assert.Equal(H(13), v.Desde);
        Assert.Equal(H(13), v.EjeDesde);
        Assert.Equal(H(21), v.EjeHasta);
        Assert.Equal(240, v.MetrosPorMinuto.Count);               // 13:00 a 17:00
        Assert.Equal(600m, v.MetrosPorMinuto[0]);                 // SH 30: 20 × 30
        Assert.All(v.MetrosPorMinuto.Skip(60).Take(10), x => Assert.Equal(0m, x));   // parada 14:00–14:10 en 0
        Assert.Equal(600m, v.MetrosPorMinuto[70]);
        Assert.Equal(650m, v.MetrosPorMinuto[180]);               // 16:00 ya es SH 50: 13 × 50
        Assert.All(v.MetrosPorMinuto.Skip(210).Take(5), x => Assert.Null(x));        // 16:30–16:35 sin datos
        Assert.Equal(650m, v.MetrosPorMinuto[239]);
        Assert.Equal(650m, v.Actual);
        Assert.Equal(700m, v.Referencia);                         // T-1216: SH 50 6.720 × 50 ÷ 480 (ya no 670 fijo)
        Assert.False(v.FaltaMetraje);
        Assert.Equal([30m, 50m], v.Tramos.Select(x => x.MetrosPorManga!.Value));
        Assert.Equal(t.Indicadores.VelocidadMetrosMinuto, v.Promedio);

        // T-1115 / T-779 hija: un rango por minuto de corrida; la parada y el cambio de producto cortan; el hueco sin datos no es segmento.
        Assert.Equal((H(13), 60, false), (v.Rangos[0].Desde, v.Rangos.TakeWhile(r => !r.Parada).Sum(r => r.Minutos), v.Rangos[0].Parada));
        var parada = Assert.Single(v.Rangos, r => r.Parada);
        Assert.Equal((H(14), 10, 0m), (parada.Desde, parada.Minutos, parada.MetrosPorMinuto));
        Assert.Contains(v.Rangos, r => r.Desde == H(16) && !r.Parada);                   // el cambio de producto empieza un rango
        Assert.DoesNotContain(v.Rangos, r => r.Desde < H(16, 35) && r.Desde.AddMinutes(r.Minutos) > H(16, 30));
        Assert.All(v.Rangos.Where(r => !r.Parada), r => Assert.Equal(1, r.Minutos));
        Assert.Equal(650m, v.Rangos[^1].MetrosPorMinuto);
    }

    [Fact]
    public async Task Velocidad_PorMinutoDeCorrida_MinutosParciales_YLaMediaEsLaMismaEnTodosLados()
    {
        // 13:00-13:09 corre 22 y 23 alternados (SH 30); 13:10 corre 20 s (7 mangas) y para; 13:11-13:14 parada;
        // 13:15 arranca a los 30 s (11 mangas); 13:16-13:20 corre 22.
        for (var i = 0; i < 10; i++)
            Minutos(H(13, i), 1, i % 2 == 0 ? 22 : 23);
        Minutos(H(13, 10), 1, 7, 20);
        Minutos(H(13, 11), 4, 0, 0);
        Minutos(H(13, 15), 1, 11, 30);
        Minutos(H(13, 16), 5, 22);
        _reloj = H(13);
        var abierto = await _turnos.AbrirAsync(_tango2.LineaId, Oper1, OrigenAperturaTurno.LOGIN, _sh30.ProductoMaestroId, true, RolOperario, [_tango2.LineaId]);
        Assert.True(abierto.IsSuccess, abierto.ErrorMessage);
        _context.ChangeTracker.Clear();
        _reloj = H(13, 21);

        var t = await TableroAsync(abierto.Value!.Turno!.TurnoProduccionId);
        var v = t.Velocidad;

        // Corrida 1: 11 min (10 completos + 20 s) → 11 rangos de 1; parada 4 min; corrida 2: 6 min (30 s + 5) → 6 rangos de 1
        Assert.Equal(Enumerable.Range(0, 11).Select(i => $"13:{i:00} 1 R").Append("13:11 4 P").Concat(Enumerable.Range(15, 6).Select(i => $"13:{i:00} 1 R")),
            v.Rangos.Select(r => $"{r.Desde:HH:mm} {r.Minutos} {(r.Parada ? "P" : "R")}"));
        Assert.Equal(660m, v.Rangos[0].MetrosPorMinuto);                 // 22 × 30 ÷ 1
        Assert.Equal(690m, v.Rangos[1].MetrosPorMinuto);                 // 23 × 30 ÷ 1
        Assert.Equal(0.33m, v.Rangos[10].MinutosCorrida);                // 13:10: 20 s de marcha
        Assert.Equal(630m, v.Rangos[10].MetrosPorMinuto);                // 7 × 30 ÷ (20/60): el minuto parcial cuenta sus segundos
        Assert.Equal(0m, v.Rangos[11].MetrosPorMinuto);                  // la parada en 0
        Assert.Equal(0.5m, v.Rangos[12].MinutosCorrida);                 // 13:15: arranca a los 30 s
        Assert.Equal(660m, v.Rangos[12].MetrosPorMinuto);                // 11 × 30 ÷ 0,5
        Assert.Equal(660m, v.Rangos[^1].MetrosPorMinuto);
        Assert.Equal(660m, v.Actual);                                    // "Ahora" = el último minuto de corrida
        // Serie minuto a minuto: cada minuto con su velocidad (con rangos de 3 eran escalones 670/670/670)
        Assert.Equal([660m, 690m, 660m], v.MetrosPorMinuto.Take(3));
        // Media = Σ mangas de corrida × 30 ÷ minutos de corrida (15 min + 20 s + 30 s), la misma en indicadores y en el tablero
        var mangas = 5 * 22 + 5 * 23 + 7 + 11 + 5 * 22;
        Assert.Equal(Math.Round(mangas * 30m / (15m + 50m / 60m), 1, MidpointRounding.AwayFromZero), v.Promedio);   // 668,8
        Assert.Equal(t.Indicadores.VelocidadMetrosMinuto, v.Promedio);
        Assert.Equal(15.8m, t.Indicadores.Tramos[0].MinutosCorrida);
        Assert.Equal(16, t.Indicadores.Tramos[0].MinutosMarcha);
    }

    [Fact]
    public async Task Detenciones_PorTipo_TotalYPendientesDesdeLaParadaDeCamara()
    {
        var turno = await TurnoConDatosAsync();
        var d = (await TableroAsync(turno)).DetencionesPorTipo;

        Assert.Equal(["FALLA PROCESO|20|2", "FALLA EQUIPO|5|1", "PARADA PROGRAMADA|30|1", "Sin declarar|20|2"],
            d.Barras.Select(b => $"{b.Nombre}|{b.Minutos}|{b.Cantidad}"));
        Assert.True(d.Barras.Single(b => b.Nombre == "Sin declarar").SinDeclarar);
        Assert.False(d.Barras.Single(b => b.Nombre == "PARADA PROGRAMADA").Cuenta);
        // Pendientes: 14:00→14:10 (arranque detectado) + 16:50→17:00 (sigue parada, hasta ahora)
        Assert.Equal(20, d.MinutosPendientes);
        Assert.Equal(2, d.CantidadPendientes);
        Assert.Equal(45, d.MinutosTotal);          // 20 + 5 + 20 pendientes; la programada (30) va aparte
        Assert.Equal(30, d.MinutosNoCuentan);

        // Una hora después sigue parada: los pendientes crecen con el reloj
        _reloj = H(18);
        Assert.Equal(80, (await TableroAsync(turno)).DetencionesPorTipo.MinutosPendientes);

        // Turno automático: el turno de máquina cierra a las 21 (no antes). La que sigue parada se corta ahí: su parte en este
        // turno va hasta las 21 (16:50→21:00 = 250) y lo que sigue es otra detención, en el T3.
        _reloj = H(21, 5);
        Assert.Equal(1, await _turnos.CerrarVencidosAsync(H(21, 5)));
        _reloj = H(22);
        var cerrado = await TableroAsync(turno);
        Assert.False(cerrado.Abierto);
        Assert.Equal(260, cerrado.DetencionesPorTipo.MinutosPendientes);
    }

    [Fact]
    public async Task Detenciones_CuatroCifras_ConDatosMixtos()
    {
        var turno = await TurnoConDatosAsync();
        // Una detención manual declarada sin tipo todavía (cuenta) y paradas de cámara: 1 real y 3 microcortes (40 + 70 + 50 s)
        _context.Detenciones.Add(Det("DET-T770-MAN", turno, null, 4));
        _context.ParadasCamara.AddRange(
            Parada(turno, H(14), 600, "T770C-REAL", supera: true),
            Parada(turno, H(15), 40, "T770C-MC1", supera: false),
            Parada(turno, H(15, 30), 70, "T770C-MC2", supera: false),
            Parada(turno, H(16, 10), 50, "T770C-MC3", supera: false));
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var t = await TableroAsync(turno);
        var c = t.CifrasDetenciones;
        Assert.Equal((2, 20), (c.Pendientes.Cantidad, c.Pendientes.Minutos));       // 14:00→14:10 + 16:50→17:00 (desde la parada de cámara)
        Assert.Equal((4, 29), (c.Declaradas.Cantidad, c.Declaradas.Minutos));       // 12 + 8 + 5 + 4 (sin tipo); la programada no
        Assert.Equal((6, 49), (c.Totales.Cantidad, c.Totales.Minutos));             // declaradas + pendientes
        Assert.Equal((3, 3), (c.Microcortes.Cantidad, c.Microcortes.Minutos));      // 160 s; no suman en totales
        Assert.Equal((1, 30), (c.Programadas.Cantidad, c.Programadas.Minutos));     // aparte
        Assert.Equal(t.DetencionesPorTipo.MinutosTotal, c.Totales.Minutos);
        Assert.Equal(t.Microcortes.Cantidad, c.Microcortes.Cantidad);
        Assert.Equal(t.PendientesDeclarar.Count, c.Pendientes.Cantidad);

        // Al declarar una pendiente pasa de Pendientes a Declaradas; Totales igual en cantidad
        var pen = _context.Detenciones.Single(d => d.Codigo == "DET-T770-PEN1");
        pen.EstadoActual = EstadoDetencion.REGISTRADA;
        pen.TipoFallaId = _equipo.TipoFallaId;
        pen.MinutosDeclarados = pen.MinutosEfectivos = 11;
        pen.OrigenTiempo = OrigenTiempo.DECLARADO;
        pen.Descripcion = "Declarada en la prueba";
        _context.SaveChanges();
        var despues = (await TableroAsync(turno)).CifrasDetenciones;
        Assert.Equal((1, 10), (despues.Pendientes.Cantidad, despues.Pendientes.Minutos));
        Assert.Equal((5, 40), (despues.Declaradas.Cantidad, despues.Declaradas.Minutos));
        Assert.Equal((6, 50), (despues.Totales.Cantidad, despues.Totales.Minutos));
    }

    private ParadaCamara Parada(long turno, DateTimeOffset inicio, int segundos, string id, bool supera) => new()
    {
        CamaraId = _camaraMangas.CamaraId, TurnoProduccionId = turno, FechaHoraInicio = inicio, FechaHoraFin = inicio.AddSeconds(segundos),
        DuracionSegundos = segundos, Tipo = TipoParadaCamara.PARADA, Carriles = "1", IdentificadorExterno = id,
        UmbralSegundos = 300, SuperaUmbral = supera, FechaHoraCreacion = inicio
    };

    [Fact]
    public async Task T1143_N1_Detenciones_TraenDescripcionYDetalleDeFalla()
    {
        var turno = await TurnoConDatosAsync();
        var detalle = new DetalleFalla { Codigo = "DF-T1143", Nombre = "Cuchilla rota", TipoFallaId = _proceso.TipoFallaId, Orden = 1, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _context.DetallesFalla.Add(detalle);
        _context.SaveChanges();
        var d = Det("DET-T1143-N1", turno, _proceso, 7);
        d.DetalleFallaId = detalle.DetalleFallaId;
        d.Descripcion = "Se cambió la cuchilla";
        _context.Detenciones.Add(d);
        _context.SaveChanges();

        var t = await TableroAsync(turno);
        var item = t.Detenciones.Single(x => x.Codigo == "DET-T1143-N1");
        Assert.Equal(("Cuchilla rota", "Se cambió la cuchilla"), (item.DetalleFallaNombre, item.Descripcion));
        Assert.Null(t.Detenciones.Single(x => x.Codigo == "DET-T770-PEN1").DetalleFallaNombre);   // pendiente: todavía sin detalle
    }

    /// <summary>
    /// T-1143 · N6b: el DETALLE del turno (api/indicadores/turno) trae las detenciones largas con pendientes y
    /// programadas marcadas; Σ minutos efectivos de las que cuentan = minutos de parada de la indisponibilidad, y es lo
    /// mismo que el tablero.
    /// </summary>
    [Fact]
    public async Task T1143_N6b_DetalleDelTurno_DetencionesLargas_CoherentesConLaIndisponibilidad()
    {
        var turno = await TurnoConDatosAsync();
        // Un microcorte de cámara (no llega al umbral): no es detención, no aparece en la lista.
        _context.ParadasCamara.Add(new ParadaCamara
        {
            CamaraId = _camaraMangas.CamaraId, TurnoProduccionId = turno, FechaHoraInicio = H(15), FechaHoraFin = H(15, 2),
            DuracionSegundos = 120, Tipo = TipoParadaCamara.PARADA, Carriles = "1", IdentificadorExterno = "T1143-N6B-MC",
            UmbralSegundos = 300, SuperaUmbral = false, FechaHoraCreacion = H(15)
        });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var indicadores = new IndicadoresService(_unitOfWork, ZonaPlanta, () => _reloj);
        var r = await indicadores.ObtenerTurnoAsync(turno);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        var ind = r.Value!;

        Assert.Equal(["DET-T770-E1", "DET-T770-P1", "DET-T770-P2", "DET-T770-PEN1", "DET-T770-PEN2", "DET-T770-PP"],
            ind.Detenciones.Select(d => d.Codigo).OrderBy(c => c));
        var pp = ind.Detenciones.Single(d => d.Codigo == "DET-T770-PP");
        Assert.True(pp.Programada && !pp.Cuenta && !pp.PendienteDeclaracion);
        Assert.Equal(("PARADA PROGRAMADA", 30), (pp.TipoFallaNombre, pp.MinutosEfectivos));
        var pen1 = ind.Detenciones.Single(d => d.Codigo == "DET-T770-PEN1");
        Assert.True(pen1.PendienteDeclaracion && pen1.Cuenta && !pen1.Programada);
        Assert.Equal((0, 600), (pen1.MinutosEfectivos, pen1.SegundosDetectados!.Value));   // 14:00–14:10 de cámara
        Assert.Equal((H(14), H(14, 10)), (pen1.FechaHoraParada!.Value, pen1.FechaHoraArranque!.Value));
        Assert.All(ind.Detenciones.Where(d => !d.PendienteDeclaracion), d => Assert.Null(d.SegundosDetectados));
        Assert.Equal("Prueba T-770", ind.Detenciones.Single(d => d.Codigo == "DET-T770-P1").Descripcion);

        // Coherencia: lo que cuenta en la lista = la indisponibilidad del turno (12 + 8 + 5 = 25 de 480 = 5,2 %).
        Assert.Equal(25, ind.Detenciones.Where(d => d.Cuenta).Sum(d => d.MinutosEfectivos));
        Assert.Equal(ind.MinutosParadaQueCuentan, ind.Detenciones.Where(d => d.Cuenta).Sum(d => d.MinutosEfectivos));
        Assert.Equal(5.2m, ind.Indisponibilidad);
        // Y con el tablero del mismo turno: mismas detenciones y mismos minutos.
        var t = await TableroAsync(turno);
        Assert.Equal(t.Detenciones.Select(d => d.Codigo).OrderBy(c => c), ind.Detenciones.Select(d => d.Codigo).OrderBy(c => c));
        Assert.Equal(t.CifrasDetenciones.Declaradas.Minutos, ind.Detenciones.Where(d => d.Cuenta && !d.PendienteDeclaracion).Sum(d => d.MinutosEfectivos));
        Assert.Equal(t.CifrasDetenciones.Programadas.Minutos, ind.Detenciones.Where(d => d.Programada).Sum(d => d.MinutosEfectivos));
        Assert.Equal(t.CifrasDetenciones.Pendientes.Cantidad, ind.Detenciones.Count(d => d.PendienteDeclaracion));
    }

    // ===================== T-1252 · Paradas del gráfico de velocidad con sus detenciones =====================

    [Fact]
    public async Task Velocidad_ParadaQueLlegaAlUmbral_TraeSuDetencion_ElUmbralYLosMinutos()
    {
        var t = await TableroAsync(await TurnoConDatosAsync());
        var v = t.Velocidad;

        // Umbral de la cámara oficial de mangas (sin cargar: 5 min por defecto)
        Assert.Equal(DetencionCamaraReglas.SegundosUmbralPorDefecto, v.UmbralDetencionSegundos);
        Assert.Equal("5 min", v.UmbralDetencionTexto);
        Assert.False(v.CamaraCreaDetenciones);
        var parada = Assert.Single(v.Rangos, r => r.Parada);
        Assert.Equal(600, parada.SegundosParada);                      // 14:00–14:10, vecinos de 60 s de marcha
        Assert.True(parada.SuperaUmbral);
        var pen1 = t.Detenciones.Single(d => d.Codigo == "DET-T770-PEN1");
        Assert.Equal([pen1.DetencionId], parada.DetencionIds);         // la pendiente de cámara de 14:00 a 14:10; las manuales sin hora, no
        Assert.Equal(600, pen1.SegundosDetectados);                    // los minutos que muestra el gráfico son los de la detención
        Assert.All(v.Rangos.Where(r => !r.Parada), r => { Assert.Null(r.SegundosParada); Assert.Empty(r.DetencionIds); });
    }

    [Fact]
    public async Task Velocidad_UmbralDeLaCamaraMayor_NoLlega_PeroLaDetencionDeCamaraSigueCruzada()
    {
        var turno = await TurnoConDatosAsync();
        var camara = await _context.Camaras.SingleAsync(c => c.CamaraId == _camaraMangas.CamaraId);
        camara.DetectaParadas = true;                                  // el umbral es de una cámara que detecta paradas (CHECK del 46)
        camara.CreaDetenciones = true;
        camara.UmbralDetencionSegundos = 15 * 60;
        await _context.SaveChangesAsync();

        var v = (await TableroAsync(turno)).Velocidad;

        Assert.Equal(900, v.UmbralDetencionSegundos);
        Assert.Equal("15 min", v.UmbralDetencionTexto);
        Assert.True(v.CamaraCreaDetenciones);
        var parada = Assert.Single(v.Rangos, r => r.Parada);
        Assert.False(parada.SuperaUmbral);                             // 10 min < 15 min configurados
        Assert.Single(parada.DetencionIds);                            // la creó la cámara: igual se cruza
    }

    // ===================== T-1216 · Velocidad esperada por línea + producto =====================

    [Fact]
    public async Task T1216_Referencia_PorTramo_ConCambioDeProducto_DosValores_YLaVigenteEnLaLeyenda()
    {
        // SH 50 con una vigencia nueva (6.000 mangas) antes del turno: 6.000 × 50 ÷ 480 = 625 m/min; SH 30: 11.200 × 30 ÷ 480 = 700.
        _context.ParametrosLineaProducto.Add(new ParametroLineaProducto
        {
            LineaId = _tango2.LineaId, ProductoMaestroId = _sh50.ProductoMaestroId, VigenteDesde = new DateOnly(2026, 11, 10), MangasObjetivoTurno = 6000
        });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var t = await TableroAsync(await TurnoConDatosAsync());
        var v = t.Velocidad;

        Assert.Equal([700m, 625m], v.Tramos.Select(x => x.VelocidadEsperada!.Value));
        Assert.Equal("11.200 mangas × 30 m ÷ 480 min = 700 m/min", v.Tramos[0].VelocidadEsperadaCuenta);
        Assert.Equal((H(13), H(16)), (v.Tramos[0].Desde, v.Tramos[0].Hasta!.Value));
        Assert.Null(v.Tramos[1].Hasta);                                                    // vigente
        Assert.Equal(625m, v.Referencia);
        Assert.Equal("6.000 mangas × 50 m ÷ 480 min = 625 m/min", v.ReferenciaCuenta);
        Assert.Null(v.ReferenciaFalta);
    }

    [Fact]
    public async Task T1216_Referencia_EsElSnapshotDelTramo_NoElParametroDeHoy()
    {
        var turno = await TurnoConDatosAsync();
        // Después de declarar los productos alguien corrige el objetivo y los metros: el tramo guardó su copia.
        var parametro = _context.ParametrosLineaProducto.Single(p => p.ProductoMaestroId == _sh50.ProductoMaestroId);
        parametro.MangasObjetivoTurno = 1000;
        _context.ProductosMaestro.Single(p => p.ProductoMaestroId == _sh50.ProductoMaestroId).MetrosPorManga = 10;
        _context.SaveChanges();

        var v = (await TableroAsync(turno)).Velocidad;
        Assert.Equal(700m, v.Referencia);
        Assert.Equal([700m, 700m], v.Tramos.Select(x => x.VelocidadEsperada!.Value));
    }

    [Fact]
    public async Task T1216_ProductoSinMetrosPorManga_SinReferencia_YDiceQueFalta()
    {
        var sinMetros = new ProductoMaestro { Codigo = "SIN-METRAJE", Nombre = "SIN METRAJE", Orden = 3, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        _context.ProductosMaestro.Add(sinMetros);
        _context.SaveChanges();
        _context.ParametrosLineaProducto.Add(new ParametroLineaProducto
        {
            LineaId = _tango2.LineaId, ProductoMaestroId = sinMetros.ProductoMaestroId, VigenteDesde = new DateOnly(2026, 11, 1), MangasObjetivoTurno = 11200
        });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        _reloj = H(13);
        var abierto = await _turnos.AbrirAsync(_tango2.LineaId, Oper1, OrigenAperturaTurno.LOGIN, sinMetros.ProductoMaestroId, true, RolOperario, [_tango2.LineaId]);
        Assert.True(abierto.IsSuccess, abierto.ErrorMessage);
        _reloj = H(14);

        var v = (await TableroAsync(abierto.Value!.Turno!.TurnoProduccionId)).Velocidad;
        Assert.Equal(0m, v.Referencia);                                   // nunca 670 inventado
        Assert.Null(v.ReferenciaCuenta);
        Assert.Equal(VelocidadEsperadaReglas.FaltaMetros, v.ReferenciaFalta);
        var tramo = Assert.Single(v.Tramos);
        Assert.Null(tramo.VelocidadEsperada);
        Assert.Equal((11200, 480), (tramo.MangasObjetivoTurno!.Value, tramo.MinutosTurnoReferencia));
    }
}
