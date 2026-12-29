using PSAG.Mantenimiento.Domain.Services;
using Xunit.Abstractions;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1115 · Velocidad de corrida (<see cref="VelocidadCorridaReglas"/>). T-779 hija (29/12/2026): un rango por minuto de
/// corrida (antes, T-1115, rangos de 3 min). Partición de las corridas, corte por parada y por cambio de producto, minutos
/// parciales con sus segundos de marcha, media ponderada por tiempo (igual con rangos de 1 o de 3), "Ahora" y el caso de la
/// reunión (4.200 mangas en 480 min a 80 m = 700 m/min).
/// </summary>
public class VelocidadCorridaReglasTests
{
    private const int Cam = 10;
    private readonly ITestOutputHelper _salida;

    public VelocidadCorridaReglasTests(ITestOutputHelper salida) => _salida = salida;

    private static DateTimeOffset H(int hora, int minuto = 0) => new(2026, 12, 3, hora, minuto, 0, TimeSpan.FromHours(-3));

    private static MinutoConteo M(DateTimeOffset minuto, decimal mangas, short marcha = 60, short sinSenal = 0) =>
        new(Cam, minuto, mangas, marcha, sinSenal);

    /// <summary>Minutos seguidos desde <paramref name="desde"/> con las mangas dadas (60 s de marcha si mangas &gt; 0; si no, parada).</summary>
    private static IEnumerable<MinutoConteo> Serie(DateTimeOffset desde, params decimal[] mangas) =>
        mangas.Select((m, i) => M(desde.AddMinutes(i), m, (short)(m > 0 ? 60 : 0)));

    private static readonly TramoMetraje[] Sh30 = [new(H(5), H(13), 30m)];

    /// <summary>El cálculo VIEJO (T-770/T-798): media = Σ mangas de los minutos con algo de marcha × m ÷ cantidad de esos minutos.</summary>
    private static decimal? MediaVieja(IEnumerable<MinutoConteo> minutos, decimal metrosPorManga)
    {
        var enMarcha = minutos.GroupBy(m => m.Minuto).Where(g => g.Any(m => m.SegundosMarcha > 0)).ToList();
        return enMarcha.Count == 0 ? null : Math.Round(enMarcha.Sum(g => g.Sum(m => m.Cantidad)) * metrosPorManga / enMarcha.Count, 1);
    }

