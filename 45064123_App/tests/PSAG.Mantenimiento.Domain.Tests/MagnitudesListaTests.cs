using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1143 · Punto 4 / N5: producción e indicadores por LISTA de magnitudes. Qué cámara es oficial (Activo + Habilitada +
/// Cuenta + CuentaProduccionOficial), qué magnitudes se muestran y en qué orden, y qué objetivo lleva cada una (sólo MANGAS
/// y BOLSONES; el ternario viejo le daba el de bolsones a cualquier otra).
/// </summary>
public class MagnitudesListaTests
{
    private static Camara Camara(bool activo = true, bool habilitada = true, bool cuenta = true, bool oficial = true) => new()
    {
        Activo = activo, Habilitada = habilitada, Cuenta = cuenta, CuentaProduccionOficial = oficial, Magnitud = MagnitudProduccion.Pallets
    };

    [Fact]
    public void Oficial_EsActivaHabilitadaQueCuentaYEsOficial()
    {
        Assert.True(CamaraReglas.EsOficialDeProduccion(Camara()));
        Assert.False(CamaraReglas.EsOficialDeProduccion(Camara(activo: false)));
        Assert.False(CamaraReglas.EsOficialDeProduccion(Camara(habilitada: false)));   // antes no se miraba
        Assert.False(CamaraReglas.EsOficialDeProduccion(Camara(cuenta: false)));
        Assert.False(CamaraReglas.EsOficialDeProduccion(Camara(oficial: false)));
    }

    [Fact]
    public void Objetivo_SoloMangasYBolsones_LasDemasSinObjetivo()
    {
        Assert.Equal(11200, IndicadoresProduccionCalculador.ObjetivoTurnoMagnitud(MagnitudProduccion.Mangas, 11200, 6500));
        Assert.Equal(6500, IndicadoresProduccionCalculador.ObjetivoTurnoMagnitud(MagnitudProduccion.Bolsones, 11200, 6500));
        // El bug del ternario: PALLETS, PAQUETES o ROLLOS tomaban el objetivo de bolsones.
        Assert.Null(IndicadoresProduccionCalculador.ObjetivoTurnoMagnitud(MagnitudProduccion.Pallets, 11200, 6500));
        Assert.Null(IndicadoresProduccionCalculador.ObjetivoTurnoMagnitud(MagnitudProduccion.Paquetes, 11200, 6500));
        Assert.Null(IndicadoresProduccionCalculador.ObjetivoTurnoMagnitud(MagnitudProduccion.Rollos, 11200, 6500));
        Assert.Null(IndicadoresProduccionCalculador.ObjetivoTurnoMagnitud("MOVIMIENTOS", 11200, 6500));   // ninguna nueva lleva objetivo
        Assert.Null(IndicadoresProduccionCalculador.ObjetivoTurnoMagnitud(MagnitudProduccion.Bolsones, 11200, null));
    }

    [Fact]
    public void Visibles_SinRepetir_EnElOrdenDeTodas_YLasNuevasAlFinal()
    {
        Assert.Equal(
            [MagnitudProduccion.Mangas, MagnitudProduccion.Paquetes, MagnitudProduccion.Bolsones, MagnitudProduccion.Pallets, "MOVIMIENTOS"],
            IndicadoresProduccionCalculador.MagnitudesVisibles(["PALLETS", "MOVIMIENTOS", "bolsones", "MANGAS", null, " ", "PAQUETES", "MANGAS"]));
    }

    [Fact]
    public void Visibles_SinCamaraDeMangas_MangasNoAparece()
    {
        Assert.Equal([MagnitudProduccion.Bolsones], IndicadoresProduccionCalculador.MagnitudesVisibles([MagnitudProduccion.Bolsones]));
        Assert.Empty(IndicadoresProduccionCalculador.MagnitudesVisibles([]));
    }

    [Fact]
    public void Comparar_SinObjetivo_NuncaCeroPorCiento_YConElRealSumado()
    {
        var c = IndicadoresProduccionCalculador.Comparar(
            [(null, RealProduccion.SinDatos), (null, new RealProduccion(40m, "VALIDADA", false))]);
        Assert.Equal(EstadoIndicador.SinObjetivo, c.Estado);
        Assert.Null(c.Porcentaje);
        Assert.Null(c.Objetivo);
        Assert.Equal(40m, c.Real);
    }
}
