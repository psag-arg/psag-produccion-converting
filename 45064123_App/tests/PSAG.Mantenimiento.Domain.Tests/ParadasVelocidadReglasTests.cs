using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1252 · Paradas del gráfico de velocidad que llegan al mínimo para crear una detención (<see cref="ParadasVelocidadReglas"/>):
/// duración con los minutos parciales vecinos, umbral de la cámara (no fijo en 5), cruce con las detenciones registradas.
/// </summary>
public class ParadasVelocidadReglasTests
{
    private static DateTimeOffset H(int hora, int minuto = 0, int segundo = 0) => new(2026, 12, 29, hora, minuto, segundo, TimeSpan.FromHours(-3));

    private static SegmentoVelocidad Rango(DateTimeOffset desde, int segundosMarcha = 60) =>
        new(TipoSegmentoVelocidad.RANGO, desde, 1, 20m, segundosMarcha / 60m, 30m, 0);

    private static SegmentoVelocidad Parada(DateTimeOffset desde, int minutos) =>
        new(TipoSegmentoVelocidad.PARADA, desde, minutos, 0m, 0m, null, -1);

    private static DetencionEnGrafico Det(long id, DateTimeOffset desde, DateTimeOffset hasta, bool camara = true) => new(id, desde, hasta, camara);

    [Fact]
    public void Duracion_SumaLosSegundosSinMarchaDeLosMinutosParcialesVecinos()
    {
        // 10:10 corre 20 s y para; 10:11-10:14 parada (4 min); 10:15 arranca a los 30 s: 4 min + 40 s + 30 s = 310 s
        var p = Assert.Single(ParadasVelocidadReglas.Paradas(
            [Rango(H(10, 9)), Rango(H(10, 10), 20), Parada(H(10, 11), 4), Rango(H(10, 15), 30), Rango(H(10, 16))], 300, []));

        Assert.Equal(310, p.Segundos);
        Assert.Equal(H(10, 10, 20), p.Desde);
        Assert.Equal(H(10, 15, 30), p.Hasta);
        Assert.True(p.SuperaUmbral);              // con sólo los 4 minutos enteros no llegaba a 5
        Assert.True(p.Marcada);
    }

    [Fact]
    public void Duracion_UnHuecoSinDatosNoSuma()
    {
        // El rango de 10:20 no toca la parada (10:11-10:15): hay minutos sin datos en el medio.
        var p = Assert.Single(ParadasVelocidadReglas.Paradas([Parada(H(10, 11), 4), Rango(H(10, 20), 10)], 300, []));
        Assert.Equal(240, p.Segundos);
        Assert.False(p.SuperaUmbral);
        Assert.False(p.Marcada);
    }

    [Fact]
    public void ConDuracionMayorOIgualAlUmbral_MarcadaConSuDetencion_MenorSinMarca()
    {
        var segmentos = new[] { Parada(H(10), 5), Rango(H(10, 5)), Parada(H(11), 4), Rango(H(11, 4)) };
        var dets = new[] { Det(7, H(10), H(10, 5)) };

        var paradas = ParadasVelocidadReglas.Paradas(segmentos, 300, dets);

        Assert.Equal(2, paradas.Count);
        Assert.True(paradas[0].SuperaUmbral);                      // 5 min = el umbral (inclusive)
        Assert.Equal([7L], paradas[0].DetencionIds);
        Assert.False(paradas[1].SuperaUmbral);                     // 4 min, sin detención: sin marca
        Assert.Empty(paradas[1].DetencionIds);
        Assert.False(paradas[1].Marcada);
    }

    [Fact]
    public void UmbralDeLaCamara_3Minutos_CambiaQueSeMarca()
    {
        var segmentos = new[] { Parada(H(10), 4), Rango(H(10, 4)), Parada(H(11), 2), Rango(H(11, 2)) };

        var con5 = ParadasVelocidadReglas.Paradas(segmentos, 300, []);
        var con3 = ParadasVelocidadReglas.Paradas(segmentos, 180, []);

        Assert.Equal([false, false], con5.Select(p => p.Marcada));
        Assert.Equal([true, false], con3.Select(p => p.Marcada));  // 4 min llega a 3; 2 min, no
    }

    [Fact]
    public void UmbralFueraDeRango_VuelveAlPorDefecto()
    {
        var p = Assert.Single(ParadasVelocidadReglas.Paradas([Parada(H(10), 4)], 5, []));   // 5 s no es válido: 5 min
        Assert.False(p.SuperaUmbral);
    }

    [Fact]
    public void SinDetencionRegistrada_MarcadaSinIds()
    {
        var p = Assert.Single(ParadasVelocidadReglas.Paradas([Parada(H(10), 12)], 300, [Det(1, H(9), H(9, 30))]));
        Assert.True(p.Marcada);
        Assert.Empty(p.DetencionIds);
    }

