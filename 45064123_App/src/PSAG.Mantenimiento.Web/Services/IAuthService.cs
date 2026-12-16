namespace PSAG.Mantenimiento.Web.Services;

public interface IAuthService
{
    Task<LoginResult> LoginAsync(string username, string password);
    /// <summary>
    /// Cierra la sesión (avisa a la API, que revoca el refresh token, y borra el token local). T-1143 (2b): con
    /// <paramref name="turnoTerminado"/>, la sesión terminó con el turno: cualquier redirección al login que dispare el
    /// cierre (401 de llamadas en vuelo, páginas protegidas) va a "Terminó tu turno" y no a "sesión vencida".
    /// </summary>
    Task LogoutAsync(bool turnoTerminado = false);
    Task<string?> GetTokenAsync();
    Task<bool> IsAuthenticatedAsync();
}

public class LoginResult
{
    public bool Success { get; set; }
    public string? Token { get; set; }
    public string? Error { get; set; }
    public string? UserName { get; set; }
    public string? NombreCompleto { get; set; }
    public List<string> Roles { get; set; } = new();
}

public class LoginRequest
{
    public string Usuario { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class LoginResponse
{
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public DateTimeOffset Expiration { get; set; }
    public UsuarioInfoDto Usuario { get; set; } = null!;
}

public class UsuarioInfoDto
{
    public string Id { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string NombreCompleto { get; set; } = string.Empty;
    public List<string> Roles { get; set; } = new();
}
