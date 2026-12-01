using System.Text.RegularExpressions;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// Reglas del maestro de cámaras (CAM_Camaras, T-798 etapa 4, diseño 2.4; funciones combinables, conexión y
/// calibración desde el script 46). Funciones puras: las usan el ABM de Maestros → Cámaras y los tests. Los CHECK de la
/// tabla dicen lo mismo (la base no deja pasar lo que esto rechaza).
/// </summary>
public static partial class CamaraReglas
{
    public const int CarrilesMaximo = 16;
    public const int CanalMaximo = 999;

    /// <summary>Minutos sin datos de la cámara oficial, con el turno abierto, para abrir la alerta SIN_DATOS (config).</summary>
    public const int MinutosSinDatosPorDefecto = 5;

    /// <summary>Último dato recibido: verde hasta 5 min, amarillo hasta 30 min, rojo después (o nunca).</summary>
    public const int MinutosUltimoDatoVerde = 5;
    public const int MinutosUltimoDatoAmarillo = 30;

    /// <summary>Normaliza un texto de catálogo (mayúsculas, sin espacios al borde; vacío = null).</summary>
    public static string? Normalizar(string? valor) =>
        string.IsNullOrWhiteSpace(valor) ? null : valor.Trim().ToUpperInvariant();

    /// <summary>
    /// Motivo por el que la cámara no se puede guardar (o null). Valida los datos propios; la unicidad del código, la
    /// línea, el equipo, el grabador, el modelo y la cámara oficial única por línea y magnitud las valida el servicio
    /// contra la base. Espera <see cref="Camara.Magnitud"/>, <see cref="Camara.MetodoDeteccion"/> y
    /// <see cref="Camara.StreamGrabador"/> ya normalizados.
    /// </summary>
    public static string? MotivoInvalida(Camara c)
    {
        var faltan = new List<string>();
        if (c.LineaId <= 0) faltan.Add("línea");
        if (string.IsNullOrWhiteSpace(c.Codigo)) faltan.Add("código");
        if (string.IsNullOrWhiteSpace(c.Nombre)) faltan.Add("nombre");
        if (faltan.Count > 0)
            return "Falta completar: " + string.Join(", ", faltan) + ".";

        if (c.Codigo.Length > Camara.LargoCodigo)
            return $"El código admite hasta {Camara.LargoCodigo} caracteres.";
        if (c.Codigo.Any(char.IsWhiteSpace))
            return "El código no puede tener espacios (ej.: T2-CAM10).";
        if (c.Nombre.Length > Camara.LargoNombre)
            return $"El nombre admite hasta {Camara.LargoNombre} caracteres.";

        // Conexión
        if (c.NumeroCanalGrabador is < 1 or > CanalMaximo)
            return $"El canal del grabador tiene que estar entre 1 y {CanalMaximo}.";
        if (c.StreamGrabador != null && !StreamGrabador.Todos.Contains(c.StreamGrabador))
            return "El stream tiene que ser PRINCIPAL o SECUNDARIO.";
        if (MotivoRutaRtspInvalida(c.RutaRtsp) is { } motivoRuta)
            return motivoRuta;

        // Valores de catálogo
        if (c.Magnitud != null && !MagnitudProduccion.Todas.Contains(c.Magnitud))
            return "La magnitud tiene que ser MANGAS, ROLLOS, PAQUETES, BOLSONES o PALLETS.";
        if (c.MetodoDeteccion != null && !MetodoDeteccionCamara.Todos.Contains(c.MetodoDeteccion))
            return "El método de detección tiene que ser CARRILES o PASOS.";
        if (c.CantidadCarriles is < 1 or > CarrilesMaximo)
            return $"La cantidad de carriles tiene que estar entre 1 y {CarrilesMaximo}.";
        if (DetencionCamaraReglas.MotivoUmbralInvalido(c.UmbralDetencionSegundos) is { } motivoUmbral)
            return motivoUmbral;

        // Funciones
        if (c.CreaDetenciones && !c.DetectaParadas)
            return "Para crear detenciones la cámara tiene que detectar paradas.";
        if (c.Cuenta && c.Magnitud == null)
            return "Una cámara que cuenta tiene que decir qué cuenta (magnitud: mangas, rollos, paquetes, bolsones o pallets).";
        if (!c.Cuenta && (c.Magnitud != null || c.CuentaProduccionOficial))
            return "Qué cuenta y la producción oficial son sólo para una cámara que cuenta.";
        if (c.LaAnalizaElServicio && c.MetodoDeteccion == null)
            return "Para contar o detectar paradas la cámara tiene que tener método de detección (CARRILES o PASOS).";
        if (!c.LaAnalizaElServicio && (c.MetodoDeteccion != null || c.CantidadCarriles != null || c.CalibracionJson != null))
            return "El método, los carriles y la calibración son sólo para una cámara que cuenta o detecta paradas.";
        if (!c.DetectaParadas && c.UmbralDetencionSegundos != null)
            return "El umbral de detención es sólo para una cámara que detecta paradas.";
        if (!c.ControlaCalidad && c.ModeloCalidadId != null)
            return "El modelo de calidad es sólo para una cámara que controla calidad.";
        if (c.Habilitada && !c.LaAnalizaElServicio && !c.ControlaCalidad)
            return "Para habilitarla, la cámara tiene que tener al menos una función (paradas, conteo o calidad).";

        // Calibración
        var (calibracion, errorCalibracion) = CalibracionCamaraReglas.Leer(c.CalibracionJson);
        if (errorCalibracion != null)
            return errorCalibracion;
        return CalibracionCamaraReglas.MotivoInvalida(calibracion, c.MetodoDeteccion, c.CantidadCarriles);
    }

