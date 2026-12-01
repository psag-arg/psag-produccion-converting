using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>Script 47: reglas del clip para calibrar cámaras.</summary>
public class ClipCalibracionReglasTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 1, 15, 0, 0, TimeSpan.FromHours(-3));
    private static readonly TimeZoneInfo Planta = TimeZoneInfo.CreateCustomTimeZone("Planta", TimeSpan.FromHours(-3), "Planta", "Planta");

    private static Camara Cam8() => new() { CamaraId = 8, Codigo = "T2-CAM08", Nombre = "8", LineaId = 1, NumeroCanalGrabador = 8, Activo = true };

    [Fact]
    public void Pedido_EnVivoOGrabado_Valido()
    {
        Assert.Null(ClipCalibracionReglas.MotivoPedidoInvalido(Cam8(), null, 30, Ahora));
        Assert.Null(ClipCalibracionReglas.MotivoPedidoInvalido(Cam8(), Ahora.AddHours(-20), 30, Ahora));
    }

    [Fact]
    public void Pedido_Invalido()
    {
        Assert.Contains("5 a 60", ClipCalibracionReglas.MotivoPedidoInvalido(Cam8(), null, 61, Ahora));
        Assert.Contains("todavía no está grabado", ClipCalibracionReglas.MotivoPedidoInvalido(Cam8(), Ahora.AddSeconds(-10), 30, Ahora));
        Assert.Contains("días", ClipCalibracionReglas.MotivoPedidoInvalido(Cam8(), Ahora.AddDays(-31), 30, Ahora));

        var sinConexion = Cam8();
        sinConexion.NumeroCanalGrabador = null;
        Assert.Contains("canal ni ruta", ClipCalibracionReglas.MotivoPedidoInvalido(sinConexion, null, 30, Ahora));

        var rutaPropia = Cam8();
        rutaPropia.RutaRtsp = "/propia";
        Assert.Null(ClipCalibracionReglas.MotivoPedidoInvalido(rutaPropia, null, 30, Ahora));             // en vivo sí
        Assert.Contains("por canal", ClipCalibracionReglas.MotivoPedidoInvalido(rutaPropia, Ahora.AddHours(-1), 30, Ahora));

        var inactiva = Cam8();
        inactiva.Activo = false;
        Assert.NotNull(ClipCalibracionReglas.MotivoPedidoInvalido(inactiva, null, 30, Ahora));
    }

    [Fact]
    public void Ruta_EnVivo_YGrabada_ConHoraDePlanta()
    {
        Assert.Equal("/Streaming/Channels/801", ClipCalibracionReglas.Ruta(Cam8(), null, 30, Planta));
        // 22:44 de planta del 30/11 = 01:44 UTC del 01/12: el grabador espera la hora local con la Z.
        var desde = new DateTimeOffset(2026, 12, 1, 1, 44, 0, TimeSpan.Zero);
        Assert.Equal("/Streaming/tracks/801/?starttime=20261130T224400Z&endtime=20261130T224430Z",
            ClipCalibracionReglas.Ruta(Cam8(), desde, 30, Planta));
    }

    [Fact]
    public void NoPuedePedir_ConUnoEnCurso_OEnSeguida()
    {
        var clip = new ClipCalibracion { Estado = EstadoClipCalibracion.Pedido, FechaHoraPedido = Ahora.AddSeconds(-30) };
        Assert.Contains("se está bajando", ClipCalibracionReglas.MotivoNoPuedePedir(clip, Ahora));

        clip.FechaHoraPedido = Ahora.AddMinutes(-5);   // vencido: el servicio no respondió
        Assert.True(ClipCalibracionReglas.Vencido(clip, Ahora));
        Assert.Null(ClipCalibracionReglas.MotivoNoPuedePedir(clip, Ahora));

        var listo = new ClipCalibracion { Estado = EstadoClipCalibracion.Listo, FechaHoraPedido = Ahora.AddSeconds(-5) };
        Assert.Contains("Esperá", ClipCalibracionReglas.MotivoNoPuedePedir(listo, Ahora));
        Assert.Null(ClipCalibracionReglas.MotivoNoPuedePedir(null, Ahora));
    }

    [Fact]
    public void EsMp4_PorLaCajaFtyp()
    {
        Assert.True(ClipCalibracionReglas.EsMp4([0, 0, 0, 0x20, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m']));
        Assert.False(ClipCalibracionReglas.EsMp4("<html>hola</html>"u8));
        Assert.False(ClipCalibracionReglas.EsMp4([1, 2, 3]));
    }

    [Fact]
    public void LimpiarError_SinRutasNiSaltos_YCortado()
    {
        var e = ClipCalibracionReglas.LimpiarError("Error opening input\nrtsp://usuario:clave@172.16.9.67/x: 401");
        Assert.DoesNotContain("clave", e);
        Assert.DoesNotContain("\n", e);
        Assert.Equal(ClipCalibracion.LargoError, ClipCalibracionReglas.LimpiarError(new string('x', 1000)).Length);
    }
}
