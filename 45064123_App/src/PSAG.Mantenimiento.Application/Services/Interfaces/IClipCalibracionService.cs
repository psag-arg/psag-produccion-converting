using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.Camaras;

namespace PSAG.Mantenimiento.Application.Services.Interfaces;

/// <summary>
/// Clips de video para calibrar cámaras desde Maestros → Cámaras (script 47). La Web pide, el servicio de conteo (único
/// con las credenciales del grabador) baja y sube, la Web muestra.
/// </summary>
public interface IClipCalibracionService
{
    /// <summary>Pide un clip (en vivo o de la grabación). Sólo quien puede modificar cámaras.</summary>
    Task<Result<ClipCalibracionDto>> PedirAsync(int camaraId, PedirClipRequest request, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);

    /// <summary>Estado del último pedido de la cámara (null si la cámara no existe).</summary>
    Task<ClipCalibracionDto?> ObtenerEstadoAsync(int camaraId, CancellationToken cancellationToken = default);

    /// <summary>El último clip que llegó (MP4), o null.</summary>
    Task<Stream?> AbrirAsync(int camaraId, CancellationToken cancellationToken = default);

    // ===================== Servicio de conteo (clave de ingesta) =====================

    /// <summary>Pedidos en curso (no vencidos) de cámaras activas, con la conexión para bajarlos.</summary>
    Task<IReadOnlyList<ClipPendienteDto>> ObtenerPendientesAsync(CancellationToken cancellationToken = default);

    /// <summary>Guarda el clip de un pedido en curso (MP4, hasta 25 MB).</summary>
    Task<Result> RecibirAsync(string codigoCamara, Guid pedidoId, int? anchoOriginal, int? altoOriginal, Stream contenido, CancellationToken cancellationToken = default);

    /// <summary>El servicio no lo pudo bajar.</summary>
    Task<Result> RegistrarErrorAsync(string codigoCamara, ErrorClipRequest request, CancellationToken cancellationToken = default);

    // ===================== Vista casi en vivo (efímera, en memoria) =====================

    /// <summary>
    /// Alguien mira la cámara: renueva el pedido y devuelve la última foto (si hay). Con <paramref name="versionQueYaTiene"/>
    /// igual a la versión de la última foto, no la vuelve a mandar.
    /// </summary>
    Task<Result<VistaEnVivoDto>> MirarEnVivoAsync(int camaraId, long? versionQueYaTiene = null, CancellationToken cancellationToken = default);

    /// <summary>Cámaras que se están mirando, con la conexión (stream secundario si tiene canal), para el servicio.</summary>
    Task<IReadOnlyList<ClipPendienteDto>> ObtenerVistasEnVivoAsync(CancellationToken cancellationToken = default);

    /// <summary>El servicio sube una foto (JPEG, hasta 2 MB).</summary>
    Task<Result> GuardarFotoEnVivoAsync(string codigoCamara, Stream contenido, CancellationToken cancellationToken = default);

    /// <summary>El servicio no pudo leer la cámara en vivo.</summary>
    Task<Result> RegistrarErrorEnVivoAsync(string codigoCamara, string mensaje, CancellationToken cancellationToken = default);
}
