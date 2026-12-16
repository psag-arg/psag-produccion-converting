using System.Security.Cryptography;
using System.Text;

namespace PSAG.Mantenimiento.ConteoCamara.Video;

/// <summary>
/// Credenciales de un grabador (NVR/DVR): las de Maestros → Cámaras → Grabadores (usuario y clave que la API manda por el
/// endpoint interno de configuración, script 48, T-1150) o, de respaldo, las de un archivo .env fuera del repo
/// (NVR=..., NVR_USER=..., NVR_PASS=...). Nunca se imprimen: <see cref="ToString"/> y <see cref="Ocultar"/> tapan la clave.
/// </summary>
public sealed class CredencialesNvr
{
    public string Host { get; }
    public string Usuario { get; }
    private readonly string _clave;

    private CredencialesNvr(string host, string usuario, string clave)
    {
        Host = host;
        Usuario = usuario;
        _clave = clave;
    }

    /// <summary>Credenciales del grabador de Maestros (script 48).</summary>
    public static CredencialesNvr Crear(string host, string usuario, string clave)
    {
        if (string.IsNullOrWhiteSpace(usuario) || string.IsNullOrEmpty(clave))
            throw new InvalidOperationException("Faltan el usuario o la clave del grabador.");
        return new CredencialesNvr(NormalizarHost(host), usuario, clave);
    }

    public static CredencialesNvr Leer(string archivo)
    {
        if (!File.Exists(archivo))
            throw new FileNotFoundException($"No existe el archivo de credenciales del NVR: {archivo}", archivo);

        var valores = Parsear(File.ReadAllLines(archivo));
        string Requerido(string clave) =>
            valores.TryGetValue(clave, out var v) && !string.IsNullOrWhiteSpace(v)
                ? v
                : throw new InvalidOperationException($"Falta {clave} en {archivo}.");

        return new CredencialesNvr(NormalizarHost(Requerido("NVR")), Requerido("NVR_USER"), Requerido("NVR_PASS"));
    }

    /// <summary>
    /// Las credenciales de una fuente (script 48, T-1150): las de Maestros si las tiene; si no, las del archivo .env.
    /// La clave del archivo sólo se usa con el host que dice el propio archivo (NVR=): si el grabador de Maestros tiene
    /// otro host, se rechaza. Así, cambiar la IP de un grabador en Maestros no manda la clave del archivo a otro equipo
    /// (las claves cargadas en Maestros ya tienen esa protección: cambiar la IP obliga a volver a cargarla). Para otro
    /// grabador: usuario y clave en Maestros, o un archivo propio con su NVR= (p. ej. t1.env, t3.env).
    /// </summary>
    public static CredencialesNvr De(OpcionesFuente fuente)
    {
        if (fuente.CredencialesMaestros is { } maestros)
            return maestros;
        var archivo = Leer(fuente.ArchivoCredenciales);
        if (!string.IsNullOrWhiteSpace(fuente.HostGrabador) && !MismoHost(archivo.Host, fuente.HostGrabador))
            throw new CredencialesDeOtroGrabadorException(
                $"El grabador de Maestros ({NormalizarHost(fuente.HostGrabador)}) no es el del archivo de credenciales " +
                $"{NombreArchivo(fuente.ArchivoCredenciales)}. Cargá usuario y clave del grabador en Maestros → Cámaras → " +
                "Grabadores, o usá un archivo de credenciales con su propio host.");
        return archivo;
    }

    /// <summary>Si dos hosts son el mismo grabador (sin esquema, puerto ni mayúsculas).</summary>
    public static bool MismoHost(string? a, string? b) =>
        string.Equals(NormalizarHost(a), NormalizarHost(b), StringComparison.Ordinal);

    private static string NombreArchivo(string? ruta) =>
        (ruta ?? string.Empty).Split('\\', '/').LastOrDefault() ?? string.Empty;

    /// <summary>Las mismas credenciales para otro host.</summary>
    public CredencialesNvr ConHost(string host) => new(NormalizarHost(host), Usuario, _clave);

    /// <summary>
    /// Sólo el host: sin http://, rtsp://, puerto ni ruta, en minúsculas ("http://172.16.9.68/" o "172.16.9.68:554" →
    /// "172.16.9.68"). El puerto RTSP va aparte (el del grabador de Maestros o el del appsettings).
    /// </summary>
    public static string NormalizarHost(string? host)
    {
        var texto = (host ?? string.Empty).Trim().ToLowerInvariant();
        var esquema = texto.IndexOf("://", StringComparison.Ordinal);
        if (esquema >= 0)
            texto = texto[(esquema + 3)..];
        var barra = texto.IndexOfAny(['/', '?', '#']);
        if (barra >= 0)
            texto = texto[..barra];
        var dosPuntos = texto.LastIndexOf(':');
        if (dosPuntos > 0 && texto.IndexOf(':') == dosPuntos && texto[(dosPuntos + 1)..].All(char.IsAsciiDigit))
            texto = texto[..dosPuntos];
        return texto;
    }

    internal static Dictionary<string, string> Parsear(IEnumerable<string> lineas)
    {
        var valores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cruda in lineas)
        {
            var linea = cruda.Trim();
            if (linea.Length == 0 || linea.StartsWith('#')) continue;
            var igual = linea.IndexOf('=');
            if (igual <= 0) continue;
            valores[linea[..igual].Trim()] = linea[(igual + 1)..].Trim().Trim('"', '\'');
        }
        return valores;
    }

    /// <summary>URL RTSP con usuario y clave (sólo para pasarle a ffmpeg; no loguearla).</summary>
    public string UrlRtsp(int puerto, string ruta) =>
        $"rtsp://{Uri.EscapeDataString(Usuario)}:{Uri.EscapeDataString(_clave)}@{Host}:{puerto}{ruta}";

    /// <summary>Reemplaza la clave (tal cual y escapada) por *** en un texto, p. ej. el stderr de ffmpeg.</summary>
    public string Ocultar(string? texto)
    {
        if (string.IsNullOrEmpty(texto)) return string.Empty;
        return texto.Replace(Uri.EscapeDataString(_clave), "***").Replace(_clave, "***");
    }

    /// <summary>
    /// Huella no reversible de usuario + clave para saber si cambiaron (y reiniciar la cámara): SHA-256 con una sal al
    /// azar de este proceso, cortada. No sirve para adivinar la clave y no se guarda en ningún lado.
    /// </summary>
    public string Version()
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(SalVersion + "\0" + Host + "\0" + Usuario + "\0" + _clave));
        return Convert.ToHexString(bytes, 0, 8);
    }

    private static readonly string SalVersion = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public override string ToString() => $"***@{Host}";
}

/// <summary>
/// El archivo .env de respaldo es de otro grabador (su NVR= no coincide con el host de Maestros). El mensaje no lleva la
/// clave ni rutas del servidor: se puede mostrar en Maestros y en la alerta SIN_CONFIGURACION.
/// </summary>
public sealed class CredencialesDeOtroGrabadorException(string mensaje) : InvalidOperationException(mensaje);
