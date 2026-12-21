using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1143 (P4) · Ventana efectiva de cada tramo: los minutos del turno fuera de todo tramo van al tramo más cercano con la
/// MISMA regla del objetivo (T-805): principio → primero, final → último, medio → mitad y mitad. Turno T1 05–13 del 21/12.
/// </summary>
public class VentanasTramosTests
{
    private static DateTimeOffset H(int hora, int minuto = 0) => new(2026, 12, 21, hora, minuto, 0, TimeSpan.FromHours(-3));

    private static MinutoConteo M(DateTimeOffset minuto, decimal cantidad = 20) => new(1, minuto, cantidad, 60);

    private static List<MinutoConteo> Cada(DateTimeOffset desde, DateTimeOffset hasta) =>
        Enumerable.Range(0, (int)(hasta - desde).TotalMinutes).Select(i => M(desde.AddMinutes(i))).ToList();

    [Fact]
    public void HuecoDelPrincipio_VaAlPrimerTramo()
    {
        var v = ObjetivoTurnoReglas.VentanasEfectivas([new TramoParaObjetivo(H(5, 20), H(13))], H(5), H(13));
        Assert.Equal(new TramoParaObjetivo(H(5), H(13)), Assert.Single(v));
    }

    [Fact]
    public void HuecoDelFinal_VaAlUltimo_YElDelMedio_SeParteALaMitad()
    {
        // SH 30 05:00–07:00, nada 07:00–07:40, SH 50 07:40–12:00, nada 12:00–13:00 (cierre antes de hora)
        var v = ObjetivoTurnoReglas.VentanasEfectivas(
            [new TramoParaObjetivo(H(5), H(7)), new TramoParaObjetivo(H(7, 40), H(12))], H(5), H(13));
        Assert.Equal(new TramoParaObjetivo(H(5), H(7, 20)), v[0]);
        Assert.Equal(new TramoParaObjetivo(H(7, 20), H(13)), v[1]);

        // Cada minuto del turno cae en exactamente un tramo: la suma de los tramos = la del turno.
        var minutos = Cada(H(5), H(13));
        var suma = v.Sum(x => ProduccionOficialReglas.ConteoDelTramo(minutos, 1, x).Cantidad);
        Assert.Equal(ProduccionOficialReglas.ConteoDelTramo(minutos, 1, H(5), H(13)).Cantidad, suma);
        Assert.Equal(480 * 20m, suma);
    }

    [Fact]
    public void SinTramos_NoHayVentanas_YElRealEsSinProducto()
    {
        Assert.Empty(ObjetivoTurnoReglas.VentanasEfectivas([], H(5), H(13)));
        var real = ProduccionOficialReglas.RealSinProducto(1200, 60);
        Assert.Equal((1200m, EstadoRealProduccion.SinProducto, true), (real.Cantidad!.Value, real.Estado, real.Provisorio));
        Assert.Same(RealProduccion.SinDatos, ProduccionOficialReglas.RealSinProducto(0, 0));
    }

    [Fact]
    public void LaRegla_EsLaMismaQueLaDelObjetivo()
    {
        var tramos = new List<TramoParaObjetivo> { new(H(5, 10), H(8)), new(H(8, 30), H(11)), new(H(11), H(12, 50)) };
        var r = ObjetivoTurnoReglas.Repartir(tramos, H(5), H(13), 480);
        var v = ObjetivoTurnoReglas.VentanasEfectivas(tramos, H(5), H(13));
        for (var i = 0; i < tramos.Count; i++)
            Assert.Equal(r.MinutosTurno(i), (decimal)(v[i].Hasta - v[i].Desde).TotalMinutes);
    }

    private static TurnoProduccion Turno(EstadoTurnoProduccion estado, DateTimeOffset? finReal, params TurnoProduccionProducto[] tramos)
    {
        var tp = new TurnoProduccion { InicioProgramado = H(5), FinProgramado = H(13), InicioReal = H(5), FinReal = finReal, Estado = estado };
        foreach (var t in tramos)
            tp.Productos.Add(t);
        return tp;
    }

    private static TurnoProduccionProducto Tramo(long id, DateTimeOffset desde, DateTimeOffset? hasta, long? anuladoPor = null) =>
        new() { TurnoProduccionProductoId = id, Desde = desde, Hasta = hasta, AnuladoPorId = anuladoPor };

    [Fact]
    public void TurnoAbierto_ElTramoAbiertoVaHastaAhora_DesdeElInicioDelTurno()
    {
        // Entró a las 05:20 con "desde ahora"; son las 06:00.
        var tp = Turno(EstadoTurnoProduccion.ABIERTO, null, Tramo(1, H(5, 20), null));
        var v = Assert.Single(ProduccionOficialReglas.VentanasDelTurno(tp, H(6), oficial: false));
        Assert.Equal(new TramoParaObjetivo(H(5), H(6)), v.Ventana);
    }

    [Fact]
    public void TramosAnulados_NoCuentan()
    {
        var tp = Turno(EstadoTurnoProduccion.CERRADO_AUTOMATICO, H(13),
            Tramo(1, H(5), H(13), anuladoPor: 2), Tramo(2, H(6), H(13)));
        var v = Assert.Single(ProduccionOficialReglas.VentanasDelTurno(tp, H(14), oficial: true));
        Assert.Equal(2, v.Tramo.TurnoProduccionProductoId);
        Assert.Equal(new TramoParaObjetivo(H(5), H(13)), v.Ventana);
    }

    [Fact]
    public void ElHuecoDelFinal_ConElTurnoAbierto_EnVivoSi_OficialRecienAlCerrar()
    {
        // Tramo cerrado 05:00–09:00 y nada después; son las 10:00.
        var abierto = Turno(EstadoTurnoProduccion.ABIERTO, null, Tramo(1, H(5), H(9)));
        Assert.Equal(H(10), ProduccionOficialReglas.VentanasDelTurno(abierto, H(10), oficial: false)[0].Ventana.Hasta);
        Assert.Equal(H(9), ProduccionOficialReglas.VentanasDelTurno(abierto, H(10), oficial: true)[0].Ventana.Hasta);

        // Al cerrar el turno (13:00) el hueco del final es del último tramo, también en la oficial.
        var cerrado = Turno(EstadoTurnoProduccion.CERRADO_AUTOMATICO, H(13), Tramo(1, H(5), H(9)));
        Assert.Equal(H(13), ProduccionOficialReglas.VentanasDelTurno(cerrado, H(14), oficial: true)[0].Ventana.Hasta);
        Assert.Equal(H(13), ProduccionOficialReglas.VentanasDelTurno(cerrado, H(14), oficial: false)[0].Ventana.Hasta);
    }

    [Fact]
    public void VentanaDelTurno_InicioYFin()
    {
        Assert.Equal(H(4, 50), ProduccionOficialReglas.InicioVentanaTurno(H(5), H(4, 50)));
        Assert.Equal(H(5), ProduccionOficialReglas.InicioVentanaTurno(H(5), H(5, 30)));
        Assert.Equal(H(5), ProduccionOficialReglas.InicioVentanaTurno(H(5), null));
        Assert.Equal(H(9), ProduccionOficialReglas.FinVentanaTurno(H(13), null, true, H(9)));
        Assert.Equal(H(12), ProduccionOficialReglas.FinVentanaTurno(H(13), H(12), false, H(14)));
        Assert.Equal(H(13), ProduccionOficialReglas.FinVentanaTurno(H(13), null, false, H(14)));
    }
}
