namespace PSAG.Mantenimiento.Application.DTOs.Camaras;

/// <summary>Estado del clip de calibración de una cámara (script 47).</summary>
public class ClipCalibracionDto
{
    public int CamaraId { get; set; }

    /// <summary>SIN_PEDIDO, PEDIDO, LISTO o ERROR (un PEDIDO sin respuesta en 3 min se informa como ERROR).</summary>
    public string Estado { get; set; } = "SIN_PEDIDO";

    public DateTimeOffset? FechaHoraPedido { get; set; }

    /// <summary>Desde cuándo de la grabación (hora de planta); null = en vivo.</summary>
    public DateTimeOffset? Desde { get; set; }

    public int Segundos { get; set; }

    /// <summary>Hay un clip para ver (el último que llegó, aunque haya un pedido nuevo en curso o con error).</summary>
    public bool TieneClip { get; set; }

    public DateTimeOffset? FechaHoraClip { get; set; }
    public int? Bytes { get; set; }
    public int? AnchoOriginal { get; set; }
    public int? AltoOriginal { get; set; }
    public string? Error { get; set; }
}

/// <summary>Pedido de clip desde Maestros → Cámaras.</summary>
public class PedirClipRequest
{
    /// <summary>Hora de planta desde la que se baja la grabación; null = en vivo.</summary>
    public DateTimeOffset? Desde { get; set; }

    /// <summary>5 a 60 segundos (por defecto 30).</summary>
    public int? Segundos { get; set; }
}

/// <summary>Lo que el servicio de conteo tiene que bajar (GET api/camaras/configuracion/clips, con la clave de ingesta).</summary>
public class ClipPendienteDto
{
    public string Codigo { get; set; } = string.Empty;
    public Guid PedidoId { get; set; }
    public int Segundos { get; set; }

    /// <summary>Ruta RTSP a leer (en vivo o de la grabación), armada por la API.</summary>
    public string RutaRtsp { get; set; } = string.Empty;

    /// <summary>Canal (para una cámara sin grabador en Maestros, que usa el grabador del appsettings).</summary>
    public int? Canal { get; set; }

    /// <summary>Grabador de Maestros, o null = el del archivo de credenciales del appsettings.</summary>
    public GrabadorConexionDto? Grabador { get; set; }

    public bool EnVivo { get; set; }
}

/// <summary>Vista casi en vivo: la última foto (o por qué no hay).</summary>
public class VistaEnVivoDto
{
    /// <summary>La foto, o null si no hay todavía o si el navegador ya tiene esta misma versión.</summary>
    public byte[]? Foto { get; set; }

    /// <summary>Identifica la última foto: el navegador la devuelve para no recibirla de nuevo.</summary>
    public long? Version { get; set; }

    public DateTimeOffset? FechaFoto { get; set; }
    public string? Error { get; set; }

    /// <summary>Hace más de 10 s que no llega foto (el servicio dejó de mandar).</summary>
    public bool Vieja { get; set; }
}

/// <summary>El servicio no pudo bajar el clip.</summary>
public class ErrorClipRequest
{
    public Guid PedidoId { get; set; }
    public string Mensaje { get; set; } = string.Empty;
}
