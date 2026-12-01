namespace PSAG.Mantenimiento.Domain.Entities;

/// <summary>
/// Clip de video para calibrar una cámara desde Maestros → Cámaras (CAM_ClipsCalibracion, script 47). Uno por cámara:
/// el último pedido. Flujo: la Web lo pide (PEDIDO) → el servicio PSAG_ConteoCamara, que es el único que tiene las
/// credenciales del grabador, lo baja con ffmpeg, lo pasa a H.264 y lo sube (LISTO) o avisa que no pudo (ERROR).
/// El archivo vive en disco (Camaras:CarpetaClips) con nombre generado; acá sólo los datos. No es un registro de
/// negocio: cada pedido nuevo reemplaza al anterior.
/// </summary>
public class ClipCalibracion
{
    public const int LargoError = 400;

    /// <summary>La cámara (PK y FK).</summary>
    public int CamaraId { get; set; }

    /// <summary>PEDIDO, LISTO o ERROR (<see cref="Enums.EstadoClipCalibracion"/>).</summary>
    public string Estado { get; set; } = Enums.EstadoClipCalibracion.Pedido;

    /// <summary>Identifica el pedido: el servicio lo devuelve al subir, así un clip viejo no pisa a uno nuevo.</summary>
    public Guid PedidoId { get; set; }

    public string PedidoPorUsuarioId { get; set; } = string.Empty;
    public DateTimeOffset FechaHoraPedido { get; set; }

    /// <summary>Desde cuándo (hora de planta) se baja de la grabación; null = en vivo.</summary>
    public DateTimeOffset? Desde { get; set; }

    /// <summary>Duración pedida (5 a 60 s).</summary>
    public int Segundos { get; set; }

    /// <summary>Cuándo llegó el clip.</summary>
    public DateTimeOffset? FechaHoraClip { get; set; }

    /// <summary>Nombre del archivo en Camaras:CarpetaClips (GUID.mp4, lo genera la API).</summary>
    public string? Archivo { get; set; }

    public int? Bytes { get; set; }

    /// <summary>Tamaño de la imagen original de la cámara (las zonas de la calibración están en esa escala).</summary>
    public int? AnchoOriginal { get; set; }
    public int? AltoOriginal { get; set; }

    /// <summary>Por qué no se pudo bajar (sin credenciales, sin video, ffmpeg...). Sin datos sensibles.</summary>
    public string? Error { get; set; }

    public virtual Camara Camara { get; set; } = null!;
}
