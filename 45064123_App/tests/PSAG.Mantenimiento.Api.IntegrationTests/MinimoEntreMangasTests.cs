using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;
using PSAG.Mantenimiento.Infrastructure.Repositories;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1217 · Mínimo entre mangas por línea + producto (script 49). ABM del campo (rango, vacío, 0) y lo que recibe el
/// servicio de conteo (GET api/camaras/configuracion y .../minimos-mangas): el del producto del tramo vigente del turno
/// ABIERTO para las cámaras de pasos de MANGAS de la línea; el de la cámara sin turno, sin producto o con 0. Datos de
/// Tango 3 del pedido (T3-CAM28 con 3 s; producto rápido 1,1 s; Maxirollo 200 sin mínimo propio).
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class MinimoEntreMangasTests : CalidadTestBase
{
    private static readonly string[] RolAdmin = [RolesSistema.Administrador];

    private readonly MaestrosProduccionService _maestros;
    private readonly CamaraService _camaras;
    private readonly DateTimeOffset _ahora;
    private readonly DateOnly _hoy;
    private readonly ProductoMaestro _rapido;
    private readonly ProductoMaestro _maxirollo;
    private readonly ProductoMaestro _cero;
    private readonly Camara _cam28;
    private readonly Camara _bolsones;

    public MinimoEntreMangasTests()
    {
        var unitOfWork = new UnitOfWork(Context);
        _ahora = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ZonaPlanta);
        _hoy = DateOnly.FromDateTime(_ahora.Date);
        _maestros = new MaestrosProduccionService(unitOfWork, ZonaPlanta, NullLogger<MaestrosProduccionService>.Instance);
        _camaras = new CamaraService(unitOfWork, ZonaPlanta, NullLogger<CamaraService>.Instance, () => _ahora);

        _rapido = Producto("RAPIDO", "Producto rápido");
        _maxirollo = Producto("MAXIROLLO200", "Maxirollo 200");
        _cero = Producto("CERO", "Producto con cero");
        Context.AddRange(_rapido, _maxirollo, _cero);

        // T3-CAM28: pasos de mangas con 3 s en la calibración de Maestros. En la misma línea, una de bolsones (no toma el del producto).
        _cam28 = NuevaCamara(Tango2.LineaId, "T3-CAM28", "Cámara 28 - mangas", MagnitudProduccion.Mangas);
        _cam28.CuentaProduccionOficial = true;
        _cam28.CalibracionJson = """{"Mangas":{"SegundosMinimosEntrePasos":3}}""";
        _bolsones = NuevaCamara(Tango2.LineaId, "T3-CAM08", "Cámara 8 - bolsones", MagnitudProduccion.Bolsones);
        _bolsones.DetectaParadas = false;
        Context.AddRange(_cam28, _bolsones);
        Context.SaveChanges();

        Context.AddRange(
            Parametro(_rapido, 1.1m, mangas: 26400),
            Parametro(_maxirollo, null, mangas: 9120),
            Parametro(_cero, 0m, mangas: 9120));
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    private static ProductoMaestro Producto(string codigo, string nombre) => new()
    {
        Codigo = codigo, Nombre = nombre, MetrosPorManga = 30, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
    };

    private ParametroLineaProducto Parametro(ProductoMaestro p, decimal? minimo, int mangas, int diasAtras = 10) => new()
    {
        LineaId = Tango2.LineaId, ProductoMaestroId = p.ProductoMaestroId, VigenteDesde = _hoy.AddDays(-diasAtras), Habilitado = true,
        MangasObjetivoTurno = mangas, MinutosTurnoReferencia = 480, SegundosMinimosEntreMangas = minimo
    };

    // ===================== ABM =====================

    private GuardarParametroLineaProductoRequest Request(ProductoMaestro p, decimal? minimo, int diasAtras = 2) => new()
    {
        LineaId = Futura2.LineaId, ProductoMaestroId = p.ProductoMaestroId, VigenteDesde = _hoy.AddDays(-diasAtras),
        MangasObjetivoTurno = 26400, MinutosTurnoReferencia = 480, SegundosMinimosEntreMangas = minimo
    };

    [Fact]
    public async Task Abm_ConValor_ConVacioYConCero_SeGuarda_YSeLista()
    {
        var conValor = await _maestros.CrearParametroAsync(Request(_rapido, 1.1m), RolAdmin);
        Assert.True(conValor.IsSuccess, conValor.ErrorMessage);
        Assert.Equal(1.1m, conValor.Value!.SegundosMinimosEntreMangas);

        var vacio = await _maestros.CrearParametroAsync(Request(_maxirollo, null), RolAdmin);
        Assert.True(vacio.IsSuccess, vacio.ErrorMessage);
        Assert.Null(vacio.Value!.SegundosMinimosEntreMangas);

        var cero = await _maestros.CrearParametroAsync(Request(_cero, 0m), RolAdmin);
        Assert.True(cero.IsSuccess, cero.ErrorMessage);
        Assert.Equal(0m, cero.Value!.SegundosMinimosEntreMangas);

        // Un valor de 2 cifras (en SQLite el CHECK compara como número, no como texto).
        var editar = Request(_rapido, 9.5m);
        var editado = await _maestros.ActualizarParametroAsync(conValor.Value.ParametroLineaProductoId, editar, RolAdmin);
        Assert.True(editado.IsSuccess, editado.ErrorMessage);

        var listado = await _maestros.ObtenerParametrosAsync(Futura2.LineaId);
        Assert.Equal(9.5m, listado.Single(p => p.ProductoMaestroId == _rapido.ProductoMaestroId).SegundosMinimosEntreMangas);
        Assert.Null(listado.Single(p => p.ProductoMaestroId == _maxirollo.ProductoMaestroId).SegundosMinimosEntreMangas);
    }

    [Theory]
    [InlineData(0.05)]
    [InlineData(60.5)]
    [InlineData(-1)]
    [InlineData(1.234)]
    public async Task Abm_FueraDeRango_NoSeGuarda(double valor)
    {
        var r = await _maestros.CrearParametroAsync(Request(_rapido, (decimal)valor), RolAdmin);
        Assert.Equal("VALIDATION", r.ErrorCode);
        Assert.Contains("Mínimo entre mangas", r.ErrorMessage);
    }

    [Fact]
    public async Task Base_CheckRechazaFueraDeRango()
    {
        var p = Request(_rapido, null);
        Context.Add(new ParametroLineaProducto
        {
            LineaId = p.LineaId, ProductoMaestroId = p.ProductoMaestroId, VigenteDesde = p.VigenteDesde, MinutosTurnoReferencia = 480,
            SegundosMinimosEntreMangas = 61m
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => Context.SaveChangesAsync());
    }

    [Fact]
    public async Task MinimosCamara_LaDeMangasDeLaLinea_ConSuCalibracionOElDefault()
    {
        var sinCalibracion = NuevaCamara(Futura2.LineaId, "F2-CAM10", "Cámara 10", MagnitudProduccion.Mangas);
        Context.Add(sinCalibracion);
        await Context.SaveChangesAsync();

        var minimos = await _maestros.ObtenerMinimosCamaraAsync();
        var t = minimos.Single(m => m.LineaId == Tango2.LineaId);
        Assert.Equal(("T3-CAM28", 3.0, 3.0, true), (t.CamaraCodigo, t.Segundos, t.SegundosCalibracion!.Value, t.Oficial));
        var f = minimos.Single(m => m.LineaId == Futura2.LineaId);
        Assert.Equal(("F2-CAM10", MinimoEntreMangasReglas.SegundosCamaraPorDefecto), (f.CamaraCodigo, f.Segundos));
        Assert.Null(f.SegundosCalibracion);
    }

    // ===================== Lo que recibe el servicio =====================

    private TurnoProduccion AbrirTurno(params (ProductoMaestro Producto, int HorasAtras, int? HastaHorasAtras)[] tramos)
    {
        var parametros = Context.ParametrosLineaProducto.AsNoTracking().Where(p => p.LineaId == Tango2.LineaId).ToList();
        var tp = new TurnoProduccion
        {
            LineaId = Tango2.LineaId, TurnoId = TurnoManana.TurnoId, FechaProduccion = _hoy,
            InicioProgramado = _ahora.AddHours(-4), FinProgramado = _ahora.AddHours(4), InicioReal = _ahora.AddHours(-4),
            Estado = EstadoTurnoProduccion.ABIERTO, OrigenApertura = OrigenAperturaTurno.SISTEMA,
            CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin
        };
        foreach (var (producto, desde, hasta) in tramos)
        {
            var parametro = parametros.First(p => p.ProductoMaestroId == producto.ProductoMaestroId);
            tp.Productos.Add(new TurnoProduccionProducto
            {
                ProductoMaestroId = producto.ProductoMaestroId, Desde = _ahora.AddHours(-desde), Hasta = hasta is { } h ? _ahora.AddHours(-h) : null,
                ParametroLineaProductoId = parametro.ParametroLineaProductoId, MangasObjetivoTurno = parametro.MangasObjetivoTurno,
                MinutosTurnoReferencia = 480, Origen = OrigenTramoProducto.LOGIN, DeclaradoPorUsuarioId = Admin, FechaHoraRegistro = _ahora
            });
        }
        Context.Add(tp);
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
        return tp;
    }

    private async Task<(double? Segundos, string? Origen, string? Producto)> ConfigAsync(string codigo)
    {
        var c = (await _camaras.ObtenerConfiguracionAsync()).Single(x => x.Codigo == codigo);
        return (c.SegundosMinimosEntreMangasProducto, c.OrigenMinimoEntreMangas, c.ProductoMinimoEntreMangas);
    }

    [Fact]
    public async Task SinTurnoAbierto_ElDeLaCamara_YLasQueNoSonDeMangasNoLoToman()
    {
        Assert.Equal((null, MinimoEntreMangasReglas.OrigenCamara, null), await ConfigAsync("T3-CAM28"));
        Assert.Equal((null, null, null), await ConfigAsync("T3-CAM08"));          // bolsones
        Assert.Equal((null, null, null), await ConfigAsync("TEST-CAM-T2"));       // carriles (rollos)

        var liviano = await _camaras.ObtenerMinimosEntreMangasAsync();
        var cam28 = Assert.Single(liviano);
        Assert.Equal(("T3-CAM28", null, MinimoEntreMangasReglas.OrigenCamara), (cam28.Codigo, cam28.SegundosProducto, cam28.Origen));
    }

    [Fact]
    public async Task TurnoAbierto_ConProductoConMinimo_ElDelProducto_SoloEnLaDeMangas()
    {
        AbrirTurno((_rapido, 2, null));

        var (segundos, origen, producto) = await ConfigAsync("T3-CAM28");
        Assert.Equal(1.1, segundos!.Value, 6);
        Assert.Equal(MinimoEntreMangasReglas.OrigenProducto, origen);
        Assert.Equal("Producto rápido", producto);
        Assert.Equal((null, null, null), await ConfigAsync("T3-CAM08"));           // bolsones de la misma línea: el suyo
        Assert.Equal((null, null, null), await ConfigAsync("TEST-CAM-F2"));        // otra línea

        var liviano = Assert.Single(await _camaras.ObtenerMinimosEntreMangasAsync());
        Assert.Equal(1.1, liviano.SegundosProducto!.Value, 6);
        Assert.Equal(MinimoEntreMangasReglas.OrigenProducto, liviano.Origen);
    }

    [Fact]
    public async Task CambioDeTramo_CambiaElMinimo()
    {
        // Rápido de -3 h a -1 h; desde hace 1 h, Maxirollo 200 (sin mínimo propio): vuelve el de la cámara.
        var tp = AbrirTurno((_rapido, 3, 1), (_maxirollo, 1, null));
        Assert.Equal((null, MinimoEntreMangasReglas.OrigenCamara, "Maxirollo 200"), await ConfigAsync("T3-CAM28"));

        // Otro cambio: el Maxirollo se cierra y vuelve el rápido.
        var maxi = Context.Set<TurnoProduccionProducto>().Single(t => t.TurnoProduccionId == tp.TurnoProduccionId && t.Hasta == null);
        maxi.Hasta = _ahora.AddMinutes(-5);
        var parametroRapido = Context.ParametrosLineaProducto.Single(p => p.LineaId == Tango2.LineaId && p.ProductoMaestroId == _rapido.ProductoMaestroId);
        Context.Add(new TurnoProduccionProducto
        {
            TurnoProduccionId = tp.TurnoProduccionId, ProductoMaestroId = _rapido.ProductoMaestroId, Desde = _ahora.AddMinutes(-5),
            ParametroLineaProductoId = parametroRapido.ParametroLineaProductoId, MinutosTurnoReferencia = 480,
            Origen = OrigenTramoProducto.CAMBIO, DeclaradoPorUsuarioId = Admin, FechaHoraRegistro = _ahora
        });
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var (segundos, origen, _) = await ConfigAsync("T3-CAM28");
        Assert.Equal((1.1, MinimoEntreMangasReglas.OrigenProducto), (Math.Round(segundos!.Value, 2), origen));
    }

    [Fact]
    public async Task ProductoConCero_ElDeLaCamara()
    {
        AbrirTurno((_cero, 2, null));
        Assert.Equal((null, MinimoEntreMangasReglas.OrigenCamara, "Producto con cero"), await ConfigAsync("T3-CAM28"));
    }

    [Fact]
    public async Task TurnoAbiertoSinProducto_ElDeLaCamara()
    {
        AbrirTurno();
        Assert.Equal((null, MinimoEntreMangasReglas.OrigenCamara, null), await ConfigAsync("T3-CAM28"));
    }

    [Fact]
    public async Task TurnoCerrado_ElDeLaCamara()
    {
        var tp = AbrirTurno((_rapido, 2, null));
        var turno = Context.TurnosProduccion.Single(t => t.TurnoProduccionId == tp.TurnoProduccionId);
        turno.Estado = EstadoTurnoProduccion.CERRADO;
        turno.FinReal = _ahora;
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        Assert.Equal((null, MinimoEntreMangasReglas.OrigenCamara, null), await ConfigAsync("T3-CAM28"));
    }

    [Fact]
    public async Task NuevaVigenciaDelParametro_RigeEnseguida_SinSnapshotEnElTramo()
    {
        AbrirTurno((_rapido, 2, null));
        // Vigencia nueva desde hoy con 0,9 s: el tramo apunta a la vieja, pero el servicio usa la vigente.
        Context.Add(Parametro(_rapido, 0.9m, mangas: 26400, diasAtras: 0));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var (segundos, origen, _) = await ConfigAsync("T3-CAM28");
        Assert.Equal((0.9, MinimoEntreMangasReglas.OrigenProducto), (Math.Round(segundos!.Value, 2), origen));
    }
}