    [Fact]
    public void MinutosRango_EsUnMinuto() => Assert.Equal(1, VelocidadCorridaReglas.MinutosRango);

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "0+1")]
    [InlineData(2, "0+1 1+1")]
    [InlineData(5, "0+1 1+1 2+1 3+1 4+1")]
    public void Rangos_UnoPorMinuto_SinResto(int minutos, string esperado) =>
        Assert.Equal(esperado, string.Join(" ", VelocidadCorridaReglas.Rangos(minutos).Select(r => $"{r.Desde}+{r.Largo}")));

    /// <summary>La partición general sigue siendo la de T-1115 con otro largo (la usa la comparación 3 vs. 1).</summary>
    [Theory]
    [InlineData(1, "0+1")]
    [InlineData(2, "0+2")]
    [InlineData(3, "0+3")]
    [InlineData(5, "0+5")]
    [InlineData(6, "0+3 3+3")]
    [InlineData(8, "0+3 3+5")]
    [InlineData(10, "0+3 3+3 6+4")]
    public void Rangos_DeATres_ElRestoSeUneAlUltimo(int minutos, string esperado) =>
        Assert.Equal(esperado, string.Join(" ", VelocidadCorridaReglas.Rangos(minutos, 3).Select(r => $"{r.Desde}+{r.Largo}")));

    [Fact]
    public void Corrida_De10Minutos_UnRangoPorMinuto()
    {
        var minutos = Serie(H(6), 22, 23, 22, 23, 22, 23, 22, 22, 23, 22).ToList();

        var v = VelocidadCorridaReglas.Calcular(minutos, Cam, Sh30, H(6), H(6, 10));

        Assert.Equal(Enumerable.Repeat(1, 10), v.Segmentos.Select(s => s.Minutos));
        Assert.All(v.Segmentos, s => Assert.Equal(TipoSegmentoVelocidad.RANGO, s.Tipo));
        Assert.Equal(Enumerable.Range(0, 10).Select(i => H(6, i)), v.Segmentos.Select(s => s.Desde));
        Assert.Equal([660m, 690m, 660m, 690m, 660m, 690m, 660m, 660m, 690m, 660m], v.Segmentos.Select(s => s.MetrosPorMinuto));  // 22/23 × 30
        Assert.Equal(224m, v.Mangas);
        Assert.Equal(10m, v.MinutosCorrida);
        Assert.Equal(672m, v.Promedio);                              // 224 × 30 ÷ 10 (igual que con rangos de 3)
        Assert.Equal(660m, v.Actual);                                // el último minuto de corrida
    }

    /// <summary>Con largo 3 (parámetro de <c>Calcular</c>) se reproduce exacto el comportamiento T-1115 (3 + 3 + 4 con el resto unido).</summary>
    [Fact]
    public void ConRangoDe3_ReproduceT1115_TresRangosDe3_YElSueltoSeUneAlUltimo()
    {
        var minutos = Serie(H(6), 22, 23, 22, 23, 22, 23, 22, 22, 23, 22).ToList();

        var v = VelocidadCorridaReglas.Calcular(minutos, Cam, Sh30, H(6), H(6, 10), minutosRango: 3);

        Assert.Equal([3, 3, 4], v.Segmentos.Select(s => s.Minutos));
        Assert.Equal([H(6), H(6, 3), H(6, 6)], v.Segmentos.Select(s => s.Desde));
        Assert.Equal([670m, 680m, 667.5m], v.Segmentos.Select(s => s.MetrosPorMinuto));   // 67, 68 y 89 mangas × 30 ÷ 3, 3 y 4
        Assert.Equal(672m, v.Promedio);
        Assert.Equal(667.5m, v.Actual);
    }

    [Fact]
    public void Corrida_DeUnMinuto_EsUnRangoSolo()
    {
        var v = VelocidadCorridaReglas.Calcular(Serie(H(6), 0, 22, 0).ToList(), Cam, Sh30, H(6), H(6, 3));

        Assert.Equal(["PARADA 06:00 1", "RANGO 06:01 1", "PARADA 06:02 1"], v.Segmentos.Select(s => $"{s.Tipo} {s.Desde:HH:mm} {s.Minutos}"));
        Assert.Equal(660m, v.Segmentos[1].MetrosPorMinuto);
        Assert.Equal(660m, v.Promedio);
        Assert.Equal(0m, v.Actual);
    }

    [Fact]
    public void Corrida_QueTerminaAntesDeUnaDetencion_ElRestoNoSeMezclaConLaParada()
    {
        // 5 min de corrida, 3 min parada (filas sin marcha), 2 min de corrida, 2 min parada
        var minutos = Serie(H(6), 22, 22, 22, 22, 20, 0, 0, 0, 21, 21, 0, 0).ToList();

        var v = VelocidadCorridaReglas.Calcular(minutos, Cam, Sh30, H(6), H(6, 12));

        Assert.Equal(["RANGO 06:00 1", "RANGO 06:01 1", "RANGO 06:02 1", "RANGO 06:03 1", "RANGO 06:04 1", "PARADA 06:05 3",
                      "RANGO 06:08 1", "RANGO 06:09 1", "PARADA 06:10 2"],
            v.Segmentos.Select(s => $"{s.Tipo} {s.Desde:HH:mm} {s.Minutos}"));
        Assert.Equal([660m, 660m, 660m, 660m, 600m, 0m, 630m, 630m, 0m], v.Segmentos.Select(s => s.MetrosPorMinuto));  // la parada en 0
        Assert.Equal(0m, v.Actual);                                  // lo último es una parada
        Assert.Equal(7m, v.MinutosCorrida);
        Assert.Equal(642.9m, v.Promedio);                            // 150 × 30 ÷ 7
    }

    [Fact]
    public void CambioDeProducto_EnMedioDeUnRango_CortaElRango()
    {
        // 4 min SH 30 (22/min) y, sin parar, 4 min SH 50 (13/min); el cambio es a las 06:04
        var minutos = Serie(H(6), 22, 22, 22, 22, 13, 13, 13, 13).ToList();
        TramoMetraje[] tramos = [new(H(5), H(6, 4), 30m), new(H(6, 4), H(13), 50m)];

        var v = VelocidadCorridaReglas.Calcular(minutos, Cam, tramos, H(6), H(6, 8));

        Assert.Equal(["06:00 1 30 660,0", "06:01 1 30 660,0", "06:02 1 30 660,0", "06:03 1 30 660,0",
                      "06:04 1 50 650,0", "06:05 1 50 650,0", "06:06 1 50 650,0", "06:07 1 50 650,0"],
            v.Segmentos.Select(s => $"{s.Desde:HH:mm} {s.Minutos} {s.MetrosPorManga:0} {s.MetrosPorMinuto.ToString("0.0", new System.Globalization.CultureInfo("es-AR"))}"));
        Assert.Equal([0, 0, 0, 0, 1, 1, 1, 1], v.Segmentos.Select(s => s.Tramo));
        Assert.Equal((88m, 4m), v.DelTramo(0));
        Assert.Equal((52m, 4m), v.DelTramo(1));
        Assert.Equal(655m, v.Promedio);                              // (88 × 30 + 52 × 50) ÷ 8
    }

    [Fact]
    public void MinutosParciales_CuentanConSusSegundosDeMarcha()
    {
        // 06:00-06:02 completos (22/min); 06:03 corre 20 s (7 mangas) y para; 06:04-06:05 parada;
        // 06:06 arranca a los 30 s (11 mangas en 30 s); 06:07-06:08 completos
        var minutos = new List<MinutoConteo>
        {
            M(H(6, 0), 22), M(H(6, 1), 22), M(H(6, 2), 22), M(H(6, 3), 7, 20),
            M(H(6, 4), 0, 0), M(H(6, 5), 0, 0),
            M(H(6, 6), 11, 30), M(H(6, 7), 22), M(H(6, 8), 22)
        };

        var v = VelocidadCorridaReglas.Calcular(minutos, Cam, Sh30, H(6), H(6, 9));

        Assert.Equal(["RANGO 06:00 1", "RANGO 06:01 1", "RANGO 06:02 1", "RANGO 06:03 1", "PARADA 06:04 2",
                      "RANGO 06:06 1", "RANGO 06:07 1", "RANGO 06:08 1"],
            v.Segmentos.Select(s => $"{s.Tipo} {s.Desde:HH:mm} {s.Minutos}"));
        Assert.Equal(20m / 60m, v.Segmentos[3].MinutosCorrida);
        Assert.Equal(630m, v.Segmentos[3].MetrosPorMinuto);          // 7 × 30 ÷ 0,333: el minuto parcial cuenta sus 20 s
        Assert.Equal(0.5m, v.Segmentos[5].MinutosCorrida);
        Assert.Equal(660m, v.Segmentos[5].MetrosPorMinuto);          // 11 × 30 ÷ 0,5
        Assert.Equal(660m, v.Segmentos[0].MetrosPorMinuto);
        Assert.Equal(658.3m, v.Promedio);                            // 128 × 30 ÷ 5,833 min de corrida
        Assert.Equal(548.6m, MediaVieja(minutos, 30m));              // el viejo: 128 × 30 ÷ 7 minutos "en marcha" (parciales como 60 s)
    }

    [Fact]
    public void TurnoConVariasDetenciones_LaMediaEsLaPonderadaPorTiempo_DeLosRangosYDeLosMinutos()
    {
        var rnd = new Random(1115);
        var minutos = new List<MinutoConteo>();
        var hora = H(5);
        foreach (var (corre, para) in new[] { (47, 12), (5, 1), (130, 25), (2, 3), (61, 40), (90, 0) })
        {
            for (var i = 0; i < corre; i++, hora = hora.AddMinutes(1))
                minutos.Add(i == corre - 1 && para > 0 ? M(hora, rnd.Next(3, 15), (short)(10 * rnd.Next(1, 6))) : M(hora, rnd.Next(20, 25)));
            for (var i = 0; i < para; i++, hora = hora.AddMinutes(1))
                minutos.Add(M(hora, 0, 0));
        }

        var v = VelocidadCorridaReglas.Calcular(minutos, Cam, Sh30, H(5), hora);

        var mangas = minutos.Where(m => m.SegundosMarcha > 0).Sum(m => m.Cantidad);
        var minutosCorrida = minutos.Sum(m => m.SegundosMarcha) / 60m;
        Assert.Equal(mangas, v.Mangas);
        Assert.Equal(minutosCorrida, v.MinutosCorrida);
        Assert.Equal(Math.Round(mangas * 30m / minutosCorrida, 1, MidpointRounding.AwayFromZero), v.Promedio);
        var rangos = v.Rangos.ToList();
        var ponderada = rangos.Sum(r => r.Mangas * 30m / r.MinutosCorrida * r.MinutosCorrida) / rangos.Sum(r => r.MinutosCorrida);
        Assert.Equal(v.Promedio, Math.Round(ponderada, 1, MidpointRounding.AwayFromZero));
        Assert.Equal(5, v.Segmentos.Count(s => s.EsParada));        // la última corrida no para
        Assert.All(rangos, r => Assert.Equal(1, r.Minutos));
        Assert.Equal(minutos.Count, v.Segmentos.Sum(s => s.Minutos));   // ningún minuto se pierde
    }

    [Fact]
    public void SinDatos_SinSenal_SinMetraje_UOtraCamara_CortanSinSerParada()
    {
        var minutos = new List<MinutoConteo>
        {
            M(H(6, 0), 22), M(H(6, 1), 22),
            // 06:02 sin fila: sin datos
            M(H(6, 3), 22), M(H(6, 4), 0, 0, 60),                    // 06:04 sin señal: sin datos, no parada
            M(H(6, 5), 22),
            new(99, H(6, 5), 500, 60)                                // otra cámara: no suma
        };

        var v = VelocidadCorridaReglas.Calcular(minutos, Cam, Sh30, H(6), H(6, 6));

        Assert.Equal(["06:00 1", "06:01 1", "06:03 1", "06:05 1"], v.Segmentos.Select(s => $"{s.Desde:HH:mm} {s.Minutos}"));
        Assert.All(v.Segmentos, s => Assert.False(s.EsParada));
        Assert.Equal([660m, 660m, null, 660m, null, 660m], v.PorMinuto(H(6), 6));

        Assert.Empty(VelocidadCorridaReglas.Calcular(minutos, null, Sh30, H(6), H(6, 6)).Segmentos);
        Assert.Empty(VelocidadCorridaReglas.Calcular(minutos, Cam, [new TramoMetraje(H(5), H(13), null)], H(6), H(6, 6)).Segmentos);
        Assert.Empty(VelocidadCorridaReglas.Calcular(minutos, Cam, Sh30, H(7), H(6)).Segmentos);
        Assert.Null(VelocidadCorrida.Vacia.Promedio);
        Assert.Null(VelocidadCorrida.Vacia.Actual);
    }

    [Fact]
    public void PorMinuto_CadaMinutoLlevaLaVelocidadDeSuRango_QueEsLaDelMinuto()
    {
        var v = VelocidadCorridaReglas.Calcular(Serie(H(6), 21, 22, 23, 0, 23, 23, 23, 22).ToList(), Cam, Sh30, H(6), H(6, 8));

        // Rangos de 1 minuto: cada minuto, sus mangas × 30 (con rangos de 3 eran escalones 660/682,5); la parada en 0
        Assert.Equal([630m, 660m, 690m, 0m, 690m, 690m, 690m, 660m], v.PorMinuto(H(6), 8));
    }

    /// <summary>
    /// T-779 hija · La media (y las mangas y minutos de corrida de cada tramo, que usa Presupuesto vs. real) no dependen del
    /// largo del rango: sobre el mismo set, con rangos de 3 (T-1115) y de 1 dan exactamente lo mismo.
    /// </summary>
    [Fact]
    public void Media_ConRangosDe3_YDe1_EsLaMisma()
    {
        var rnd = new Random(779);
        var minutos = new List<MinutoConteo>();
        var hora = H(5);
        foreach (var (corre, para) in new[] { (47, 12), (5, 1), (130, 25), (2, 3), (1, 4), (61, 40), (90, 0) })
        {
            for (var i = 0; i < corre; i++, hora = hora.AddMinutes(1))
                minutos.Add(i == corre - 1 && para > 0 ? M(hora, rnd.Next(3, 15), (short)(10 * rnd.Next(1, 6))) : M(hora, rnd.Next(5, 25)));
            for (var i = 0; i < para; i++, hora = hora.AddMinutes(1))
                minutos.Add(M(hora, 0, 0));
        }
        TramoMetraje[] tramos = [new(H(5), H(7, 10), 30m), new(H(7, 10), H(23), 50m)];   // cambio de producto en medio de una corrida

        var de3 = VelocidadCorridaReglas.Calcular(minutos, Cam, tramos, H(5), hora, minutosRango: 3);
        var de1 = VelocidadCorridaReglas.Calcular(minutos, Cam, tramos, H(5), hora);

        Assert.True(de3.Rangos.Count() < de1.Rangos.Count());
        Assert.Equal(de1.Rangos.Count(), minutos.Count(m => m.SegundosMarcha > 0));   // uno por minuto de corrida
        Assert.Equal(de3.Promedio, de1.Promedio);
        Assert.Equal(de3.Mangas, de1.Mangas);
        Assert.Equal(de3.MinutosCorrida, de1.MinutosCorrida);
        Assert.Equal(de3.Metros, de1.Metros);
        Assert.Equal(de3.DelTramo(0), de1.DelTramo(0));
        Assert.Equal(de3.DelTramo(1), de1.DelTramo(1));
        Assert.Equal(de3.Segmentos.Where(s => s.EsParada).Select(s => (s.Desde, s.Minutos)),
                     de1.Segmentos.Where(s => s.EsParada).Select(s => (s.Desde, s.Minutos)));   // las paradas en 0, iguales

        var reunion = Reunion(H(5), 480, i => i % 4 == 3 ? 8 : 9);
        TramoMetraje[] tramo80 = [new(H(5), H(13), 80m)];
        Assert.Equal(VelocidadCorridaReglas.Calcular(reunion, Cam, tramo80, H(5), H(13), minutosRango: 3).Promedio,
                     VelocidadCorridaReglas.Calcular(reunion, Cam, tramo80, H(5), H(13)).Promedio);
    }

    // ===================== Caso de la reunión (03/12) =====================

    /// <summary>480 min de corrida, 8 y 9 mangas por minuto (9, 9, 9, 8 → 8,75 de media): 4.200 mangas.</summary>
    private static List<MinutoConteo> Reunion(DateTimeOffset desde, int minutos, Func<int, decimal> mangas) =>
        Enumerable.Range(0, minutos).Select(i => M(desde.AddMinutes(i), mangas(i))).ToList();

    [Fact]
    public void Reunion_4200MangasEn480MinDeCorrida_A80m_Da700Exactos()
    {
        TramoMetraje[] tramo80 = [new(H(5), H(13), 80m)];
        var minutos = Reunion(H(5), 480, i => i % 4 == 3 ? 8 : 9);
        Assert.Equal(4200m, minutos.Sum(m => m.Cantidad));

        var v = VelocidadCorridaReglas.Calcular(minutos, Cam, tramo80, H(5), H(13));

        Assert.Equal(700m, v.Promedio);                               // 4.200 × 80 ÷ 480
        Assert.Equal(480, v.Rangos.Count());                          // un rango por minuto de corrida
        // La media es la misma que el cálculo viejo (los minutos son completos) y que con rangos de 3 min; el gráfico por
        // minuto vuelve a mostrar la cuantización de mangas enteras (8/9 → 640/720; con rangos de 3 era 693,3-720).
        Assert.Equal(700m, MediaVieja(minutos, 80m));
        Assert.Equal(640m, v.Rangos.Min(r => r.MetrosPorMinuto));
        Assert.Equal(720m, v.Rangos.Max(r => r.MetrosPorMinuto));
        _salida.WriteLine($"Reunión sin paradas: nuevo {v.Promedio} m/min, viejo {MediaVieja(minutos, 80m)} m/min; gráfico por minuto 640-720");
    }

    [Fact]
    public void Reunion_ConParadasYMinutosParciales_ElNuevoSigueDando700_ElViejoNo()
    {
        // La misma corrida (480 min = 28.800 s, 4.200 mangas a 80 m) partida por 6 paradas de 10 min. Cada parada deja dos
        // minutos parciales de 30 s (el que para y el que arranca), con 4 y 5 mangas; los minutos completos van 9/8.
        var minutos = new List<MinutoConteo>();
        var hora = H(5);
        var nueve = 354;   // 354 × 9 + 120 × 8 + 6 × (4 + 5) = 4.200 mangas; 474 min + 12 × 30 s = 480 min de corrida
        var ocho = 120;
        for (var corrida = 0; corrida < 7; corrida++)
        {
            var completos = corrida < 6 ? 68 : 474 - 6 * 68;
            if (corrida > 0) { minutos.Add(M(hora, 5, 30)); hora = hora.AddMinutes(1); }
            for (var i = 0; i < completos; i++, hora = hora.AddMinutes(1))
            {
                var nueveAhora = nueve > 0 && (ocho == 0 || i % 4 != 3);
                minutos.Add(M(hora, nueveAhora ? 9 : 8));
                if (nueveAhora) nueve--; else ocho--;
            }
            if (corrida < 6)
            {
                minutos.Add(M(hora, 4, 30)); hora = hora.AddMinutes(1);
                for (var i = 0; i < 10; i++, hora = hora.AddMinutes(1))
                    minutos.Add(M(hora, 0, 0));
            }
        }
        Assert.Equal(0, nueve + ocho);
        Assert.Equal(4200m, minutos.Sum(m => m.Cantidad));
        Assert.Equal(480m, minutos.Sum(m => m.SegundosMarcha) / 60m);

        var v = VelocidadCorridaReglas.Calcular(minutos, Cam, [new TramoMetraje(H(5), H(23), 80m)], H(5), hora);
        var vieja = MediaVieja(minutos, 80m);

        Assert.Equal(700m, v.Promedio);
        Assert.Equal(691.4m, vieja);                                  // 4.200 × 80 ÷ 486 minutos "en marcha"
        Assert.Equal(6, v.Segmentos.Count(s => s.EsParada));
        // Metros ÷ minutos de reloj (corrida + paradas, 546 min): 615,4. Es otra magnitud (productividad), no la velocidad.
        Assert.Equal(546, minutos.Count);
        Assert.Equal(615.4m, Math.Round(4200m * 80m / minutos.Count, 1));
        _salida.WriteLine($"Reunión con 6 paradas y 12 minutos parciales: nuevo {v.Promedio} m/min, viejo {vieja} m/min");
    }
}
