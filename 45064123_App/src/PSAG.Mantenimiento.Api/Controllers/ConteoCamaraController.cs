using PSAG.Mantenimiento.Api.Autorizacion;
using PSAG.Mantenimiento.Domain.Permisos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Application.Services.Interfaces;

namespace PSAG.Mantenimiento.Api.Controllers;

/// <summary>
/// Conteo de producción y paradas detectadas por cámara (T-610). Consultas con sesión; todos los usuarios ven
/// (como Calidad). El servicio de conteo entra por <see cref="ConteoCamaraIngestaController"/>. Sin DELETE ni edición.
/// </summary>
[Route("api/conteo-camara")]
[ApiController]
[Authorize]
public class ConteoCamaraController : ApiControllerBase
{
    private readonly IConteoCamaraService _servicio;

    public ConteoCamaraController(IConteoCamaraService servicio) => _servicio = servicio;

    /// <summary>
    /// Paradas detectadas por la cámara con su cruce con las detenciones cargadas
    /// (CON_DETENCION / POSIBLE / SIN_DETENCION). soloSinDetencion=true deja sólo las que nadie cargó.
    /// </summary>
    [HttpGet("paradas")]
    [ProducesResponseType(typeof(ParadasCamaraResultado), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [Permiso(AccionPermiso.Ver, Opciones.CalidadParadasCamara, Opciones.ProduccionTurnos, Opciones.ProduccionPresupuestoReal, Opciones.DetencionesListado)]
    public async Task<IActionResult> GetParadas([FromQuery] ParadasCamaraFiltroRequest filtro)
    {
        var resultado = await _servicio.ObtenerParadasAsync(filtro);
        return resultado.IsFailure ? ErrorResult(resultado) : Ok(resultado.Value);
    }

    /// <summary>Cantidad por hora, carril y turno de producción de un día de planta (en la magnitud de cada cámara).</summary>
    [HttpGet("produccion")]
    [ProducesResponseType(typeof(ProduccionCamaraDto), StatusCodes.Status200OK)]
    [Permiso(AccionPermiso.Ver, Opciones.CalidadParadasCamara, Opciones.ProduccionTurnos, Opciones.ProduccionPresupuestoReal, Opciones.DetencionesListado)]
    public async Task<IActionResult> GetProduccion([FromQuery] DateOnly fecha, [FromQuery] int? lineaId, [FromQuery] int? camaraId)
    {
        var resultado = await _servicio.ObtenerProduccionAsync(fecha, lineaId, camaraId);
        return resultado.IsFailure ? ErrorResult(resultado) : Ok(resultado.Value);
    }

    /// <summary>Alertas de cámara (congelada, sin video, sin datos, sin configuración): abiertas y las cerradas en las últimas <c>horas</c> (24 por defecto).</summary>
    [HttpGet("alertas")]
    [ProducesResponseType(typeof(IReadOnlyList<AlertaCamaraDto>), StatusCodes.Status200OK)]
    [Permiso(AccionPermiso.Ver, Opciones.CalidadParadasCamara, Opciones.ProduccionTurnos, Opciones.ProduccionPresupuestoReal, Opciones.DetencionesListado)]
    public async Task<IActionResult> GetAlertas([FromQuery] int? lineaId, [FromQuery] int horas = 24) =>
        Ok(await _servicio.ObtenerAlertasAsync(lineaId, horas));

    private IActionResult ErrorResult(Result resultado) => ProblemaDe(resultado, "Error de validación");
}

/// <summary>
/// Punto de entrada del servicio de conteo por cámara (T-610). Sin sesión: misma clave de servicio que la
/// ingesta de calidad (header X-Clave-Ingesta contra Calidad:ClaveIngesta; sin clave 503). Idempotente.
/// </summary>
[Route("api/conteo-camara/ingesta")]
[ApiController]
[AllowAnonymous]
[ClaveIngestaCalidad]
public class ConteoCamaraIngestaController : ApiControllerBase
{
    private readonly IConteoCamaraService _servicio;
    private readonly ILogger<ConteoCamaraIngestaController> _logger;

    public ConteoCamaraIngestaController(IConteoCamaraService servicio, ILogger<ConteoCamaraIngestaController> logger)
    {
        _servicio = servicio;
        _logger = logger;
    }

    /// <summary>Guarda un lote de minutos y paradas. 200 con cuántos fueron nuevos y cuántos ya estaban.</summary>
    [HttpPost]
    [RequestSizeLimit(5 * 1024 * 1024)]
    [ProducesResponseType(typeof(IngestaConteoCamaraRespuesta), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Ingestar([FromBody] IngestaConteoCamaraRequest request)
    {
        var resultado = await _servicio.IngestarAsync(request);
        if (resultado.IsFailure)
        {
            _logger.LogWarning("Lote de conteo por cámara rechazado: {Motivo}", resultado.ErrorMessage);
            return ProblemaDe(resultado, "Lote de conteo inválido");
        }
        return Ok(resultado.Value);
    }
}

/// <summary>
/// T-1218 · Conteo PROVISIONAL del servicio (el minuto en curso y lo que espera el próximo lote), cada
/// ConteoCamara:Api:SegundosEntreParciales. No va a la base: queda en memoria de la API para el tablero del turno ABIERTO y
/// se avisa por SignalR. Misma clave que la ingesta. 204.
/// </summary>
[Route("api/conteo-camara/parcial")]
[ApiController]
[AllowAnonymous]
[ClaveIngestaCalidad]
public class ConteoCamaraParcialController : ApiControllerBase
{
    private readonly ParcialConteoCamaraService _servicio;
    private readonly INotificadorTablero? _notificador;

    public ConteoCamaraParcialController(ParcialConteoCamaraService servicio, INotificadorTablero? notificador = null)
    {
        _servicio = servicio;
        _notificador = notificador;
    }

    [HttpPost]
    [RequestSizeLimit(256 * 1024)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Guardar([FromBody] ParcialConteoCamaraRequest request)
    {
        var resultado = await _servicio.GuardarAsync(request, HttpContext.RequestAborted);
        if (resultado.IsFailure)
            return ProblemaDe(resultado, "Parcial de conteo inválido");
        // Sólo el turno abierto: un turno cerrado no tiene parciales ni refresco rápido.
        if (resultado.Value is { } turno && _notificador != null)
            await _notificador.NotificarAsync([new CambioTablero(turno, MotivoCambioTablero.Parcial)], HttpContext.RequestAborted);
        return NoContent();
    }
}
