using PSAG.Mantenimiento.Api.Autorizacion;
using PSAG.Mantenimiento.Domain.Permisos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Interfaces;
using PSAG.Mantenimiento.Domain.Services;
using PSAG.Mantenimiento.Infrastructure.Identity;

namespace PSAG.Mantenimiento.Api.Controllers;

/// <summary>
/// Turno de producción (T-798 etapa 2; rehace T-783 sobre el evento turno). El operario toma el turno de sus líneas
/// en "Inicio de turno"; el supervisor (o mantenimiento / administrador) lo corrige desde "Turnos de producción".
/// Los permisos por línea se validan en el servicio; acá se completan los nombres de usuario.
/// </summary>
[Route("api/turnos-produccion")]
[ApiController]
[Authorize]
public class TurnosProduccionController : ApiControllerBase
{
    private const string TituloError = "No se pudo completar la operación del turno";

    private readonly ITurnoProduccionService _servicio;
    private readonly IUnitOfWork _unitOfWork;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly TimeZoneInfo _zonaPlanta;

    public TurnosProduccionController(
        ITurnoProduccionService servicio, IUnitOfWork unitOfWork, UserManager<ApplicationUser> userManager, TimeZoneInfo zonaPlanta)
    {
        _servicio = servicio;
        _unitOfWork = unitOfWork;
        _userManager = userManager;
        _zonaPlanta = zonaPlanta;
    }

    /// <summary>Qué preguntarle al operario que acaba de entrar: sus líneas, el turno en curso, operador y producto actuales.</summary>
    [HttpGet("propuesta")]
    [ProducesResponseType(typeof(PropuestaTurnoProduccionDto), StatusCodes.Status200OK)]
    [Permiso(Opciones.ProduccionOperacionTurno, AccionPermiso.Ver)]
    [SinTurnoObligatorio]
    public async Task<IActionResult> GetPropuesta()
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();

