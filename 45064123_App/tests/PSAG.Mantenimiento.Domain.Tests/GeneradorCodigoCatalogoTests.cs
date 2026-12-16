using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>T-1118: código de catálogo generado desde el nombre (normalización, truncado y sufijos).</summary>
public class GeneradorCodigoCatalogoTests
{
    [Theory]
    [InlineData("FUTURA 3", "FUTURA 3")]
    [InlineData("Futura 3", "FUTURA 3")]
    [InlineData("  Línea   Ñandú ", "LINEA NANDU")]
    [InlineData("Cámara\tsalida\n T2", "CAMARA SALIDA T2")]
    [InlineData("Ü ç â è", "U C A E")]
    [InlineData("Rebobinadora/Gofrador 1", "REBOBINADORA/GOFRADOR 1")]
    public void Base_MayusculasSinAcentosYEspaciosColapsados(string nombre, string esperado) =>
        Assert.Equal(esperado, GeneradorCodigoCatalogo.Base(nombre, 50));

    [Fact]
    public void Base_SinEspacios_UsaGuiones() =>
        Assert.Equal("MANCHA-DE-TINTA", GeneradorCodigoCatalogo.Base("  Mancha  de tinta ", 50, sinEspacios: true));

    [Theory]
    [InlineData("T2 / Salida", "T2-SALIDA")]
    [InlineData("Cámara_10 (mesa)", "CAMARA-10-MESA")]
    [InlineData("---", "")]
    public void Base_SinEspacios_SoloLetrasYNumeros(string nombre, string esperado) =>
        Assert.Equal(esperado, GeneradorCodigoCatalogo.Base(nombre, 30, sinEspacios: true));

    [Fact]
    public void Base_SinCaracteresInvisiblesNiEmojis()
    {
        Assert.Equal("TANGO 2", GeneradorCodigoCatalogo.Base("Tan​go 2", 50));
        Assert.Equal("TANGO", GeneradorCodigoCatalogo.Base("Tango 😀", 50));
        Assert.Equal(string.Empty, GeneradorCodigoCatalogo.Base("​", 50));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("́")]   // sólo un acento suelto
    public void Base_NombreVacio_NoInventaCodigo(string? nombre) =>
        Assert.Equal(string.Empty, GeneradorCodigoCatalogo.Base(nombre, 50));

    [Fact]
    public void Base_TruncaAlLargoSinDejarSeparadorAlFinal()
    {
        Assert.Equal("ABCDE", GeneradorCodigoCatalogo.Base("abcdefgh", 5));
        Assert.Equal("ABCD", GeneradorCodigoCatalogo.Base("abcd efgh", 5));          // "ABCD " → sin el espacio final
        Assert.Equal("AB", GeneradorCodigoCatalogo.Base("ab  cd", 3, sinEspacios: true)); // "AB-" → "AB"
    }

    [Fact]
    public void Candidato_PrimeroLaBaseDespuesConSufijoDentroDelLargo()
    {
        Assert.Equal("FUTURA 3", GeneradorCodigoCatalogo.Candidato("FUTURA 3", 1, 50));
        Assert.Equal("FUTURA 3-2", GeneradorCodigoCatalogo.Candidato("FUTURA 3", 2, 50));
        Assert.Equal("ABCDEFG-2", GeneradorCodigoCatalogo.Candidato("ABCDEFGHIJ", 2, 9));
        Assert.Equal("ABCDEF-10", GeneradorCodigoCatalogo.Candidato("ABCDEFGHIJ", 10, 9));
        Assert.Equal("AB-2", GeneradorCodigoCatalogo.Candidato("AB CD", 2, 5));       // "AB " recortado → "AB-2", no "AB -2"
    }

    [Fact]
    public void Elegir_SaltaLosOcupadosSinDistinguirMayusculas()
    {
        Assert.Equal("FUTURA 3", GeneradorCodigoCatalogo.Elegir("FUTURA 3", 50, ["", "TANGO 2", null]));
        Assert.Equal("FUTURA 3-2", GeneradorCodigoCatalogo.Elegir("FUTURA 3", 50, ["futura 3"]));
        Assert.Equal("FUTURA 3-4", GeneradorCodigoCatalogo.Elegir("FUTURA 3", 50, ["FUTURA 3", "Futura 3-2", "FUTURA 3-3 ", "FUTURA 3-5"]));
    }

    [Fact]
    public void Elegir_NombreLargo_TruncadoYConSufijoDentroDelLargo()
    {
        var baseCodigo = GeneradorCodigoCatalogo.Base(new string('a', 80), 50);
        Assert.Equal(new string('A', 50), baseCodigo);
        var segundo = GeneradorCodigoCatalogo.Elegir(baseCodigo, 50, [baseCodigo]);
        Assert.Equal(new string('A', 48) + "-2", segundo);
        Assert.Equal(50, segundo.Length);
    }

    [Fact]
    public void Elegir_SinBase_Falla() =>
        Assert.Throws<ArgumentException>(() => GeneradorCodigoCatalogo.Elegir("", 50, []));
}
