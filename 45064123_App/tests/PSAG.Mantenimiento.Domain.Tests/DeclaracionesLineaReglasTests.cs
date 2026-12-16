using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>T-1143 · 2c: "Declaraciones de la línea de otros turnos".</summary>
public class DeclaracionesLineaReglasTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 16);

    [Fact]
    public void Rango_PorDefectoLosUltimos30Dias_OLoPedido()
    {
        Assert.Equal((new DateOnly(2026, 11, 16), Hoy), DeclaracionesLineaReglas.Rango(null, null, Hoy));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1)),
            DeclaracionesLineaReglas.Rango(new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1), Hoy));
        Assert.Equal((new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1)), DeclaracionesLineaReglas.Rango(null, new DateOnly(2026, 10, 1), Hoy));
    }

    [Fact]
    public void RangoInvalido_AlReves_OMasDeUnAnio()
    {
        Assert.Null(DeclaracionesLineaReglas.MotivoRangoInvalido(Hoy.AddDays(-366), Hoy));
        Assert.NotNull(DeclaracionesLineaReglas.MotivoRangoInvalido(Hoy.AddDays(-367), Hoy));
        Assert.NotNull(DeclaracionesLineaReglas.MotivoRangoInvalido(Hoy, Hoy.AddDays(-1)));
    }

    [Theory]
    [InlineData(EstadoDetencion.REGISTRADA, 1, 10L, true)]
    [InlineData(EstadoDetencion.CERRADA, 2, 10L, true)]
    [InlineData(EstadoDetencion.EN_SEGUIMIENTO, 1, 10L, true)]
    [InlineData(EstadoDetencion.PENDIENTE_JUSTIFICACION, 1, 10L, false)]   // pendiente: no está declarada
    [InlineData(EstadoDetencion.REGISTRADA, 9, 10L, false)]                // línea que no es suya
    [InlineData(EstadoDetencion.REGISTRADA, 1, 77L, false)]                // su turno actual
    public void Entra_DeclaradaDeSusLineasDeOtroTurno(EstadoDetencion estado, int linea, long turno, bool entra) =>
        Assert.Equal(entra, DeclaracionesLineaReglas.Entra(estado, linea, turno, [1, 2], 77));
}
