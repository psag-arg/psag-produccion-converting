using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1216 · Velocidad de marcha esperada = mangas objetivo por turno × metros por manga ÷ minutos del turno de referencia
/// (reemplaza los 670 m/min fijos). Redondeo a 1 decimal, punto medio hacia arriba.
/// </summary>
public class VelocidadEsperadaReglasTests
{
    [Fact]
    public void Tango2_SH30_Es700_No670()
    {
        var r = VelocidadEsperadaReglas.Evaluar(11200, 30m, 480);
        Assert.Equal(700m, r.MetrosPorMinuto);
        Assert.Null(r.Falta);
        Assert.Equal("11.200 mangas × 30 m ÷ 480 min = 700 m/min", r.Cuenta);
        Assert.Equal(700m, VelocidadEsperadaReglas.MetrosPorMinuto(11200, 30m, 480));
    }

    [Theory]
    [InlineData(11200, 30, 500, 672)]          // minutos ≠ 480
    [InlineData(11200, 30, 420, 800)]
    [InlineData(10000, 30, 470, 638.3)]        // 638,297… → 638,3
    [InlineData(6720, 50, 480, 700)]           // SH 50
    [InlineData(1, 1, 8, 0.1)]                 // 0,125 → 0,1
    [InlineData(3, 1, 40, 0.1)]                // 0,075 → 0,1 (punto medio hacia arriba)
    public void Formula_YRedondeoA1Decimal(int mangas, double metros, int minutos, double esperado) =>
        Assert.Equal((decimal)esperado, VelocidadEsperadaReglas.MetrosPorMinuto(mangas, (decimal)metros, minutos));

    [Fact]
    public void Cuenta_ConDecimales_ComaDecimal()
    {
        var r = VelocidadEsperadaReglas.Evaluar(10000, 27.5m, 470);
        Assert.Equal(585.1m, r.MetrosPorMinuto);
        Assert.Equal("10.000 mangas × 27,5 m ÷ 470 min = 585,1 m/min", r.Cuenta);
    }

    [Theory]
    [InlineData(null, 30.0, 480, "objetivo de mangas")]
    [InlineData(0, 30.0, 480, "objetivo de mangas")]
    [InlineData(11200, null, 480, "metros por manga")]
    [InlineData(11200, 0.0, 480, "metros por manga")]
    [InlineData(11200, 30.0, 0, "minutos del turno")]
    [InlineData(null, null, 480, "objetivo de mangas y metros por manga")]
    public void DatosFaltantes_SinValor_YDiceCual(int? mangas, double? metros, int? minutos, string falta)
    {
        var r = VelocidadEsperadaReglas.Evaluar(mangas, (decimal?)metros, minutos);
        Assert.Null(r.MetrosPorMinuto);
        Assert.False(r.TieneValor);
        Assert.Null(r.Cuenta);
        Assert.Equal(falta, r.Falta);
        Assert.Null(VelocidadEsperadaReglas.MetrosPorMinuto(mangas, (decimal?)metros, minutos));
    }

    [Fact]
    public void ElFijoDe670YaNoExiste()
    {
        // La regla vieja (TableroIndicadoresReglas.VelocidadReferenciaMetrosMinuto = 670) se sacó: la referencia sale del producto.
        Assert.Null(typeof(TableroIndicadoresReglas).GetField("VelocidadReferenciaMetrosMinuto"));
    }
}
