using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1217 · Mínimo entre mangas por línea + producto: el del producto pisa al de la cámara sólo si está cargado y ≠ 0;
/// avisos por el ritmo del producto (datos de Tango 3 del pedido: producto rápido 55 mangas/min ≈ 1,1 s; Maxirollo 200
/// ≈ 19/min ≈ 3,2 s; mínimo de la cámara T3-CAM28 3 s).
/// </summary>
public class MinimoEntreMangasReglasTests
{
    // 480 min por turno: 55 mangas/min = 26.400 mangas por turno (1,09 s por manga); 19/min = 9.120 (3,16 s).
    private const int MinutosTurno = 480;
    private const int MangasRapido = 26400;
    private const int MangasMaxirollo = 9120;

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    public void Efectivo_ProductoVacioOCero_UsaElDeLaCamara(double? producto)
    {
        var e = MinimoEntreMangasReglas.Efectivo(3.0, producto);
        Assert.Equal(3.0, e.Segundos);
        Assert.Equal(MinimoEntreMangasReglas.OrigenCamara, e.Origen);
        Assert.False(e.DelProducto);
    }

    [Fact]
    public void Efectivo_ProductoConValor_PisaAlDeLaCamara()
    {
        var e = MinimoEntreMangasReglas.Efectivo(3.0, 1.1m);
        Assert.Equal(1.1, e.Segundos, 6);
        Assert.Equal(MinimoEntreMangasReglas.OrigenProducto, e.Origen);
        Assert.True(e.DelProducto);
        Assert.Equal(MinimoEntreMangasReglas.OrigenCamara, MinimoEntreMangasReglas.Efectivo(3.0, 0m).Origen);
        Assert.Equal(MinimoEntreMangasReglas.OrigenCamara, MinimoEntreMangasReglas.Efectivo(3.0, (decimal?)null).Origen);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0.0, true)]
    [InlineData(0.1, true)]
    [InlineData(1.1, true)]
    [InlineData(60.0, true)]
    [InlineData(2.25, true)]
    [InlineData(0.05, false)]
    [InlineData(-1.0, false)]
    [InlineData(60.01, false)]
    [InlineData(1.234, false)]
    public void MotivoInvalido_Rango0Coma1A60_Y2Decimales(double? valor, bool valido)
    {
        var motivo = MinimoEntreMangasReglas.MotivoInvalido(valor is { } v ? (decimal)v : null);
        Assert.Equal(valido, motivo == null);
    }

    [Fact]
    public void SegundosPorManga_MinutosPor60_DivididoMangas()
    {
        Assert.Equal(480 * 60.0 / 26400, MinimoEntreMangasReglas.SegundosPorManga(MangasRapido, MinutosTurno)!.Value, 6);
        Assert.Null(MinimoEntreMangasReglas.SegundosPorManga(null, MinutosTurno));
        Assert.Null(MinimoEntreMangasReglas.SegundosPorManga(0, MinutosTurno));
        Assert.Null(MinimoEntreMangasReglas.SegundosPorManga(MangasRapido, 0));
    }

    [Fact]
    public void Aviso_Tango3_ProductoRapidoConElMinimoDeLaCamara_SeSalteanMangas()
    {
        // 3 s con una manga cada 1,09 s: se cuenta 1 de cada 3.
        var aviso = MinimoEntreMangasReglas.Aviso(3.0, MangasRapido, MinutosTurno);
        Assert.NotNull(aviso);
        Assert.Contains(MinimoEntreMangasReglas.TextoSaltear, aviso);
        Assert.Contains("1,09 s", aviso);
        Assert.Contains("55,0 mangas/min", aviso);
    }

    [Fact]
    public void Aviso_MuyChico_PuedeContarDosVeces()
    {
        // Maxirollo (3,16 s por manga) con 0,5 s: 16 % del intervalo.
        var aviso = MinimoEntreMangasReglas.Aviso(0.5, MangasMaxirollo, MinutosTurno);
        Assert.NotNull(aviso);
        Assert.Contains(MinimoEntreMangasReglas.TextoDoble, aviso);
    }

    [Theory]
    [InlineData(0.6)]   // 0,6 / 1,09 = 55 %
    [InlineData(0.8)]   // 73 %
    public void Aviso_Razonable_SinAviso(double minimo) =>
        Assert.Null(MinimoEntreMangasReglas.Aviso(minimo, MangasRapido, MinutosTurno));

    [Fact]
    public void Aviso_SinRitmo_SinAviso()
    {
        Assert.Null(MinimoEntreMangasReglas.Aviso(3.0, null, MinutosTurno));
        Assert.Null(MinimoEntreMangasReglas.Aviso(3.0, 0, MinutosTurno));
    }

    [Fact]
    public void Aviso_Limites80Y25PorCiento()
    {
        // 480 mangas en 480 min = 60 s por manga: 48 s es el 80 % justo (sin aviso), 48,1 ya avisa; 15 s es el 25 % justo.
        Assert.Null(MinimoEntreMangasReglas.Aviso(48, 480, 480));
        Assert.Contains(MinimoEntreMangasReglas.TextoSaltear, MinimoEntreMangasReglas.Aviso(48.1, 480, 480));
        Assert.Null(MinimoEntreMangasReglas.Aviso(15, 480, 480));
        Assert.Contains(MinimoEntreMangasReglas.TextoDoble, MinimoEntreMangasReglas.Aviso(14.9, 480, 480));
    }

    [Fact]
    public void Texto_ComaDecimal_AlMenosUnDecimal()
    {
        Assert.Equal("3,0 s", MinimoEntreMangasReglas.Texto(3));
        Assert.Equal("1,1 s", MinimoEntreMangasReglas.Texto(1.1));
        Assert.Equal("2,25 s", MinimoEntreMangasReglas.Texto(2.25));
    }

    // ===================== Qué cámara y qué producto =====================

    private static Camara Camara(string metodo, string? magnitud) => new() { MetodoDeteccion = metodo, Magnitud = magnitud, Cuenta = magnitud != null };

    [Fact]
    public void Aplica_SoloPasosDeMangas()
    {
        Assert.True(MinimoEntreMangasCamara.Aplica(Camara(MetodoDeteccionCamara.Pasos, MagnitudProduccion.Mangas)));
        Assert.False(MinimoEntreMangasCamara.Aplica(Camara(MetodoDeteccionCamara.Pasos, MagnitudProduccion.Bolsones)));
        Assert.False(MinimoEntreMangasCamara.Aplica(Camara(MetodoDeteccionCamara.Carriles, MagnitudProduccion.Rollos)));
        Assert.False(MinimoEntreMangasCamara.Aplica(Camara(MetodoDeteccionCamara.Pasos, null)));
    }

    [Fact]
    public void SegundosCalibracion_DeMaestrosONull()
    {
        var c = Camara(MetodoDeteccionCamara.Pasos, MagnitudProduccion.Mangas);
        Assert.Null(MinimoEntreMangasCamara.SegundosCalibracion(c));
        c.CalibracionJson = """{"Mangas":{"SegundosMinimosEntrePasos":3}}""";
        Assert.Equal(3.0, MinimoEntreMangasCamara.SegundosCalibracion(c));
    }

    private static readonly DateOnly Hoy = new(2026, 12, 22);
    private static readonly DateTimeOffset Inicio = new(2026, 12, 22, 5, 0, 0, TimeSpan.FromHours(-3));

    private static ParametroLineaProducto Parametro(int id, int producto, DateOnly desde, decimal? minimo) => new()
    {
        ParametroLineaProductoId = id, LineaId = 3, ProductoMaestroId = producto, VigenteDesde = desde, SegundosMinimosEntreMangas = minimo,
        ProductoMaestro = new ProductoMaestro { ProductoMaestroId = producto, Nombre = producto == 1 ? "Rápido" : "Maxirollo 200" }
    };

    private static TurnoProduccion Turno(params TurnoProduccionProducto[] tramos) => new()
    {
        LineaId = 3, Estado = EstadoTurnoProduccion.ABIERTO, Productos = tramos.ToList()
    };

    private static TurnoProduccionProducto Tramo(int producto, DateTimeOffset desde, DateTimeOffset? hasta = null, long? anulado = null) =>
        new() { ProductoMaestroId = producto, Desde = desde, Hasta = hasta, AnuladoPorId = anulado };

    [Fact]
    public void DelProductoCorriendo_TramoVigente_ParametroVigenteHoy()
    {
        var parametros = new[]
        {
            Parametro(1, 1, Hoy.AddDays(-30), 1.5m),
            Parametro(2, 1, Hoy.AddDays(-1), 1.1m),      // la vigente hoy
            Parametro(3, 1, Hoy.AddDays(5), 0.9m),       // futura
            Parametro(4, 2, Hoy.AddDays(-30), null)
        };

        var rapido = MinimoEntreMangasCamara.DelProductoCorriendo(Turno(Tramo(2, Inicio, Inicio.AddHours(1)), Tramo(1, Inicio.AddHours(1))), parametros, Hoy);
        Assert.Equal(1.1m, rapido.Segundos);
        Assert.Equal("Rápido", rapido.ProductoNombre);

        var maxi = MinimoEntreMangasCamara.DelProductoCorriendo(Turno(Tramo(1, Inicio, Inicio.AddHours(1)), Tramo(2, Inicio.AddHours(1))), parametros, Hoy);
        Assert.Null(maxi.Segundos);
        Assert.Equal(2, maxi.ProductoMaestroId);
        Assert.Equal("Maxirollo 200", maxi.ProductoNombre);
    }

    [Fact]
    public void DelProductoCorriendo_SinTurnoSinProductoCerradoOCero_Ninguno()
    {
        var parametros = new[] { Parametro(1, 1, Hoy.AddDays(-1), 1.1m), Parametro(2, 2, Hoy.AddDays(-1), 0m) };
        Assert.Null(MinimoEntreMangasCamara.DelProductoCorriendo(null, parametros, Hoy).Segundos);
        Assert.Null(MinimoEntreMangasCamara.DelProductoCorriendo(Turno(), parametros, Hoy).ProductoMaestroId);
        Assert.Null(MinimoEntreMangasCamara.DelProductoCorriendo(Turno(Tramo(1, Inicio, anulado: 9)), parametros, Hoy).Segundos);
        Assert.Null(MinimoEntreMangasCamara.DelProductoCorriendo(Turno(Tramo(2, Inicio)), parametros, Hoy).Segundos);   // 0 = cámara
        var cerrado = Turno(Tramo(1, Inicio));
        cerrado.Estado = EstadoTurnoProduccion.CERRADO;
        Assert.Null(MinimoEntreMangasCamara.DelProductoCorriendo(cerrado, parametros, Hoy).Segundos);
    }
}
