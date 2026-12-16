using PSAG.Mantenimiento.Api.Autorizacion;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PSAG.Mantenimiento.Application.DTOs.Auth;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Services;
using PSAG.Mantenimiento.Infrastructure.Identity;

namespace PSAG.Mantenimiento.Api.Controllers;

[Route("api/[controller]")]
[ApiController]
[SinTurnoObligatorio]
public class AuthController : ApiControllerBase
{
    private readonly IAuthService _authService;
    private readonly ILogger<AuthController> _logger;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IWebHostEnvironment _env;
    private readonly IPermisosService _permisos;
    private readonly ITurnoProduccionService _turnos;

    public AuthController(
        IAuthService authService,
        ILogger<AuthController> logger,
        UserManager<ApplicationUser> userManager,
        IWebHostEnvironment env,
        IPermisosService permisos,
        ITurnoProduccionService turnos)
    {
        _authService = authService;
        _logger = logger;
        _userManager = userManager;
        _env = env;
        _permisos = permisos;
        _turnos = turnos;
    }

    /// <summary>
    /// Iniciar sesión con usuario y contraseña.
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await _authService.LoginAsync(request, cancellationToken);

        if (!result.IsSuccess)
        {
            return Unauthorized(new ProblemDetails
            {
                Title = "Error de autenticación",
                Detail = result.Error,
                Status = StatusCodes.Status401Unauthorized,
                Instance = HttpContext.Request.Path
            });
        }

        return Ok(result.Value);
    }

    /// <summary>
    /// Renovar token de acceso usando el refresh token.
    /// </summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        var result = await _authService.RefreshTokenAsync(request, cancellationToken);

        if (!result.IsSuccess)
        {
            return Unauthorized(new ProblemDetails
            {
                Title = "Error de autenticación",
                Detail = result.Error,
                Status = StatusCodes.Status401Unauthorized,
                Instance = HttpContext.Request.Path
            });
        }

        // T-1143 (2b): un refresh no revive la sesión del obligado a turno que terminó con su turno. El token nuevo conserva
        // el inicio de la sesión (el login), pero además acá se corta: se revoca el refresh token y 401 TURNO_TERMINADO.
        var usuario = result.Value!.Usuario;
        var permisos = await _permisos.ObtenerDeRolesAsync(usuario.Roles, cancellationToken);
        if (permisos.ObligadoATurno)
        {
            var inicio = (await _userManager.FindByIdAsync(usuario.Id))?.UltimoAcceso;
            if (await _turnos.SesionTerminadaConElTurnoAsync(usuario.Id, inicio, cancellationToken))
            {
                await _authService.LogoutAsync(usuario.Id, cancellationToken);
                return TurnoObligatorio.Problema(StatusCodes.Status401Unauthorized, CierreSesionTurnoReglas.TituloTurnoTerminado,
                    CierreSesionTurnoReglas.MensajeTurnoTerminado, CierreSesionTurnoReglas.CodigoTurnoTerminado, HttpContext.Request.Path);
            }
        }

        return Ok(result.Value);
    }

    /// <summary>
    /// Cerrar sesión actual.
    /// </summary>
    [HttpPost("logout")]
    [Authorize]
    [PermitidoConTurnoTerminado]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
        {
            return Unauthorized();
        }

        await _authService.LogoutAsync(CurrentUserId, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Cambiar contraseña del usuario actual.
    /// </summary>
    [HttpPost("change-password")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword([FromBody] CambiarPasswordRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
        {
            return Unauthorized();
        }

        var result = await _authService.CambiarPasswordAsync(CurrentUserId, request, cancellationToken);
        return HandleResult(result);
    }

    /// <summary>
    /// Obtener información del usuario actual.
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(UsuarioInfoDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetCurrentUser(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(CurrentUserId))
        {
            return Unauthorized();
        }

        var result = await _authService.ObtenerUsuarioActualAsync(CurrentUserId, cancellationToken);
        return HandleResult(result);
    }

    /// <summary>
    /// [SOLO DESARROLLO] Establece contraseñas para usuarios de prueba.
    /// </summary>
    [HttpPost("seed-passwords")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> SeedPasswords()
    {
        if (!_env.IsDevelopment())
        {
            return Forbid();
        }

        var results = new List<string>();

        // Primero crear admin si no existe
        var adminUser = await _userManager.FindByNameAsync("admin");
        if (adminUser == null)
        {
            adminUser = new ApplicationUser
            {
                UserName = "admin",
                Email = "admin@psag.local",
                NombreCompleto = "Administrador del Sistema",
                Activo = true,
                RequiereCambioPassword = false,
                EmailConfirmed = true
            };
            var createResult = await _userManager.CreateAsync(adminUser, "Admin123!");
            if (createResult.Succeeded)
            {
                await _userManager.AddToRoleAsync(adminUser, "ADMINISTRADOR");
                results.Add("admin: CREADO");
            }
            else
            {
                results.Add($"admin: ERROR AL CREAR - {string.Join(", ", createResult.Errors.Select(e => e.Description))}");
            }
        }
        else
        {
            var token = await _userManager.GeneratePasswordResetTokenAsync(adminUser);
            var resetResult = await _userManager.ResetPasswordAsync(adminUser, token, "Admin123!");
            results.Add(resetResult.Succeeded ? "admin: PASSWORD ACTUALIZADO" : $"admin: ERROR - {string.Join(", ", resetResult.Errors.Select(e => e.Description))}");
        }

        // Actualizar passwords de otros usuarios existentes
        var usersToSeed = new[]
        {
            ("gerente", "Gerente123!"),
            ("mantenimiento1", "Mant123!"),
            ("supervisor1", "Super123!"),
            ("operario1", "Oper123!"),
            ("operario2", "Oper123!")
        };

        foreach (var (username, password) in usersToSeed)
        {
            var user = await _userManager.FindByNameAsync(username);
            if (user != null)
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                var result = await _userManager.ResetPasswordAsync(user, token, password);
                results.Add(result.Succeeded ? $"{username}: OK" : $"{username}: ERROR - {string.Join(", ", result.Errors.Select(e => e.Description))}");
            }
            else
            {
                results.Add($"{username}: NO ENCONTRADO");
            }
        }

        _logger.LogInformation("Seed de contraseñas ejecutado: {Results}", string.Join("; ", results));

        return Ok(new { message = "Seed completado", results });
    }
}
