using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

public class HoraPlantaTests
{
    private static readonly TimeZoneInfo Argentina = TimeZoneInfo.FindSystemTimeZoneById("America/Argentina/Buenos_Aires");

    [Fact]
    public void UnaParadaCargadaALas9_SeVeALas9AunqueLaBaseLaDevuelvaEnUtc()
    {
        var cargada = TiempoManualCalculador.Calcular(new DateOnly(2026, 3, 10), new TimeOnly(9, 0), new TimeOnly(9, 25), Argentina);
        var leidaDeLaBase = cargada.Parada.ToUniversalTime();

        var enPlanta = HoraPlanta.En(leidaDeLaBase, Argentina)!.Value;

        Assert.Equal("09:00", enPlanta.ToString("HH:mm"));
        Assert.Equal(TimeSpan.FromHours(-3), enPlanta.Offset);
        Assert.Equal(cargada.Parada, enPlanta);
    }

    [Fact]
    public void ConOtroOffset_ConservaElInstanteYCambiaSoloLaHoraDePared()
    {
        var madrid = new DateTimeOffset(2026, 3, 10, 13, 0, 0, TimeSpan.FromHours(1));

        var enPlanta = HoraPlanta.En(madrid, Argentina)!.Value;

        Assert.Equal(new DateTime(2026, 3, 10, 9, 0, 0), enPlanta.DateTime);
        Assert.Equal(madrid, enPlanta);
    }

    [Fact]
    public void SinHora_DevuelveNull()
    {
        Assert.Null(HoraPlanta.En(null, Argentina));
    }

    // T-1143 N6a: "ayer" es el de la planta (UTC-3), no el del servidor (UTC) ni el del navegador.
    [Theory]
    [InlineData("2026-12-16T12:00:00Z", "2026-12-15")]
    [InlineData("2026-12-16T02:30:00Z", "2026-12-14")]   // 23:30 del 15 en la planta
    [InlineData("2026-12-16T03:00:00Z", "2026-12-15")]   // 00:00 del 16 en la planta
    public void Ayer_EnHoraDePlanta(string instanteUtc, string esperado)
    {
        var zona = TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");
        Assert.Equal(DateOnly.Parse(esperado, System.Globalization.CultureInfo.InvariantCulture),
            HoraPlanta.Ayer(zona, DateTimeOffset.Parse(instanteUtc, System.Globalization.CultureInfo.InvariantCulture)));
    }
}