    /// <summary>
    /// La ruta RTSP propia es sólo la ruta: empieza con "/", sin espacios, sin "@", sin "://" y sin "..". Así no se
    /// pueden cargar usuario, clave ni otro host (las credenciales van en el servidor, nunca en la base).
    /// </summary>
    public static string? MotivoRutaRtspInvalida(string? ruta)
    {
        if (ruta == null) return null;
        if (ruta.Length > Camara.LargoRutaRtsp)
            return $"La ruta RTSP admite hasta {Camara.LargoRutaRtsp} caracteres.";
        if (!RegexRuta().IsMatch(ruta) || ruta.Contains("..") || ruta.Contains("//"))
            return "La ruta RTSP es sólo la ruta, empieza con / (ej.: /Streaming/Channels/1001). Sin usuario, clave ni host.";
        return null;
    }

    /// <summary>Ruta RTSP efectiva de una cámara (la propia, o la del canal y stream), o null si no tiene conexión cargada.</summary>
    public static string? RutaEfectiva(Camara c) =>
        c.RutaRtsp ?? (c.NumeroCanalGrabador is { } canal ? StreamGrabador.Ruta(canal, c.StreamGrabador) : null);

    /// <summary>Motivo por el que el grabador no se puede guardar (o null). Espera Codigo y Credencial normalizados.</summary>
    public static string? MotivoGrabadorInvalido(Grabador g)
    {
        var faltan = new List<string>();
        if (string.IsNullOrWhiteSpace(g.Codigo)) faltan.Add("código");
        if (string.IsNullOrWhiteSpace(g.Nombre)) faltan.Add("nombre");
        if (string.IsNullOrWhiteSpace(g.Host)) faltan.Add("IP o nombre");
        if (string.IsNullOrWhiteSpace(g.Credencial)) faltan.Add("credencial");
        if (faltan.Count > 0)
            return "Falta completar: " + string.Join(", ", faltan) + ".";
        if (g.Codigo.Length > Grabador.LargoCodigo || g.Codigo.Any(char.IsWhiteSpace))
            return $"El código admite hasta {Grabador.LargoCodigo} caracteres, sin espacios.";
        if (g.Nombre.Length > Grabador.LargoNombre)
            return $"El nombre admite hasta {Grabador.LargoNombre} caracteres.";
        if (g.Host.Length > Grabador.LargoHost || !RegexHost().IsMatch(g.Host))
            return "La IP o nombre del grabador es sólo el host (ej.: 172.16.9.67), sin http://, usuario ni puerto.";
        if (g.PuertoRtsp is < 1 or > 65535)
            return "El puerto RTSP va de 1 a 65535 (el normal es 554).";
        if (g.Credencial.Length > Grabador.LargoCredencial || !RegexCredencial().IsMatch(g.Credencial))
            return "La credencial es el nombre del archivo .env del servidor, sin extensión: letras, números, - y _ (ej.: nvr).";
        return null;
    }

    /// <summary>Nombre de la credencial normalizado (minúsculas, sin espacios al borde).</summary>
    public static string NormalizarCredencial(string? valor) => (valor ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Host normalizado (sin espacios al borde, minúsculas).</summary>
    public static string NormalizarHost(string? valor) => (valor ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Estado del último dato para Maestros → Cámaras: VERDE, AMARILLO, ROJO (o SIN_DATOS si nunca mandó).</summary>
    public static string EstadoUltimoDato(DateTimeOffset? ultimo, DateTimeOffset ahora)
    {
        if (ultimo is not { } u)
            return "SIN_DATOS";
        var minutos = (ahora - u).TotalMinutes;
        return minutos <= MinutosUltimoDatoVerde ? "VERDE" : minutos <= MinutosUltimoDatoAmarillo ? "AMARILLO" : "ROJO";
    }

    [GeneratedRegex(@"^/[A-Za-z0-9/_\-\.\?=&]*$")]
    private static partial Regex RegexRuta();

    /// <summary>IPv4 o nombre DNS (letras, números, guiones y puntos).</summary>
    [GeneratedRegex(@"^[a-z0-9]([a-z0-9\-]{0,62})(\.[a-z0-9]([a-z0-9\-]{0,62}))*$")]
    private static partial Regex RegexHost();

    [GeneratedRegex(@"^[a-z0-9_\-]{1,40}$")]
    private static partial Regex RegexCredencial();
}