    [Fact]
    public void DebajoDelUmbral_SoloSeCruzaConDetencionesDeCamara()
    {
        var segmentos = new[] { Parada(H(10), 4) };

        // La cámara creó la detención (midió al segundo 5:05): se marca aunque el gráfico redondee a 4 min.
        var deCamara = Assert.Single(ParadasVelocidadReglas.Paradas(segmentos, 300, [Det(3, H(9, 59, 55), H(10, 5))]));
        Assert.Equal([3L], deCamara.DetencionIds);
        Assert.True(deCamara.Marcada);
        Assert.False(deCamara.SuperaUmbral);

        // Una manual larga que tapa un microcorte no lo marca.
        var manual = Assert.Single(ParadasVelocidadReglas.Paradas(segmentos, 300, [Det(4, H(9, 30), H(10, 30), camara: false)]));
        Assert.Empty(manual.DetencionIds);
        Assert.False(manual.Marcada);
    }

    [Fact]
    public void VariasDetenciones_SeSuperponen_SinTocarLasDeAlLado()
    {
        var p = Assert.Single(ParadasVelocidadReglas.Paradas([Parada(H(10), 20)], 300,
        [
            Det(1, H(10), H(10, 8)), Det(2, H(10, 8), H(10, 20), camara: false),
            Det(3, H(9, 30), H(10)),        // termina justo cuando empieza la parada: no se superpone
            Det(4, H(10, 20), H(10, 30))    // empieza cuando termina: tampoco
        ]));
        Assert.Equal([1L, 2L], p.DetencionIds);
    }

    [Fact]
    public void Intervalo_ArranqueDeclarado_Detectado_SigueParada_OMinutos()
    {
        var hasta = H(12);
        Detencion D(DateTimeOffset? parada, DateTimeOffset? arranque, DateTimeOffset? detectado, EstadoDetencion estado, int minutos = 0) => new()
        {
            DetencionId = 9, FechaHoraParada = parada, FechaHoraArranque = arranque, FechaHoraArranqueDetectada = detectado,
            EstadoActual = estado, MinutosEfectivos = minutos, OrigenRegistro = OrigenRegistroDetencion.CAMARA
        };

        Assert.Null(ParadasVelocidadReglas.Intervalo(D(null, null, null, EstadoDetencion.REGISTRADA, 10), hasta));
        Assert.Equal(H(10, 20), ParadasVelocidadReglas.Intervalo(D(H(10), H(10, 20), H(10, 25), EstadoDetencion.REGISTRADA, 20), hasta)!.Hasta);
        Assert.Equal(H(10, 25), ParadasVelocidadReglas.Intervalo(D(H(10), null, H(10, 25), EstadoDetencion.REGISTRADA, 20), hasta)!.Hasta);
        Assert.Equal(hasta, ParadasVelocidadReglas.Intervalo(D(H(10), null, null, EstadoDetencion.PENDIENTE_JUSTIFICACION), hasta)!.Hasta);
        var manual = ParadasVelocidadReglas.Intervalo(D(H(10), null, null, EstadoDetencion.REGISTRADA, 15), hasta)!;
        Assert.Equal(H(10, 15), manual.Hasta);
        Assert.True(manual.DeCamara);
    }
}

/// <summary>T-1253 · El gráfico no marca las paradas de rodillo girando de una línea "solo rodillo".</summary>
public class ParadasVelocidadSoloRodilloTests
{
    private static DateTimeOffset H(int hora, int minuto = 0, int segundo = 0) => new(2026, 12, 29, hora, minuto, segundo, TimeSpan.FromHours(-3));

    private static SegmentoVelocidad Parada(DateTimeOffset desde, int minutos) =>
        new(TipoSegmentoVelocidad.PARADA, desde, minutos, 0m, 0m, null, -1);

    [Fact]
    public void ParadaQueSoloTapaParadasQueNoCuentan_NoLlegaAlUmbral_LaQueTapaUnaQueCuenta_Si()
    {
        var segmentos = new[] { Parada(H(9, 12), 7), Parada(H(10, 0), 7), Parada(H(11, 0), 7) };
        var camara = new[]
        {
            new ParadaCamaraEnGrafico(H(9, 12, 5), H(9, 19), false),                                // SIN_MANGAS, solo rodillo
            new ParadaCamaraEnGrafico(H(10, 0, 5), H(10, 3), false), new ParadaCamaraEnGrafico(H(10, 3), H(10, 7), true),
        };
        var p = ParadasVelocidadReglas.Paradas(segmentos, 300, [], camara);

        Assert.Equal([false, true, true], p.Select(x => x.SuperaUmbral));   // la de las 11 no tapa ninguna: por duración
        Assert.Equal([true, false, false], p.Select(x => x.NoCuenta));
        Assert.False(p[0].Marcada);
    }

    [Fact]
    public void ParadaQueNoCuenta_ConDetencionDeCamara_SeMarcaIgual()
    {
        var p = Assert.Single(ParadasVelocidadReglas.Paradas([Parada(H(9, 12), 7)], 300,
            [new DetencionEnGrafico(7, H(9, 12), H(9, 19), true)], [new ParadaCamaraEnGrafico(H(9, 12), H(9, 19), false)]));
        Assert.False(p.SuperaUmbral);
        Assert.Equal([7L], p.DetencionIds);
        Assert.True(p.Marcada);
    }
}
