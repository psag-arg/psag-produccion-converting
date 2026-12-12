namespace PSAG.Mantenimiento.Application.Services.Interfaces;

/// <summary>
/// Cifra y descifra la clave de los grabadores de cámaras (CAM_Grabadores.ClaveCifrada, script 48, T-1150). La
/// implementación de la API usa ASP.NET Core Data Protection con un propósito fijo y las llaves en una carpeta del
/// servidor (<c>DataProtection:CarpetaLlaves</c>). Nunca loguea ni devuelve en un error la clave en claro.
/// </summary>
public interface IProtectorClavesGrabador
{
    /// <summary>Cifra la clave. Tira <see cref="ProteccionClavesException"/> si no hay llaves (carpeta sin configurar o sin permiso).</summary>
    string Proteger(string clave);

    /// <summary>Descifra la clave. Tira <see cref="ProteccionClavesException"/> si no hay llaves o la clave no es de estas llaves.</summary>
    string Desproteger(string claveCifrada);
}

/// <summary>Error de Data Protection, con un mensaje para mostrar (sin la clave ni rutas internas de más).</summary>
public sealed class ProteccionClavesException : Exception
{
    public ProteccionClavesException(string mensaje, Exception? causa = null) : base(mensaje, causa)
    {
    }
}
