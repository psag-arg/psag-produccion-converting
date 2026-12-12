using System.Globalization;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>Reglas del clip de calibración (script 47). Funciones puras.</summary>
public static class ClipCalibracionReglas
{
    public const int SegundosMinimo = 5;
    public const int SegundosMaximo = 60;
    public const int SegundosPorDefecto = 30;

    /// <summary>Hasta cuántos días atrás se puede pedir video grabado (lo que el grabador suele guardar).</summary>
    public const int DiasGrabacionMaximo = 30;

    /// <summary>
    /// Un pedido que el servicio no atendió en este tiempo se da por vencido. El servicio pregunta cada 10 s, atiende hasta
    /// 3 pedidos a la vez y cada uno tarda como mucho segundos + 60: con 60 s son 2 min.
    /// </summary>
    public const int MinutosSinRespuesta = 4;

    /// <summary>Entre un pedido y otro de la misma cámara (para no cargar al grabador con clics repetidos).</summary>
    public const int SegundosEntrePedidos = 20;

    /// <summary>
    /// Tamaño máximo de un clip subido por el servicio. 30 s reales de la cámara 10 a 960 px y 10 cuadros/s ocupan
    /// 0,7 MB; 60 s, unos 2 MB. Por debajo del límite por defecto de IIS (maxAllowedContentLength = 30.000.000 bytes).
    /// </summary>
    public const int BytesMaximo = 25 * 1024 * 1024;

    /// <summary>Motivo por el que el pedido no vale (o null). <paramref name="desde"/> null = en vivo.</summary>
    public static string? MotivoPedidoInvalido(Camara camara, DateTimeOffset? desde, int segundos, DateTimeOffset ahora)
    {
        if (!camara.Activo)
            return "La cámara está desactivada.";
        if (segundos is < SegundosMinimo or > SegundosMaximo)
            return $"El clip dura de {SegundosMinimo} a {SegundosMaximo} segundos.";
        if (CamaraReglas.RutaEfectiva(camara) == null)
            return "La cámara no tiene canal ni ruta: cargá la conexión y guardala antes de pedir el video.";
        if (desde is { } d)
        {
            if (camara.NumeroCanalGrabador == null || camara.RutaRtsp != null)
                return "El video grabado se pide por canal del grabador (la cámara tiene una ruta propia o no tiene canal).";
            if (!GrabacionHikvision(camara))
                return "El video grabado sólo se puede pedir a un grabador con la ruta de Hikvision (este tiene una plantilla de ruta propia): pedilo en vivo.";
            if (d.AddSeconds(segundos) > ahora)
                return "Ese momento todavía no está grabado: elegí uno que haya terminado.";
            if (d < ahora.AddDays(-DiasGrabacionMaximo))
                return $"El grabador guarda unos {DiasGrabacionMaximo} días: elegí un momento más reciente.";
        }
        return null;
    }

    /// <summary>Un PEDIDO viejo (el servicio no respondió) cuenta como ERROR.</summary>
    public static bool Vencido(ClipCalibracion clip, DateTimeOffset ahora) =>
        clip.Estado == EstadoClipCalibracion.Pedido && ahora - clip.FechaHoraPedido > TimeSpan.FromMinutes(MinutosSinRespuesta);

    /// <summary>Se puede pedir otro clip: no hay uno en curso (salvo vencido) y pasó el tiempo mínimo entre pedidos.</summary>
    public static string? MotivoNoPuedePedir(ClipCalibracion? anterior, DateTimeOffset ahora)
    {
        if (anterior == null)
            return null;
        if (anterior.Estado == EstadoClipCalibracion.Pedido && !Vencido(anterior, ahora))
            return "Ya se está bajando un video de esta cámara: esperá a que termine.";
        if (ahora - anterior.FechaHoraPedido < TimeSpan.FromSeconds(SegundosEntrePedidos))
            return $"Esperá {SegundosEntrePedidos} segundos entre un pedido y otro.";
        return null;
    }

    /// <summary>
    /// Ruta RTSP para el servicio: la en vivo de la cámara, o la de la grabación del canal en un grabador Hikvision
    /// (/Streaming/tracks/{canal}01/?starttime=...Z&amp;endtime=...Z). El grabador toma esas horas como hora local
    /// (la de planta), aunque lleven la Z.
    /// </summary>
    public static string? Ruta(Camara camara, DateTimeOffset? desde, int segundos, TimeZoneInfo zonaPlanta)
    {
        if (desde is not { } d)
            return CamaraReglas.RutaEfectiva(camara);
        if (camara.NumeroCanalGrabador is not { } canal || !GrabacionHikvision(camara))
            return null;
        var inicio = TimeZoneInfo.ConvertTime(d, zonaPlanta).DateTime;
        var fin = inicio.AddSeconds(segundos);
        static string H(DateTime t) => t.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        return $"/Streaming/tracks/{canal}01/?starttime={H(inicio)}&endtime={H(fin)}";
    }

    /// <summary>La grabación se pide con la ruta de Hikvision: sólo si el grabador no tiene plantilla propia (script 48).</summary>
    public static bool GrabacionHikvision(Camara camara) =>
        CamaraReglas.PlantillaEfectiva(camara.Grabador) == CamaraReglas.PlantillaHikvision;

    /// <summary>Es un MP4 (caja "ftyp" en los bytes 4 a 8).</summary>
    public static bool EsMp4(ReadOnlySpan<byte> inicio) =>
        inicio.Length >= 12 && inicio[4] == (byte)'f' && inicio[5] == (byte)'t' && inicio[6] == (byte)'y' && inicio[7] == (byte)'p';

    /// <summary>Error para guardar: una línea, sin rutas RTSP (podrían llevar credenciales) y cortado al largo de la columna.</summary>
    public static string LimpiarError(string? mensaje)
    {
        var texto = (mensaje ?? "Error desconocido.").Replace('\r', ' ').Replace('\n', ' ').Trim();
        var i = texto.IndexOf("rtsp://", StringComparison.OrdinalIgnoreCase);
        if (i >= 0)
            texto = texto[..i] + "[ruta oculta]";
        return texto.Length > ClipCalibracion.LargoError ? texto[..ClipCalibracion.LargoError] : texto;
    }
}
