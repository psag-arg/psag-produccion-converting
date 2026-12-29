using PSAG.Mantenimiento.Api.Autorizacion;
using PSAG.Mantenimiento.Domain.Permisos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Api.Controllers;

/// <summary>
/// Maestro de cámaras (T-798 etapa 4, diseño 2.4): todos ven; el administrador da de alta, edita y desactiva
/// (borrado lógico, sin DELETE). La habilitación de cada cámara es la única fuente de verdad del servicio de conteo,
/// que la lee por <see cref="CamarasConfiguracionController"/>.
/// </summary>
[Route("api/camaras")]
[ApiController]
[Authorize]
public class CamarasController : ApiControllerBase
{
    private readonly ICamaraService _servicio;

    public CamarasController(ICamaraService servicio) => _servicio = servicio;

    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<CamaraDto>), StatusCodes.Status200OK)]
    [Permiso(AccionPermiso.Ver, Opciones.MaestrosCamaras, Opciones.CalidadParadasCamara, Opciones.MaestrosCalidad)]
    public async Task<IActionResult> Get([FromQuery] int? lineaId = null, [FromQuery] bool incluirInactivas = false) =>
        Ok(await _servicio.ObtenerAsync(lineaId, incluirInactivas));

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(CamaraDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Permiso(AccionPermiso.Ver, Opciones.MaestrosCamaras, Opciones.CalidadParadasCamara, Opciones.MaestrosCalidad)]
    public async Task<IActionResult> GetPorId(int id) =>
        await _servicio.ObtenerPorIdAsync(id) is { } camara ? Ok(camara) : NotFound();

    /// <summary>
    /// T-1143 (punto 3): cada combinación de método y magnitud con el algoritmo que usa el servicio de conteo y si está
    /// validada contra un conteo manual (Camaras:CombinacionesValidadas). Sin validar no puede ser la producción oficial.
    /// </summary>
    [HttpGet("combinaciones")]
    [ProducesResponseType(typeof(IEnumerable<CombinacionMagnitudDto>), StatusCodes.Status200OK)]
    [Permiso(AccionPermiso.Ver, Opciones.MaestrosCamaras)]
    public IActionResult GetCombinaciones() => Ok(_servicio.ObtenerCombinaciones());

    [HttpPost]
    [ProducesResponseType(typeof(CamaraDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [Permiso(Opciones.MaestrosCamaras, AccionPermiso.Alta)]
    public async Task<IActionResult> Crear([FromBody] GuardarCamaraRequest request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.CrearAsync(request, CurrentUserId, Roles);
        return resultado.IsFailure ? Error(resultado) : Ok(resultado.Value);
    }

    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(CamaraDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Permiso(Opciones.MaestrosCamaras, AccionPermiso.Modificar)]
    public async Task<IActionResult> Actualizar(int id, [FromBody] GuardarCamaraRequest request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.ActualizarAsync(id, request, CurrentUserId, Roles);
        return resultado.IsFailure ? Error(resultado) : Ok(resultado.Value);
    }

    /// <summary>Borrado lógico: la cámara queda inactiva, deshabilitada y sin producción oficial. Sus datos no se tocan.</summary>
    [HttpPost("{id:int}/desactivar")]
    [ProducesResponseType(typeof(CamaraDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Permiso(Opciones.MaestrosCamaras, AccionPermiso.Baja)]
    public async Task<IActionResult> Desactivar(int id)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.DesactivarAsync(id, CurrentUserId, Roles);
        return resultado.IsFailure ? Error(resultado) : Ok(resultado.Value);
    }

    // ===================== Grabadores y modelos de calidad (script 46) =====================

    /// <summary>
    /// Grabadores (NVR o DVR). Nunca devuelve la clave: sólo si está cargada (<c>tieneClave</c>), el usuario, tipo, host,
    /// puerto, plantilla de ruta y el archivo de credenciales de respaldo (script 48, T-1150).
    /// </summary>
    [HttpGet("grabadores")]
    [ProducesResponseType(typeof(IEnumerable<GrabadorDto>), StatusCodes.Status200OK)]
    [Permiso(AccionPermiso.Ver, Opciones.MaestrosCamaras)]
    public async Task<IActionResult> GetGrabadores([FromQuery] bool incluirInactivos = false) =>
        Ok(await _servicio.ObtenerGrabadoresAsync(incluirInactivos));

    [HttpPost("grabadores")]
    [ProducesResponseType(typeof(GrabadorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [Permiso(Opciones.MaestrosCamaras, AccionPermiso.Alta)]
    public async Task<IActionResult> CrearGrabador([FromBody] GuardarGrabadorRequest request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.CrearGrabadorAsync(request, CurrentUserId, Roles);
        return resultado.IsFailure ? ErrorGrabador(resultado) : Ok(resultado.Value);
    }

    /// <summary>Editar o desactivar (Activo = false, borrado lógico) un grabador.</summary>
    [HttpPut("grabadores/{id:int}")]
    [ProducesResponseType(typeof(GrabadorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Permiso(Opciones.MaestrosCamaras, AccionPermiso.Modificar)]
    public async Task<IActionResult> ActualizarGrabador(int id, [FromBody] GuardarGrabadorRequest request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.ActualizarGrabadorAsync(id, request, CurrentUserId, Roles);
        return resultado.IsFailure ? ErrorGrabador(resultado) : Ok(resultado.Value);
    }

    /// <summary>Modelos de calidad activos (lista desplegable). Los agrega el desarrollo por script.</summary>
    [HttpGet("modelos-calidad")]
    [ProducesResponseType(typeof(IEnumerable<ModeloCalidadDto>), StatusCodes.Status200OK)]
    [Permiso(AccionPermiso.Ver, Opciones.MaestrosCamaras)]
    public async Task<IActionResult> GetModelosCalidad() => Ok(await _servicio.ObtenerModelosCalidadAsync());

    // ===================== Clip de calibración (script 47) =====================

    /// <summary>
    /// Pide un clip de la cámara para calibrarla (en vivo o de la grabación). Lo baja el servicio de conteo en segundos;
    /// la Web consulta el estado hasta que esté LISTO.
    /// </summary>
    [HttpPost("{id:int}/clip")]
    [ProducesResponseType(typeof(ClipCalibracionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Permiso(Opciones.MaestrosCamaras, AccionPermiso.Modificar)]
    public async Task<IActionResult> PedirClip(int id, [FromBody] PedirClipRequest request, [FromServices] IClipCalibracionService clips)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await clips.PedirAsync(id, request, CurrentUserId, Roles);
        return resultado.IsFailure ? Error(resultado) : Ok(resultado.Value);
    }

    [HttpGet("{id:int}/clip/estado")]
    [ProducesResponseType(typeof(ClipCalibracionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Permiso(AccionPermiso.Ver, Opciones.MaestrosCamaras)]
    public async Task<IActionResult> EstadoClip(int id, [FromServices] IClipCalibracionService clips) =>
        await clips.ObtenerEstadoAsync(id) is { } estado ? Ok(estado) : NotFound();

    /// <summary>El último clip (MP4). Sólo por acá: la carpeta de clips no es pública.</summary>
    [HttpGet("{id:int}/clip")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Permiso(AccionPermiso.Ver, Opciones.MaestrosCamaras)]
    public async Task<IActionResult> Clip(int id, [FromServices] IClipCalibracionService clips)
    {
        var contenido = await clips.AbrirAsync(id);
        if (contenido == null)
            return NotFound();
        Response.Headers.CacheControl = "no-store";
        return File(contenido, "video/mp4", enableRangeProcessing: true);
    }

    /// <summary>
    /// Vista casi en vivo (una foto por segundo): mientras la Web lo consulta, el servicio de conteo manda fotos del stream
    /// secundario. Efímero: la última foto vive en memoria de la API y se descarta a los 15 s sin consultas.
    /// </summary>
    [HttpGet("{id:int}/vivo")]
    [ProducesResponseType(typeof(VistaEnVivoDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Permiso(AccionPermiso.Ver, Opciones.MaestrosCamaras)]
    public async Task<IActionResult> EnVivo(int id, [FromQuery] long? version, [FromServices] IClipCalibracionService clips)
    {
        var resultado = await clips.MirarEnVivoAsync(id, version);
        Response.Headers.CacheControl = "no-store";
        return resultado.IsFailure ? Error(resultado) : Ok(resultado.Value);
    }

    private IActionResult Error(Result resultado) =>
        ProblemaDe(resultado, "Error de validación", "Cámara no encontrada", "Sin permiso sobre las cámaras");

    private IActionResult ErrorGrabador(Result resultado) =>
        ProblemaDe(resultado, "Error de validación", "Grabador no encontrado", "Sin permiso sobre las cámaras");
}

/// <summary>
/// Configuración para el servicio PSAG_ConteoCamara (T-798 etapa 4): cámaras activas y habilitadas. Sin sesión:
/// misma clave de servicio que la ingesta (header X-Clave-Ingesta contra Calidad:ClaveIngesta; sin clave 503, con
/// clave incorrecta 401). Desde el script 48 (T-1150) la conexión del grabador (acá, en clips y en vivo) trae usuario y
/// clave DESCIFRADA del grabador: es el único lugar por donde sale la clave. Viaja por la red interna: API y servicio en
/// el mismo servidor (o la API por HTTPS). Ningún usuario de la Web llega acá (no acepta sesión, sólo la clave de ingesta).
/// </summary>
[Route("api/camaras/configuracion")]
[ApiController]
[AllowAnonymous]
[ClaveIngestaCalidad]
public class CamarasConfiguracionController : ApiControllerBase
{
    private readonly ICamaraService _servicio;

    public CamarasConfiguracionController(ICamaraService servicio) => _servicio = servicio;

    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<CamaraConfiguracionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get() => Ok(await _servicio.ObtenerConfiguracionAsync());

    /// <summary>
    /// T-1217: sólo el mínimo entre mangas por cámara de pasos de MANGAS (el del producto que corre o el de la cámara). El
    /// servicio lo pide cada Api:SegundosRefrescoMinimoEntreMangas (60 s) para aplicarlo en caliente tras un cambio de
    /// producto, sin pedir la configuración completa (que no descifra claves acá).
    /// </summary>
    [HttpGet("minimos-mangas")]
    [ProducesResponseType(typeof(IEnumerable<MinimoEntreMangasCamaraDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> MinimosEntreMangas() => Ok(await _servicio.ObtenerMinimosEntreMangasAsync());

    // ===================== Clips de calibración (script 47) =====================

    /// <summary>Clips pedidos desde Maestros que el servicio tiene que bajar (lo consulta cada 10 s).</summary>
    [HttpGet("clips")]
    [ProducesResponseType(typeof(IEnumerable<ClipPendienteDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ClipsPendientes([FromServices] IClipCalibracionService clips) =>
        Ok(await clips.ObtenerPendientesAsync());

    /// <summary>
    /// El servicio sube el clip (cuerpo crudo video/mp4, hasta 25 MB) del pedido <paramref name="pedido"/>. Ancho y alto
    /// son los de la imagen original de la cámara (escala de las zonas).
    /// </summary>
    [HttpPost("clips/{codigo}")]
    [RequestSizeLimit(ClipCalibracionReglas.BytesMaximo + 1024)]
    [Consumes("video/mp4")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SubirClip(string codigo, [FromQuery] Guid pedido, [FromQuery] int? ancho, [FromQuery] int? alto,
        [FromServices] IClipCalibracionService clips)
    {
        var resultado = await clips.RecibirAsync(codigo, pedido, ancho, alto, Request.Body);
        return resultado.IsFailure ? ProblemaDe(resultado, "Clip rechazado") : NoContent();
    }

    /// <summary>Cámaras que alguien mira en vivo (el servicio pregunta cada 2 s), con la conexión.</summary>
    [HttpGet("vivo")]
    [ProducesResponseType(typeof(IEnumerable<ClipPendienteDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> VistasEnVivo([FromServices] IClipCalibracionService clips) =>
        Ok(await clips.ObtenerVistasEnVivoAsync());

    /// <summary>El servicio manda la última foto en vivo (cuerpo crudo image/jpeg, hasta 2 MB).</summary>
    [HttpPost("vivo/{codigo}")]
    [RequestSizeLimit(Application.Services.Implementations.VistasEnVivo.BytesMaximo + 1024)]
    [Consumes("image/jpeg")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> FotoEnVivo(string codigo, [FromServices] IClipCalibracionService clips)
    {
        var resultado = await clips.GuardarFotoEnVivoAsync(codigo, Request.Body);
        return resultado.IsFailure ? ProblemaDe(resultado, "Foto rechazada") : NoContent();
    }

    /// <summary>El servicio no pudo leer la cámara en vivo (el motivo, sin credenciales ni rutas).</summary>
    [HttpPost("vivo/{codigo}/error")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ErrorEnVivo(string codigo, [FromBody] ErrorClipRequest request, [FromServices] IClipCalibracionService clips)
    {
        var resultado = await clips.RegistrarErrorEnVivoAsync(codigo, request.Mensaje);
        return resultado.IsFailure ? ProblemaDe(resultado, "Error rechazado") : NoContent();
    }

    /// <summary>El servicio no pudo bajar el clip (el motivo, sin credenciales ni rutas).</summary>
    [HttpPost("clips/{codigo}/error")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ErrorClip(string codigo, [FromBody] ErrorClipRequest request, [FromServices] IClipCalibracionService clips)
    {
        var resultado = await clips.RegistrarErrorAsync(codigo, request);
        return resultado.IsFailure ? ProblemaDe(resultado, "Error de clip rechazado") : NoContent();
    }
}
