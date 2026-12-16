using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>T-1143 · B1: qué fila de cámara se recalcula con los minutos tardíos y dentro de qué ventana.</summary>
public class ProduccionTardiaReglasTests
{
    private static readonly DateTimeOffset Cierre = new(2026, 11, 19, 13, 0, 0, TimeSpan.FromHours(-3));

    private static ProduccionTurno Fila(OrigenProduccionTurno origen, EstadoValidacionProduccion estado, string? validadoPor = null) => new()
    {
        ProduccionTurnoId = 1, Magnitud = MagnitudProduccion.Mangas, Origen = origen, EstadoValidacion = estado,
        CantidadCamara = 9101, CantidadOficial = estado == EstadoValidacionProduccion.SIN_DATOS ? null : 9101, MinutosConDatos = 479,
        ValidadoPorUsuarioId = validadoPor, FechaHoraValidacion = validadoPor == null ? null : Cierre
    };

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(14, true)]
    [InlineData(15, false)]
    [InlineData(60, false)]
    [InlineData(-1, false)]   // todavía no cerró
    public void Ventana_15Min_DesdeElCierre(int minutosDespues, bool esperado) =>
        Assert.Equal(esperado, ProduccionOficialReglas.EnVentanaRecalculoTardio(Cierre, Cierre.AddMinutes(minutosDespues), 15));

    [Fact]
    public void VentanaEnCero_NoRecalculaNunca() =>
        Assert.False(ProduccionOficialReglas.EnVentanaRecalculoTardio(Cierre, Cierre.AddMinutes(1), 0));

    [Fact]
    public void PorDefecto_Son15Minutos() => Assert.Equal(15, ProduccionOficialReglas.MinutosRecalculoTardioPorDefecto);

    [Theory]
    [InlineData(OrigenProduccionTurno.CAMARA, EstadoValidacionProduccion.PENDIENTE, true)]
    [InlineData(OrigenProduccionTurno.CAMARA, EstadoValidacionProduccion.SIN_DATOS, true)]
    [InlineData(OrigenProduccionTurno.CAMARA, EstadoValidacionProduccion.VALIDADA, false)]
    [InlineData(OrigenProduccionTurno.CAMARA_CORREGIDA, EstadoValidacionProduccion.VALIDADA, false)]
    [InlineData(OrigenProduccionTurno.MANUAL, EstadoValidacionProduccion.VALIDADA, false)]
    [InlineData(OrigenProduccionTurno.CAMARA_CORREGIDA, EstadoValidacionProduccion.PENDIENTE, false)]
    [InlineData(OrigenProduccionTurno.MANUAL, EstadoValidacionProduccion.PENDIENTE, false)]
    public void Recalculable_SoloCamaraPendienteOSinDatos(OrigenProduccionTurno origen, EstadoValidacionProduccion estado, bool esperado) =>
        Assert.Equal(esperado, ProduccionOficialReglas.RecalculableTardia(Fila(origen, estado)));

    [Fact]
    public void Recalculable_NoSiAlguienLaValido_NiSiEstaAnulada_NiSinFila()
    {
        Assert.False(ProduccionOficialReglas.RecalculableTardia(Fila(OrigenProduccionTurno.CAMARA, EstadoValidacionProduccion.PENDIENTE, "sup-1")));
        var anulada = Fila(OrigenProduccionTurno.CAMARA, EstadoValidacionProduccion.PENDIENTE);
        anulada.AnuladoPorId = 2;
        Assert.False(ProduccionOficialReglas.RecalculableTardia(anulada));
        Assert.False(ProduccionOficialReglas.RecalculableTardia(null));
    }

    [Fact]
    public void CambiaFila_SoloSiCambiaElConteo()
    {
        var vigente = Fila(OrigenProduccionTurno.CAMARA, EstadoValidacionProduccion.PENDIENTE);
        Assert.False(ProduccionOficialReglas.CambiaFila(vigente, ProduccionOficialReglas.FilaDeCamara(9101, 479, 480, 0.9m)));
        Assert.True(ProduccionOficialReglas.CambiaFila(vigente, ProduccionOficialReglas.FilaDeCamara(9120, 480, 480, 0.9m)));
        var sinDatos = Fila(OrigenProduccionTurno.CAMARA, EstadoValidacionProduccion.SIN_DATOS);
        sinDatos.MinutosConDatos = 300;
        sinDatos.CantidadCamara = 5700;
        var completa = ProduccionOficialReglas.FilaDeCamara(9120, 480, 480, 0.9m);
        Assert.True(ProduccionOficialReglas.CambiaFila(sinDatos, completa));
        Assert.Equal(EstadoValidacionProduccion.PENDIENTE, completa.Estado);
    }
}
