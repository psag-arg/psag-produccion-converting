using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>T-1253 alertas · Cierre de SIN_VIDEO por minutos con video y carteles del tablero sin parpadeo (<see cref="AlertaSinVideoReglas"/>).</summary>
public class AlertaSinVideoReglasTests
{
    private static DateTimeOffset H(int dia, int hora, int minuto, int segundo = 0) => new(2026, 12, dia, hora, minuto, segundo, TimeSpan.FromHours(-3));

    private static MinutoConteo M(DateTimeOffset m, short sinSenal) => new(28, m, 10m, (short)(60 - sinSenal), sinSenal);

    [Fact]
    public void Fin_EsElPrimerMinutoDeDosSeguidosConVideo_PosterioresAlInicio()
    {
        var inicio = H(24, 12, 30, 57);
        var minutos = new[]
        {
            M(H(24, 12, 30), 0),                       // antes del inicio (el minuto del corte): no cuenta
            M(H(24, 12, 31), 60), M(H(24, 12, 32), 60),
            M(H(24, 12, 33), 0),                       // un minuto suelto con video (inestable): no cierra
            M(H(24, 12, 34), 45),
            M(H(24, 12, 35), 10), M(H(24, 12, 36), 0)  // dos seguidos: cierra en 12:35
        };
        Assert.Equal(H(24, 12, 35), AlertaSinVideoReglas.FinPorVideo(minutos, inicio));
        Assert.Null(AlertaSinVideoReglas.FinPorVideo(minutos, inicio, minutosSeguidos: 3));
        Assert.Equal(H(24, 12, 33), AlertaSinVideoReglas.FinPorVideo(minutos, inicio, minutosSeguidos: 1));
        Assert.Null(AlertaSinVideoReglas.FinPorVideo(minutos.Take(5), inicio));
    }

    [Fact]
    public void ConVideo_TodosLosCarriles_YUnHuecoDeMinutosCortaLaRacha()
    {
        var inicio = H(24, 12, 0);
        Assert.False(AlertaSinVideoReglas.ConVideo([M(H(24, 12, 1), 0), M(H(24, 12, 1), 50)]));   // dos carriles: uno sin señal
        // 12:01 y 12:03 con video pero sin 12:02: no son seguidos.
        Assert.Null(AlertaSinVideoReglas.FinPorVideo([M(H(24, 12, 1), 0), M(H(24, 12, 3), 0)], inicio));
    }

    private static AlertaCamara A(TipoAlertaCamara tipo, DateTimeOffset inicio, DateTimeOffset? fin, int camara = 28) =>
        new() { CamaraId = camara, Tipo = tipo, FechaHoraInicio = inicio, FechaHoraFin = fin, IdentificadorExterno = $"{camara}-{tipo}-{inicio:O}" };

    [Fact]
    public void Visibles_SinParpadeo_DesdeLaPrimera_YSeVaAlCerrar()
    {
        var ahora = H(29, 10, 0);
        // Video inestable: corte, vuelve 30 s, corta de nuevo (el servicio cierra y abre): un solo cartel desde 09:50.
        var inestables = new[] { A(TipoAlertaCamara.SIN_VIDEO, H(29, 9, 50), H(29, 9, 55)), A(TipoAlertaCamara.SIN_VIDEO, H(29, 9, 55, 30), null) };
        var v = Assert.Single(AlertaSinVideoReglas.Visibles(inestables, ahora));
        Assert.Equal(H(29, 9, 50), v.Desde);

        // Recién cerrada (hace 1 min): sigue el cartel (histéresis); cerrada hace 3 min: no.
        Assert.Single(AlertaSinVideoReglas.Visibles([A(TipoAlertaCamara.SIN_VIDEO, H(29, 9, 50), H(29, 9, 59))], ahora));
        Assert.Empty(AlertaSinVideoReglas.Visibles([A(TipoAlertaCamara.SIN_VIDEO, H(29, 9, 50), H(29, 9, 57))], ahora));

        // Cortes separados por más que la histéresis: el cartel es el del último, con su hora.
        var separados = new[] { A(TipoAlertaCamara.SIN_VIDEO, H(29, 9, 0), H(29, 9, 10)), A(TipoAlertaCamara.SIN_VIDEO, H(29, 9, 40), null) };
        Assert.Equal(H(29, 9, 40), Assert.Single(AlertaSinVideoReglas.Visibles(separados, ahora)).Desde);
    }

    [Fact]
    public void Visibles_OtrosTipos_ComoSiempre_SoloAbiertas()
    {
        var ahora = H(29, 10, 0);
        var alertas = new[]
        {
            A(TipoAlertaCamara.SIN_DATOS, H(29, 9, 0), null),
            A(TipoAlertaCamara.SIN_CONFIGURACION, H(29, 9, 0), H(29, 9, 59)),   // cerrada: no (sin histéresis)
            A(TipoAlertaCamara.CONGELADA, H(29, 9, 0), H(29, 9, 59, 30))
        };
        var v = Assert.Single(AlertaSinVideoReglas.Visibles(alertas, ahora));
        Assert.Equal(TipoAlertaCamara.SIN_DATOS, v.Alerta.Tipo);
    }
}
