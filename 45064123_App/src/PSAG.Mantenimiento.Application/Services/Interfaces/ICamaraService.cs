using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.Camaras;

namespace PSAG.Mantenimiento.Application.Services.Interfaces;

/// <summary>
/// Maestro de cámaras (CAM_Camaras, T-798 etapa 4): ABM con borrado lógico (sólo el administrador) y la
/// configuración que pide el servicio PSAG_ConteoCamara.
/// </summary>
public interface ICamaraService
{
    Task<IReadOnlyList<CamaraDto>> ObtenerAsync(int? lineaId, bool incluirInactivas, CancellationToken cancellationToken = default);

    Task<CamaraDto?> ObtenerPorIdAsync(int camaraId, CancellationToken cancellationToken = default);

    Task<Result<CamaraDto>> CrearAsync(GuardarCamaraRequest request, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);

    Task<Result<CamaraDto>> ActualizarAsync(int camaraId, GuardarCamaraRequest request, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);

    /// <summary>Borrado lógico: Activo = 0, deja de estar habilitada y de contar la producción oficial.</summary>
    Task<Result<CamaraDto>> DesactivarAsync(int camaraId, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);

    /// <summary>
    /// T-1143 (punto 3): cada combinación de método y magnitud, con el algoritmo que usa el servicio y si está validada
    /// (Camaras:CombinacionesValidadas). La pantalla de Maestros → Cámaras avisa y deshabilita la producción oficial con esto.
    /// </summary>
    IReadOnlyList<CombinacionMagnitudDto> ObtenerCombinaciones();

    /// <summary>Cámaras activas y habilitadas, para el servicio de conteo (GET api/camaras/configuracion).</summary>
    Task<IReadOnlyList<CamaraConfiguracionDto>> ObtenerConfiguracionAsync(CancellationToken cancellationToken = default);

    /// <summary>T-1217: mínimo entre mangas efectivo por cámara de pasos de MANGAS (GET api/camaras/configuracion/minimos-mangas).</summary>
    Task<IReadOnlyList<MinimoEntreMangasCamaraDto>> ObtenerMinimosEntreMangasAsync(CancellationToken cancellationToken = default);

    // ===================== Grabadores y modelos de calidad (script 46) =====================

    Task<IReadOnlyList<GrabadorDto>> ObtenerGrabadoresAsync(bool incluirInactivos, CancellationToken cancellationToken = default);

    Task<Result<GrabadorDto>> CrearGrabadorAsync(GuardarGrabadorRequest request, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);

    /// <summary>Editar (o desactivar con Activo = false: borrado lógico; no se puede si lo usa una cámara activa).</summary>
    Task<Result<GrabadorDto>> ActualizarGrabadorAsync(int grabadorId, GuardarGrabadorRequest request, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);

    /// <summary>Modelos de calidad activos (los carga el desarrollo por script).</summary>
    Task<IReadOnlyList<ModeloCalidadDto>> ObtenerModelosCalidadAsync(CancellationToken cancellationToken = default);
}
