using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1253: campos obligatorios al declarar una detención (cámara, alta y edición). Equipo y detalle de falla no están:
/// no corresponden en todos los casos.
/// </summary>
public class DeclaracionCamposReglasTests
{
    [Fact]
    public void Declaracion_Completa_NoFaltaNada_ConHoraOConMinutos()
    {
        Assert.Empty(DeclaracionCamposReglas.FaltantesDeclaracion(1, "Atasco", new TimeOnly(10, 5), null));
        Assert.Empty(DeclaracionCamposReglas.FaltantesDeclaracion(1, "Atasco", null, 8));
    }

    [Fact]
    public void Declaracion_Vacia_FaltanTipoDescripcionYTiempo_EnLosDosCamposDeTiempo()
    {
        var faltan = DeclaracionCamposReglas.FaltantesDeclaracion(null, "  ", null, 0);

        Assert.Equal([DeclaracionCamposReglas.MensajeTipoFalla], faltan[DeclaracionCamposReglas.CampoTipoFalla]);
        Assert.Equal([DeclaracionCamposReglas.MensajeDescripcion], faltan[DeclaracionCamposReglas.CampoDescripcion]);
        Assert.Equal([DeclaracionCamposReglas.MensajeTiempoDeclaracion], faltan[DeclaracionCamposReglas.CampoHoraArranque]);
        Assert.Equal([DeclaracionCamposReglas.MensajeTiempoDeclaracion], faltan[DeclaracionCamposReglas.CampoMinutos]);
        // El detail repite cada mensaje una sola vez.
        Assert.Equal("Elegí el tipo de falla. Escribí la descripción. Completá la hora de arranque o los minutos de parada.",
            DeclaracionCamposReglas.Resumen(faltan));
    }

    [Fact]
    public void Alta_PideLineaTipoDescripcionYTiempo()
    {
        Assert.Empty(DeclaracionCamposReglas.FaltantesAlta(1, 2, "Corte de energía", 15));
        Assert.Equal(
            [DeclaracionCamposReglas.CampoLinea, DeclaracionCamposReglas.CampoTipoFalla, DeclaracionCamposReglas.CampoDescripcion, DeclaracionCamposReglas.CampoMinutos],
            DeclaracionCamposReglas.FaltantesAlta(0, null, null, 0).Keys);
    }

    [Fact]
    public void Edicion_PideTipoYDescripcion_YTiempoSoloSiQuedariaEnCero()
    {
        Assert.Empty(DeclaracionCamposReglas.FaltantesEdicion(2, "Corregida", 15));
        Assert.Equal([DeclaracionCamposReglas.CampoTipoFalla], DeclaracionCamposReglas.FaltantesEdicion(null, "Corregida", 15).Keys);
        Assert.Equal([DeclaracionCamposReglas.CampoMinutos], DeclaracionCamposReglas.FaltantesEdicion(2, "Corregida", 0).Keys);
    }
}
