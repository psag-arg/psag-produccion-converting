using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>T-1143 · 2b: cierre de la sesión del obligado a turno al vencer la tolerancia de su turno.</summary>
public class CierreSesionTurnoReglasTests
{
    private static readonly DateTimeOffset Fin = new(2026, 12, 16, 14, 0, 0, TimeSpan.FromHours(-3));

    private static TurnoProduccion Turno(EstadoTurnoProduccion estado, DateTimeOffset? finReal = null) => new()
    {
        Estado = estado, FinProgramado = Fin, FinReal = finReal
    };

    [Fact]
    public void FinDelTramo_ElHastaDelTramo_OElFinDelTurnoCerrado_ONullSiSigue()
    {
        var relevado = new TurnoProduccionOperador { Hasta = Fin.AddHours(-3) };
        Assert.Equal(Fin.AddHours(-3), CierreSesionTurnoReglas.FinDelTramo(relevado, Turno(EstadoTurnoProduccion.ABIERTO)));

        var vigente = new TurnoProduccionOperador();
        Assert.Equal(Fin.AddMinutes(2), CierreSesionTurnoReglas.FinDelTramo(vigente, Turno(EstadoTurnoProduccion.CERRADO_AUTOMATICO, Fin.AddMinutes(2))));
        Assert.Equal(Fin, CierreSesionTurnoReglas.FinDelTramo(vigente, Turno(EstadoTurnoProduccion.CERRADO)));
        Assert.Null(CierreSesionTurnoReglas.FinDelTramo(vigente, Turno(EstadoTurnoProduccion.ABIERTO)));
    }

    [Fact]
    public void Limite_EsElFinMasLaToleranciaDelTurno()
    {
        Assert.Equal(Fin.AddMinutes(15), CierreSesionTurnoReglas.Limite(Fin, 15));
        Assert.Equal(Fin, CierreSesionTurnoReglas.Limite(Fin, -5));
        Assert.Null(CierreSesionTurnoReglas.Limite(null, 15));
        Assert.Equal(Fin.AddMinutes(30), CierreSesionTurnoReglas.LimitePrevisto(Turno(EstadoTurnoProduccion.ABIERTO), 30));
    }

    [Theory]
    [InlineData(-480, 16, true)]    // entró a las 06:00, son 14:16, límite 14:15 → vencida
    [InlineData(-480, 15, true)]    // justo en el límite
    [InlineData(-480, 14, false)]   // todavía en la tolerancia
    [InlineData(10, 16, true)]      // volvió a entrar a las 14:10 (en la tolerancia): a las 14:16 vence igual
    [InlineData(20, 30, false)]     // entró a las 14:20 (después del límite): sesión nueva, no se corta
    public void SesionVencida_PasoElLimiteYLaSesionEsDeAntes(int inicioMin, int ahoraMin, bool vencida)
    {
        var limite = Fin.AddMinutes(15);
        var inicio = Fin.AddMinutes(inicioMin);
        var ahora = Fin.AddMinutes(ahoraMin);
        Assert.Equal(vencida, CierreSesionTurnoReglas.SesionVencida(inicio, limite, ahora));
    }

    [Fact]
    public void SesionVencida_SinLimiteNunca_YSinInicioCuentaComoVieja()
    {
        Assert.False(CierreSesionTurnoReglas.SesionVencida(Fin.AddDays(-1), null, Fin.AddDays(1)));
        Assert.True(CierreSesionTurnoReglas.SesionVencida(null, Fin, Fin.AddSeconds(1)));
    }

    [Fact]
    public void InicioDesdeClaim_SegundosUnix()
    {
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797000000), CierreSesionTurnoReglas.InicioDesdeClaim("1797000000"));
        Assert.Null(CierreSesionTurnoReglas.InicioDesdeClaim(null));
        Assert.Null(CierreSesionTurnoReglas.InicioDesdeClaim("x"));
    }
}