        var propuesta = await _servicio.ObtenerPropuestaAsync(CurrentUserId, Roles, await ObligadoATurnoAsync());
        var nombres = await _userManager.NombresVisiblesAsync(propuesta.Lineas.Select(o => o.OperadorActualUsuarioId));
        foreach (var o in propuesta.Lineas)
            o.OperadorActualNombre = nombres.NombreDe(o.OperadorActualUsuarioId);
        return Ok(propuesta);
    }

    /// <summary>
    /// Abre o toma el turno en curso de la línea. Operario habilitado en la línea: queda como operador (LOGIN).
    /// Supervisor / mantenimiento / administrador sin habilitación en la línea: lo abre como SUPERVISOR.
    /// </summary>
    [HttpPost("abrir")]
    [ProducesResponseType(typeof(AperturaTurnoProduccionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [Permiso(Opciones.ProduccionOperacionTurno, AccionPermiso.Alta)]
    [SinTurnoObligatorio]
    public async Task<IActionResult> Abrir([FromBody] AbrirTurnoProduccionRequest request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();

        var lineas = await LineasAsignadasAsync(_unitOfWork.OperadoresLinea);
        // T-802: el obligado a turno siempre lo toma como operador (LOGIN): sólo en sus líneas habilitadas y uno a la vez.
        var obligado = await ObligadoATurnoAsync();
        if (obligado && !lineas.Contains(request.LineaId))
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Title = "Línea no habilitada",
                Detail = "No estás habilitado en esa línea: sólo podés abrir el turno de tus líneas habilitadas (Configuración → Usuarios).",
                Status = StatusCodes.Status403Forbidden
            });
        var origen = (Roles.Contains(RolesSistema.Operario) || obligado) && lineas.Contains(request.LineaId)
            ? OrigenAperturaTurno.LOGIN
            : OrigenAperturaTurno.SUPERVISOR;
        var resultado = await _servicio.AbrirAsync(request.LineaId, CurrentUserId, origen, request.ProductoMaestroId, request.Relevar, Roles, lineas,
            request.DesdeProducto, request.DesdeHora);
        if (resultado.IsFailure)
            return ProblemaDe(resultado, resultado.ErrorCode == Application.Services.Implementations.TurnoProduccionService.CodigoProductoRequerido
                ? "Producto requerido"
                : resultado.ErrorCode?.StartsWith("DESDE_") == true ? "Hora del producto no válida" : "No se pudo tomar el turno",
                "Línea no encontrada", "Sin permiso sobre la línea");

        var dto = resultado.Value!;
        var nombres = await _userManager.NombresVisiblesAsync(IdsDe(dto.Turno).Append(dto.ReemplazadoUsuarioId));
        CompletarNombres(dto.Turno, nombres);
        dto.ReemplazadoNombre = nombres.NombreDe(dto.ReemplazadoUsuarioId);
        return Ok(dto);
    }

    /// <summary>Cambio de producto de un turno abierto (cierra el tramo vigente y abre otro con snapshot del objetivo).</summary>
    [HttpPost("{id:long}/cambiar-producto")]
    [ProducesResponseType(typeof(TurnoProduccionDto), StatusCodes.Status200OK)]
    [Permiso(Opciones.ProduccionOperacionTurno, AccionPermiso.Modificar)]
    [DelTurno(RecursoDelTurno.TurnoProduccion, "id")]
    public async Task<IActionResult> CambiarProducto(long id, [FromBody] CambiarProductoTurnoRequest request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.CambiarProductoAsync(id, request, CurrentUserId, Roles, await LineasAsignadasAsync(_unitOfWork.OperadoresLinea));
        return await RespuestaAsync(resultado);
    }

    /// <summary>El usuario (habilitado en la línea) releva al operador vigente.</summary>
    [HttpPost("{id:long}/relevar")]
    [ProducesResponseType(typeof(TurnoProduccionDto), StatusCodes.Status200OK)]
    [Permiso(Opciones.ProduccionOperacionTurno, AccionPermiso.Modificar)]
    [SinTurnoObligatorio]
    public async Task<IActionResult> Relevar(long id)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.RelevarAsync(id, CurrentUserId, Roles, await LineasAsignadasAsync(_unitOfWork.OperadoresLinea));
        return await RespuestaAsync(resultado);
    }

    /// <summary>
    /// Turno automático (B.8): "Terminar mi turno". Cierra el tramo del operador (su sesión). Antes de la hora de fin, el turno
    /// de máquina sigue abierto "sin operador"; durante la tolerancia, termina la sesión del turno que ya cerró.
    /// </summary>
    [HttpPost("{id:long}/terminar")]
    [ProducesResponseType(typeof(TurnoProduccionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [Permiso(Opciones.ProduccionOperacionTurno, AccionPermiso.Modificar)]
    [DelTurno(RecursoDelTurno.TurnoProduccion, "id")]
    [PermitidoEnTolerancia]
    public async Task<IActionResult> Terminar(long id)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.TerminarMiTurnoAsync(id, CurrentUserId);
        return await RespuestaAsync(resultado);
    }

    /// <summary>
    /// T-1143 (2b) · Cuándo se cierra la sesión del obligado a turno (fin del turno / de su tramo + la tolerancia del turno).
    /// La Web avisa 60 s antes y, vencida, hace logout y lleva al login con "Terminó tu turno". Responde también con la
    /// sesión ya vencida (Vencida = true) para que la Web pueda cerrar ordenadamente. A los demás: Aplica = false.
    /// </summary>
    [HttpGet("mio/cierre-sesion")]
    [ProducesResponseType(typeof(CierreSesionDto), StatusCodes.Status200OK)]
    [Permiso(Opciones.ProduccionOperacionTurno, AccionPermiso.Ver)]
    [SinTurnoObligatorio]
    [PermitidoConTurnoTerminado]
    public async Task<IActionResult> GetMiCierreSesion()
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        if (!(await PermisosDeRequest.ObtenerAsync(HttpContext, User)).ObligadoATurno)
            return Ok(new CierreSesionDto());
        return Ok(await _servicio.ObtenerCierreSesionAsync(CurrentUserId, TurnoObligatorio.InicioSesion(User)));
    }

    /// <summary>
    /// Turno automático (B.6): el turno ya cerrado en el que el usuario sigue en su tolerancia (puede declarar y corregir sus
    /// detenciones y terminarlo). 204 si no tiene.
    /// </summary>
    [HttpGet("mio/tolerancia")]
    [ProducesResponseType(typeof(SesionToleranciaDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [Permiso(Opciones.ProduccionOperacionTurno, AccionPermiso.Ver)]
    [SinTurnoObligatorio]
    public async Task<IActionResult> GetMiTolerancia()
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var dto = await _servicio.ObtenerSesionEnToleranciaDtoAsync(CurrentUserId);
        return dto == null ? NoContent() : Ok(dto);
    }

    /// <summary>
    /// Cierre manual del turno de máquina: sólo después de su hora de fin (si el job no lo cerró); antes, 400 (el operario
    /// termina SU turno con "terminar"). El cierre anticipado por supervisor no está (duda abierta).
    /// </summary>
    [HttpPost("{id:long}/cerrar")]
    [ProducesResponseType(typeof(TurnoProduccionDto), StatusCodes.Status200OK)]
    [Permiso(Opciones.ProduccionOperacionTurno, AccionPermiso.Modificar)]
    [DelTurno(RecursoDelTurno.TurnoProduccion, "id")]
    public async Task<IActionResult> Cerrar(long id, [FromBody] CerrarTurnoProduccionRequest? request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.CerrarAsync(id, request?.Observacion, CurrentUserId, Roles, await LineasAsignadasAsync(_unitOfWork.OperadoresLinea));
        return await RespuestaAsync(resultado);
    }

    /// <summary>Turno abierto de la línea (o el de la hora actual). 204 si no hay.</summary>
    [HttpGet("actual")]
    [ProducesResponseType(typeof(TurnoProduccionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [Permiso(Opciones.ProduccionOperacionTurno, AccionPermiso.Ver)]
    [SinTurnoObligatorio]
    public async Task<IActionResult> GetActual([FromQuery] int lineaId)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        // El operario sólo ve sus líneas (como las detenciones); el resto de los roles, todas.
        if (Roles.Count == 1 && Roles.Contains(RolesSistema.Operario)
            && !(await LineasAsignadasAsync(_unitOfWork.OperadoresLinea)).Contains(lineaId))
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Title = "Línea no asignada",
                Detail = "No estás habilitado en esa línea.",
                Status = StatusCodes.Status403Forbidden
            });

        var dto = await _servicio.ObtenerActualAsync(lineaId);
        if (dto == null)
            return NoContent();
        CompletarNombres(dto, await _userManager.NombresVisiblesAsync(IdsDe(dto)));
        return Ok(dto);
    }

    /// <summary>
    /// T-802: el turno abierto en el que el usuario es el operador vigente (a lo sumo uno). 204 si no tiene. La Web lo usa
    /// para saber si el obligado a turno puede trabajar y para fijar la línea, el turno y la fecha.
    /// </summary>
    [HttpGet("mio")]
    [ProducesResponseType(typeof(TurnoProduccionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [Permiso(Opciones.ProduccionOperacionTurno, AccionPermiso.Ver)]
    [SinTurnoObligatorio]
    public async Task<IActionResult> GetMio()
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var dto = await _servicio.ObtenerMioAsync(CurrentUserId);
        if (dto == null)
            return NoContent();
        CompletarNombres(dto, await _userManager.NombresVisiblesAsync(IdsDe(dto)));
        return Ok(dto);
    }

    private async Task<bool> ObligadoATurnoAsync() =>
        (await PermisosDeRequest.ObtenerAsync(HttpContext, User)).ObligadoATurno;

    /// <summary>Listado del supervisor: cada línea × turno del día (por defecto hoy), con operadores, tramos y estado.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(TurnosProduccionDiaDto), StatusCodes.Status200OK)]
    [Permiso(Opciones.ProduccionTurnos, AccionPermiso.Ver)]
    public async Task<IActionResult> GetDia([FromQuery] DateOnly? fecha, [FromQuery] int? lineaId)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();

        var dia = await _servicio.ObtenerDiaAsync(fecha ?? HoraPlanta.Hoy(_zonaPlanta), lineaId, Roles,
            await LineasAsignadasAsync(_unitOfWork.OperadoresLinea));
        var nombres = await _userManager.NombresVisiblesAsync(dia.Filas.SelectMany(f =>
            IdsDe(f.Turno).Concat(f.OperadoresHabilitados.Select(o => o.UsuarioId))));
        foreach (var f in dia.Filas)
        {
            CompletarNombres(f.Turno, nombres);
            foreach (var o in f.OperadoresHabilitados)
                o.Nombre = nombres.NombreDe(o.UsuarioId) ?? o.UsuarioId;
            f.OperadoresHabilitados = f.OperadoresHabilitados.OrderBy(o => o.Nombre).ToList();
        }
        return Ok(dia);
    }

    /// <summary>Corrección del operador (supervisor, con motivo; el tramo nuevo anula al anterior).</summary>
    [HttpPost("{id:long}/corregir-operador")]
    [ProducesResponseType(typeof(TurnoProduccionDto), StatusCodes.Status200OK)]
    [Permiso(Opciones.ProduccionTurnos, AccionPermiso.Modificar)]
    public async Task<IActionResult> CorregirOperador(long id, [FromBody] CorregirOperadorTurnoRequest request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.CorregirOperadorAsync(id, request, CurrentUserId, Roles, await LineasAsignadasAsync(_unitOfWork.OperadoresLinea));
        return await RespuestaAsync(resultado);
    }

    /// <summary>Corrección del producto (supervisor, con motivo; el tramo nuevo anula al anterior).</summary>
    [HttpPost("{id:long}/corregir-producto")]
    [ProducesResponseType(typeof(TurnoProduccionDto), StatusCodes.Status200OK)]
    [Permiso(Opciones.ProduccionTurnos, AccionPermiso.Modificar)]
    public async Task<IActionResult> CorregirProducto(long id, [FromBody] CorregirProductoTurnoRequest request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.CorregirProductoAsync(id, request, CurrentUserId, Roles, await LineasAsignadasAsync(_unitOfWork.OperadoresLinea));
        return await RespuestaAsync(resultado);
    }

    /// <summary>
    /// Producción oficial de un tramo cerrado (T-798 etapa 5): VALIDAR lo de la cámara, CORREGIRLO (con motivo) o cargar
    /// a MANO (p. ej. bolsones sin cámara). Insert-only: la fila nueva anula a la vigente.
    /// </summary>
    [HttpPost("{id:long}/produccion")]
    [ProducesResponseType(typeof(ProduccionTurnoDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [Permiso(Opciones.ProduccionTurnos, AccionPermiso.Modificar)]
    public async Task<IActionResult> RegistrarProduccion(long id, [FromBody] RegistrarProduccionTurnoRequest request)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
            return Unauthorized();
        var resultado = await _servicio.RegistrarProduccionAsync(id, request, CurrentUserId, Roles, await LineasAsignadasAsync(_unitOfWork.OperadoresLinea));
        return resultado.IsFailure
            ? ProblemaDe(resultado, "No se pudo registrar la producción", "Turno no encontrado", "Sin permiso sobre la línea")
            : Ok(resultado.Value);
    }

    private async Task<IActionResult> RespuestaAsync(Application.Common.Result<TurnoProduccionDto> resultado)
    {
        if (resultado.IsFailure)
            return ProblemaDe(resultado, TituloError, "Turno no encontrado", "Sin permiso sobre la línea");
        var dto = resultado.Value!;
        CompletarNombres(dto, await _userManager.NombresVisiblesAsync(IdsDe(dto)));
        return Ok(dto);
    }

    private static IEnumerable<string?> IdsDe(TurnoProduccionDto? t) =>
        t == null
            ? []
            : t.Operadores.SelectMany(o => new[] { o.OperadorUsuarioId, o.RegistradoPorUsuarioId })
                .Concat(t.Productos.Select(p => p.DeclaradoPorUsuarioId))
                .Append(t.AbiertoPorUsuarioId)
                .Append(t.CerradoPorUsuarioId);

    private static void CompletarNombres(TurnoProduccionDto? t, IReadOnlyDictionary<string, string> nombres)
    {
        if (t == null)
            return;
        t.AbiertoPorNombre = nombres.NombreDe(t.AbiertoPorUsuarioId);
        t.CerradoPorNombre = nombres.NombreDe(t.CerradoPorUsuarioId);
        foreach (var o in t.Operadores)
        {
            o.OperadorNombre = nombres.NombreDe(o.OperadorUsuarioId) ?? o.OperadorUsuarioId;
            o.RegistradoPorNombre = nombres.NombreDe(o.RegistradoPorUsuarioId);
        }
        foreach (var p in t.Productos)
            p.DeclaradoPorNombre = nombres.NombreDe(p.DeclaradoPorUsuarioId);
        // OperadorActual / ProductoActual son las mismas instancias que las de las listas.
    }
}
