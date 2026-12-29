using Bunit;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>T-1253 alertas · El cartel de pérdida de conexión dice la fecha cuando el corte no es de hoy (T1-CAM28, 24/12 12:30).</summary>
public class AlertaCamaraTableroTests : TableroBunit
{
    private static DateTimeOffset H(int dia, int hora, int minuto) => new(2026, 12, dia, hora, minuto, 0, TimeSpan.FromHours(-3));

    [Fact]
    public void TextoDesde_HoraSolaSiEsDeHoy_FechaYHoraSiNo()
    {
        Assert.Equal("desde las 09:50", ProduccionUi.TextoDesdeAlerta(H(29, 9, 50), H(29, 10, 0)));
        Assert.Equal("desde el 24/12 12:30", ProduccionUi.TextoDesdeAlerta(H(24, 12, 30), H(29, 10, 0)));
        Assert.Equal("desde el 28/12 23:50", ProduccionUi.TextoDesdeAlerta(H(28, 23, 50), H(29, 0, 10)));   // de anoche: con fecha
    }

    [Fact]
    public void Tablero_CartelConFecha()
    {
        var cut = Gerencial(new TableroTurnoDto
        {
            LineaNombre = "TANGO 1", TurnoCodigo = "T1", Abierto = true, SoloLectura = true, GeneradoEn = H(29, 10, 0),
            Camara = new CamaraTableroDto
            {
                TieneCamara = true,
                Alertas = [new AlertaCamaraDto { Tipo = "SIN_VIDEO", TipoDescripcion = "Pérdida de conexión de cámara", CamaraCodigo = "T1-CAM28", CamaraNombre = "Cámara 28", FechaHoraInicio = H(24, 12, 30), Activa = true }]
            }
        });
        cut.WaitForAssertion(() => Assert.Contains("desde el 24/12 12:30", cut.Find("[data-testid=alerta-camara-tablero]").TextContent));
    }
}
