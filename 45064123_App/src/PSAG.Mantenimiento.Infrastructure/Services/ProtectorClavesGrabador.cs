using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.Application.Services.Interfaces;

namespace PSAG.Mantenimiento.Infrastructure.Services;

/// <summary>
/// Clave de los grabadores de cámaras cifrada con ASP.NET Core Data Protection (script 48, T-1150).
/// <list type="bullet">
/// <item>Anillo de llaves propio (no el de Identity), en <c>DataProtection:CarpetaLlaves</c> (por defecto, en Windows,
/// <c>C:\PSAG\secretos\dataprotection</c>). En Windows las llaves se protegen además con DPAPI de máquina
/// (<c>DataProtection:ProtegerConDpapi</c>, true por defecto): copiadas a otro equipo no sirven.</item>
/// <item>Propósito fijo <see cref="Proposito"/>: un texto cifrado para otra cosa no se descifra como clave.</item>
/// <item>Sin carpeta configurada (fuera de Windows) o sin permiso: error claro al guardar o al leer; nunca se guarda en claro.</item>
/// </list>
/// Si se pierden las llaves (se borra la carpeta), las claves guardadas no se pueden descifrar: hay que volver a
/// cargarlas en Maestros → Cámaras → Grabadores. Por eso la carpeta va en el backup del servidor.
/// </summary>
public sealed class ProtectorClavesGrabador : IProtectorClavesGrabador
{
    public const string Proposito = "PSAG.Grabadores.Clave.v1";
    public const string NombreAplicacion = "PSAG.Mantenimiento";
    public const string ClaveCarpeta = "DataProtection:CarpetaLlaves";
    public const string ClaveDpapi = "DataProtection:ProtegerConDpapi";
    public const string CarpetaPorDefectoWindows = @"C:\PSAG\secretos\dataprotection";

    private readonly bool _dpapi;
    private readonly object _bloqueo = new();
    private IDataProtector? _protector;

    /// <param name="carpeta">Carpeta de las llaves (absoluta). Null = sin configurar: todo falla con un error claro.</param>
    /// <param name="dpapi">En Windows, proteger las llaves con DPAPI de máquina.</param>
    public ProtectorClavesGrabador(string? carpeta, bool dpapi = true)
    {
        Carpeta = string.IsNullOrWhiteSpace(carpeta) ? null : carpeta;
        _dpapi = dpapi;
    }

    /// <summary>Carpeta de las llaves, o null si no está configurada.</summary>
    public string? Carpeta { get; }

    public string Proteger(string clave)
    {
        var protector = Protector();
        try
        {
            return protector.Protect(clave);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new ProteccionClavesException("no se pudieron crear o leer las llaves de Data Protection (revisá permisos de la carpeta de llaves).", ex);
        }
    }

    public string Desproteger(string claveCifrada)
    {
        var protector = Protector();
        try
        {
            return protector.Unprotect(claveCifrada);
        }
        catch (CryptographicException ex)
        {
            throw new ProteccionClavesException("la clave se cifró con otras llaves de Data Protection o está dañada", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProteccionClavesException("no se pudieron leer las llaves de Data Protection (revisá permisos de la carpeta de llaves)", ex);
        }
    }

    /// <summary>Crea el protector la primera vez (no al arrancar la API: sin carpeta, la API anda igual). Un error no queda guardado.</summary>
    private IDataProtector Protector()
    {
        if (_protector != null)
            return _protector;
        if (Carpeta == null)
            throw new ProteccionClavesException($"falta configurar la carpeta de llaves ({ClaveCarpeta})");
        lock (_bloqueo)
        {
            if (_protector != null)
                return _protector;
            try
            {
                var directorio = Directory.CreateDirectory(Carpeta);
                var proveedor = DataProtectionProvider.Create(directorio, b =>
                {
                    b.SetApplicationName(NombreAplicacion);
                    if (_dpapi && OperatingSystem.IsWindows())
                        b.ProtectKeysWithDpapi(protectToLocalMachine: true);
                });
                _protector = proveedor.CreateProtector(Proposito);
                return _protector;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            {
                throw new ProteccionClavesException("no se pudo abrir la carpeta de llaves de Data Protection (revisá que exista y que la cuenta de la API tenga permiso)", ex);
            }
        }
    }
}

public static class ProtectorClavesGrabadorExtensions
{
    /// <summary>
    /// Registra el cifrado de las claves de los grabadores. La carpeta sale de <c>DataProtection:CarpetaLlaves</c> (relativa
    /// a <paramref name="carpetaBase"/> si no es absoluta); vacía = <c>C:\PSAG\secretos\dataprotection</c> en Windows y
    /// sin configurar en Linux (DEV: <c>DataProtection__CarpetaLlaves</c>).
    /// </summary>
    public static IServiceCollection AddProtectorClavesGrabador(this IServiceCollection services, IConfiguration configuration, string carpetaBase)
    {
        var configurada = configuration[ProtectorClavesGrabador.ClaveCarpeta];
        string? carpeta = string.IsNullOrWhiteSpace(configurada)
            ? (OperatingSystem.IsWindows() ? ProtectorClavesGrabador.CarpetaPorDefectoWindows : null)
            : configurada;
        if (carpeta != null && !Path.IsPathRooted(carpeta))
            carpeta = Path.Combine(carpetaBase, carpeta);
        var dpapi = !bool.TryParse(configuration[ProtectorClavesGrabador.ClaveDpapi], out var valor) || valor;

        services.AddSingleton<IProtectorClavesGrabador>(sp =>
        {
            var protector = new ProtectorClavesGrabador(carpeta, dpapi);
            var logger = sp.GetService<ILoggerFactory>()?.CreateLogger<ProtectorClavesGrabador>();
            if (carpeta == null)
                logger?.LogWarning("Claves de grabadores: falta {Clave}; no se van a poder guardar ni pasar al servicio de conteo", ProtectorClavesGrabador.ClaveCarpeta);
            else
                logger?.LogInformation("Claves de grabadores: llaves de Data Protection en {Carpeta}", carpeta);
            return protector;
        });
        return services;
    }
}
