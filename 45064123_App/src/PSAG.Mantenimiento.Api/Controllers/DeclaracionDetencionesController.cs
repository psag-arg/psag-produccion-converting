using PSAG.Mantenimiento.Api.Autorizacion;
using PSAG.Mantenimiento.Domain.Permisos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PSAG.Mantenimiento.Application.DTOs.Detenciones;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Interfaces;
using PSAG.Mantenimiento.Domain.Services;
using PSAG.Mantenimiento.Infrastructure.Identity;

namespace PSAG.Mantenimiento.Api.Controllers;

/// <summary>
/// Detenciones automáticas de la cámara (T-610): datos para declarar, declarar y aviso de fin de turno.
/// Aparte de DetencionesController para no mezclar el alta manual. La restricción por línea se valida acá.
/// </summary>
[Route("api/detenciones")]
[ApiController]
[Authorize]
public class DeclaracionDetencionesController : ApiControllerBase
{
    private readonly IDeclaracionDetencionService _servicio;
    private readonly IUnitOfWork _unitOfWork;
    private readonly UserManager<ApplicationUser> _userManager;

    public DeclaracionDetencionesController(IDeclaracionDetencionService servicio, IUnitOfWork unitOfWork, UserManager<ApplicationUser> userManager)
    {
        _servicio = servicio;
        _unitOfWork = unitOfWork;
        _userManager = userManager;
    }

    /// <summary>Detención para la pantalla de declaración (hora de parada, arranque sugerido por la cámara, maquinista).</summary>
    [HttpGet("{id:long}/declaracion")]
    [ProducesResponseType(typeof(DeclaracionDetencionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Permiso(Opciones.DetencionesListado, AccionPermiso.Ver)]
    [DelTurno(RecursoDelTurno.Detencion, "id")]
    [PermitidoEnTolerancia]
    public async Task<IActionResult> GetDeclaracion(long id)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();

        var resultado = await _servicio.ObtenerAsync(id);
        if (resultado.IsFailure)
            return ProblemaDe(resultado, "No se pudo abrir la detención", "Detención no encontrada");
        var dto = resultado.Value!;
        // Misma restricción por línea que al declarar: el operario sólo ve las de sus líneas.
        if (!await PuedeOperarLineaAsync(dto.LineaId))
            return LineaNoAsignada();
        if (dto.MaquinistaUsuarioId != null)
            dto.MaquinistaNombre = (await _userManager.NombresVisiblesAsync([dto.MaquinistaUsuarioId])).NombreDe(dto.MaquinistaUsuarioId);
        return Ok(dto);
    }

    /// <summary>El operador completa la detención automática: pasa a REGISTRADA (flujo normal).</summary>
    [HttpPost("{id:long}/declarar")]
    [ProducesResponseType(typeof(DeclararDetencionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [Permiso(Opciones.DetencionesListado, AccionPermiso.Alta)]
    [DelTurno(RecursoDelTurno.Detencion, "id")]
    [PermitidoEnTolerancia]
    public async Task<IActionResult> Declarar(long id, [FromBody] DeclararDetencionRequest request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();

        var detencion = await _unitOfWork.Detenciones.GetByIdAsync(id);
        if (detencion == null)
            return NotFound(new ProblemDetails { Title = "Detención no encontrada", Status = StatusCodes.Status404NotFound });

        var asignacion = await _unitOfWork.OperadoresLinea.GetByUsuarioYLineaAsync(CurrentUserId, detencion.LineaId);
        if (!DetencionCargaReglas.PuedeCargarEnLinea(Roles, asignacion != null))
            return LineaNoAsignada();

        // T-1253: todos los campos que siempre corresponden son obligatorios (400 por campo). Una ya declarada sigue con
        // su mensaje de siempre ("ya fue declarada"), que da el servicio.
        if (detencion.EsPendienteDeclaracion)
        {
            var faltan = DeclaracionCamposReglas.FaltantesDeclaracion(
                request.TipoFallaId, request.Descripcion, request.HoraArranque, request.MinutosDeclarados);
            if (faltan.Count > 0)
                return CamposObligatorios.Respuesta(faltan, HttpContext?.Request.Path.Value);
        }

        var resultado = await _servicio.DeclararAsync(id, request, CurrentUserId, asignacion);
        return resultado.IsFailure
            ? ProblemaDe(resultado, "No se pudo declarar la detención", "Detención no encontrada", tituloConcurrencia: "La detención cambió")
            : Ok(resultado.Value);
    }

    /// <summary>
    /// Aviso de fin de turno: pendientes de declaración de las líneas del usuario y minutos para el fin del turno.
    /// Administrador y supervisor sin líneas asignadas ven todas. No bloquea el cierre de turno.
    /// </summary>
    [HttpGet("aviso-fin-turno")]
    [ProducesResponseType(typeof(AvisoFinTurnoDto), StatusCodes.Status200OK)]
    [Permiso(Opciones.DetencionesListado, AccionPermiso.Ver)]
    public async Task<IActionResult> GetAvisoFinTurno([FromQuery] int minutosAviso = DetencionCamaraReglas.MinutosAvisoFinTurnoPorDefecto)
    {
        // Gerencia (sólo lectura) y quien no declara no reciben el aviso.
        if (!DetencionCamaraReglas.VeDeclaracion(Roles))
            return Ok(new AvisoFinTurnoDto { MinutosAviso = minutosAviso });

        var lineas = await LineasAsignadasAsync(_unitOfWork.OperadoresLinea);
        var veTodas = lineas.Length == 0 && Roles.Any(r => r is RolesSistema.Administrador or RolesSistema.Supervisor);
        return Ok(await _servicio.ObtenerAvisoFinTurnoAsync(veTodas ? null : lineas, Math.Clamp(minutosAviso, 5, 120)));
    }

    private async Task<bool> PuedeOperarLineaAsync(int lineaId) =>
        DetencionCargaReglas.PuedeCargarEnLinea(Roles,
            await _unitOfWork.OperadoresLinea.GetByUsuarioYLineaAsync(CurrentUserId!, lineaId) != null);

    private ObjectResult LineaNoAsignada() => StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
    {
        Title = "Línea no asignada",
        Detail = DetencionCargaReglas.MensajeLineaNoAsignada,
        Status = StatusCodes.Status403Forbidden
    });
}
