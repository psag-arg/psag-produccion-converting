using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1251 ajuste · Qué velocidad se muestra (<see cref="VelocidadVisibleReglas"/>): minuto parcial (&lt; 30 s de marcha), tope a la
/// máxima de la línea (700 por defecto), eje, "Ahora" con el último minuto parcial y la media sin cambios.
/// </summary>
public class VelocidadVisibleReglasTests
{
    private static DateTimeOffset H(int hora, int minuto) => new(2026, 12, 29, hora, minuto, 0, TimeSpan.FromHours(-3));

    private static SegmentoVelocidad Rango(DateTimeOffset desde, decimal mangas, int segundos, decimal metros = 30.7m) =>
        new(TipoSegmentoVelocidad.RANGO, desde, 1, mangas, segundos / 60m, metros, 0);

    [Fact]
    public void Caso0929_12SegundosY6_8Mangas_EsParcial_30SegundosNo()
    {
        var r = Rango(H(9, 29), 6.8m, 12);
        Assert.Equal(1043.8m, r.MetrosPorMinuto);                    // la cuenta no cambia (6,8 × 30,7 ÷ 0,2)
        Assert.True(VelocidadVisibleReglas.EsParcial(r.Minutos, r.MinutosCorrida));
        Assert.False(VelocidadVisibleReglas.EsParcial(1, 30 / 60m));   // 30 s sí se dibuja
        Assert.True(VelocidadVisibleReglas.EsParcial(1, 29 / 60m));
        Assert.False(VelocidadVisibleReglas.EsParcial(3, 10 / 60m));   // un rango largo (T-1115) no es parcial
        Assert.True(VelocidadVisibleReglas.EsParcial(1, 40 / 60m, 45)); // configurable
        Assert.True(VelocidadVisibleReglas.EsParcial(1, 25 / 60m, 0));  // fuera de rango: vuelve a 30
    }

    [Fact]
    public void Tope_Maxima_Y_Escala()
    {
        Assert.Equal(700m, VelocidadVisibleReglas.Maxima(null));
        Assert.Equal(650m, VelocidadVisibleReglas.Maxima(650m));
        Assert.Equal(700m, VelocidadVisibleReglas.Maxima(5m));        // fuera de rango: por defecto
        Assert.Equal(700m, VelocidadVisibleReglas.Topear(1043.8m, 700m));
        Assert.Equal(697m, VelocidadVisibleReglas.Topear(697m, 700m));
        Assert.Equal(1043.8m, VelocidadVisibleReglas.Topear(1043.8m, null));   // sin tope (mangas/min)
        Assert.Equal(800m, VelocidadVisibleReglas.TopeEscala(700m));  // 770 → 800 (rayas cada 200)
        Assert.True(VelocidadVisibleReglas.TopeEscala(700m) <= 700m + 100m);
        Assert.NotNull(VelocidadVisibleReglas.MotivoMaximaInvalida(50m));
        Assert.Null(VelocidadVisibleReglas.MotivoMaximaInvalida(null));
    }

    [Fact]
    public void Ahora_ConUltimoMinutoParcial_TomaElUltimoValido_YLaMediaNoCambia()
    {
        var segmentos = new List<SegmentoVelocidad> { Rango(H(9, 27), 22.7m, 60), Rango(H(9, 28), 22.7m, 60), Rango(H(9, 29), 6.8m, 12) };
        var v = new VelocidadCorrida(segmentos);

        Assert.Equal(1043.8m, v.Actual);                             // el de antes
        Assert.Equal(696.9m, v.ActualVisible());                     // el último minuto válido
        // La media pondera por segundos: (22,7+22,7+6,8) × 30,7 ÷ 2,2 min = 728,4 (igual que antes; se topea sólo al mostrarla).
        Assert.Equal(728.4m, v.Promedio);
        Assert.Equal(700m, VelocidadVisibleReglas.Topear(v.Promedio, 700m));

        var conParada = new VelocidadCorrida([.. segmentos, new SegmentoVelocidad(TipoSegmentoVelocidad.PARADA, H(9, 30), 5, 0m, 0m, null, -1), Rango(H(9, 35), 3m, 10)]);
        Assert.Equal(0m, conParada.ActualVisible());                 // parcial después de una parada: "Ahora" = la parada (0)
        Assert.Null(new VelocidadCorrida([Rango(H(9, 29), 6.8m, 12)]).ActualVisible());
    }
}
