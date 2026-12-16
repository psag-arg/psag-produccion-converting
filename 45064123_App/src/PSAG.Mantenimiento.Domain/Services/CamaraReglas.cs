using System.Linq.Expressions;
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

    /// <summary>
    /// T-1143 (punto 4 / N5) · Cámara oficial de producción: Activo + Habilitada + Cuenta + CuentaProduccionOficial. Es la
    /// regla de qué magnitudes se muestran (indicadores, tablero, Presupuesto vs. real, Excel) y de qué cámaras graban la
    /// producción oficial de los tramos (antes no miraba Habilitada). Cuenta = 1 ya lo exige un CHECK de la base.
    /// </summary>
    public static readonly Expression<Func<Camara, bool>> EsOficialDeProduccionExpr =
        c => c.Activo && c.Habilitada && c.Cuenta && c.CuentaProduccionOficial;

    private static readonly Func<Camara, bool> EsOficialDeProduccionFn = EsOficialDeProduccionExpr.Compile();

    /// <summary>Ver <see cref="EsOficialDeProduccionExpr"/>.</summary>
    public static bool EsOficialDeProduccion(Camara c) => EsOficialDeProduccionFn(c);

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
        if (string.IsNullOrWhiteSpace(c.Nombre)) faltan.Add("nombre");   // sin código: se genera desde el nombre (T-1118)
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

    /// <summary>
    /// Ruta RTSP efectiva de una cámara (la propia, o la del canal y stream con la plantilla de su grabador), o null si
    /// no tiene conexión cargada. Usa <see cref="Camara.Grabador"/> si está cargado (sin él, la ruta Hikvision).
    /// </summary>
    public static string? RutaEfectiva(Camara c) => RutaEfectiva(c, c.StreamGrabador);

    /// <summary>Igual que <see cref="RutaEfectiva(Camara)"/> pero con otro stream (la vista en vivo usa el SECUNDARIO).</summary>
    public static string? RutaEfectiva(Camara c, string? stream) =>
        c.RutaRtsp ?? (c.NumeroCanalGrabador is { } canal ? RutaCanal(c.Grabador, canal, stream) : null);

    // ===================== Grabadores (script 46; credenciales, tipo y plantilla desde el 48, T-1150) =====================

    /// <summary>Plantilla de la ruta de un grabador Hikvision (NVR, y DVR por defecto).</summary>
    public const string PlantillaHikvision = "/Streaming/Channels/{canal}{stream}";

    /// <summary>
    /// Ruta del canal según el grabador: su plantilla (sólo DVR) o la de Hikvision. Marcadores: {canal}; {stream} =
    /// 01 (PRINCIPAL) o 02 (SECUNDARIO); {subtipo} = 0 o 1 (Dahua).
    /// </summary>
    public static string RutaCanal(Grabador? g, int canal, string? stream)
    {
        var plantilla = PlantillaEfectiva(g);
        var secundario = stream == StreamGrabador.Secundario;
        return plantilla
            .Replace("{canal}", canal.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{stream}", secundario ? "02" : "01", StringComparison.OrdinalIgnoreCase)
            .Replace("{subtipo}", secundario ? "1" : "0", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>La plantilla que se usa: la del grabador si es DVR y la tiene; si no, la de Hikvision.</summary>
    public static string PlantillaEfectiva(Grabador? g) =>
        g is { Tipo: TipoGrabador.Dvr, PlantillaRutaRtsp: { Length: > 0 } p } ? p : PlantillaHikvision;

    /// <summary>
    /// La plantilla de la ruta: empieza con "/", tiene {canal} y, con los marcadores reemplazados, es una ruta válida
    /// (sin usuario, clave ni host).
    /// </summary>
    public static string? MotivoPlantillaInvalida(string? plantilla)
    {
        if (plantilla == null) return null;
        if (plantilla.Length > Grabador.LargoPlantillaRutaRtsp)
            return $"La plantilla de la ruta RTSP admite hasta {Grabador.LargoPlantillaRutaRtsp} caracteres.";
        if (!plantilla.Contains("{canal}", StringComparison.OrdinalIgnoreCase))
            return "La plantilla de la ruta RTSP tiene que tener {canal} (ej.: /cam/realmonitor?channel={canal}&subtype=0).";
        var ejemplo = RutaCanal(new Grabador { Tipo = TipoGrabador.Dvr, PlantillaRutaRtsp = plantilla }, 1, null);
        if (ejemplo.Contains('{') || ejemplo.Contains('}'))
            return "La plantilla sólo admite los marcadores {canal}, {stream} y {subtipo}.";
        return MotivoRutaRtspInvalida(ejemplo) == null
            ? null
            : "La plantilla de la ruta RTSP es sólo la ruta, empieza con / (ej.: /Streaming/Channels/{canal}01). Sin usuario, clave ni host.";
    }

    /// <summary>
    /// Motivo por el que el grabador no se puede guardar (o null). Espera Codigo, Host, Tipo, Credencial y Usuario
    /// normalizados. Las credenciales: usuario y clave (en la base, cifrada) o el archivo .env del servidor (o los dos).
    /// </summary>
    public static string? MotivoGrabadorInvalido(Grabador g)
    {
        var faltan = new List<string>();
        if (string.IsNullOrWhiteSpace(g.Nombre)) faltan.Add("nombre");   // sin código: se genera desde el nombre (T-1118)
        if (string.IsNullOrWhiteSpace(g.Host)) faltan.Add("IP o nombre");
        if (faltan.Count > 0)
            return "Falta completar: " + string.Join(", ", faltan) + ".";
        if (g.Codigo.Length > Grabador.LargoCodigo || g.Codigo.Any(char.IsWhiteSpace))
            return $"El código admite hasta {Grabador.LargoCodigo} caracteres, sin espacios.";
        if (g.Nombre.Length > Grabador.LargoNombre)
            return $"El nombre admite hasta {Grabador.LargoNombre} caracteres.";
        if (!TipoGrabador.Todos.Contains(g.Tipo))
            return "El tipo de grabador tiene que ser NVR (cámaras IP) o DVR (cámaras analógicas).";
        if (g.Host.Length > Grabador.LargoHost || !RegexHost().IsMatch(g.Host))
            return "La IP o nombre del grabador es sólo el host (ej.: 172.16.9.67 o 172.16.9.67:554), sin usuario ni clave.";
        if (g.PuertoRtsp is < 1 or > 65535)
            return "El puerto RTSP va de 1 a 65535 (el normal es 554).";
        if (g.Credencial != null && (g.Credencial.Length > Grabador.LargoCredencial || !RegexCredencial().IsMatch(g.Credencial)))
            return "El archivo de credenciales es el nombre del .env del servidor, sin extensión: letras, números, - y _ (ej.: nvr).";
        if (g.Usuario != null && (g.Usuario.Length > Grabador.LargoUsuario || g.Usuario.Any(char.IsControl)))
            return $"El usuario admite hasta {Grabador.LargoUsuario} caracteres.";
        if ((g.Usuario == null) != (g.ClaveCifrada == null))
            return g.Usuario == null
                ? "Falta el usuario del grabador (va junto con la clave)."
                : "Falta la clave del grabador (va junto con el usuario).";
        if (g.Usuario == null && g.Credencial == null)
            return "Cargá el usuario y la clave del grabador (o, como respaldo, el archivo de credenciales del servidor).";
        if (g.Tipo != TipoGrabador.Dvr && g.PlantillaRutaRtsp != null)
            return "La plantilla de la ruta RTSP es sólo para un DVR (el NVR usa la de Hikvision).";
        return MotivoPlantillaInvalida(g.PlantillaRutaRtsp);
    }

    /// <summary>La clave en claro (antes de cifrarla): no vacía y hasta <see cref="Grabador.LargoClave"/> caracteres.</summary>
    public static string? MotivoClaveInvalida(string clave) =>
        clave.Length > Grabador.LargoClave ? $"La clave admite hasta {Grabador.LargoClave} caracteres."
        : clave.Any(char.IsControl) ? "La clave no puede tener saltos de línea ni caracteres de control."
        : null;

    /// <summary>Nombre del archivo de credenciales normalizado (minúsculas, sin espacios al borde; vacío = null).</summary>
    public static string? NormalizarCredencial(string? valor) =>
        string.IsNullOrWhiteSpace(valor) ? null : valor.Trim().ToLowerInvariant();

    /// <summary>Tipo normalizado (mayúsculas; vacío = NVR).</summary>
    public static string NormalizarTipo(string? valor) => Normalizar(valor) ?? TipoGrabador.Nvr;

    /// <summary>Host normalizado (sólo el host: sin protocolo, puerto ni ruta, minúsculas). Ver <see cref="SepararHost"/>.</summary>
    public static string NormalizarHost(string? valor) => SepararHost(valor).Host;

    /// <summary>
    /// Acepta lo que se copia de un navegador o de IT: "172.16.9.68", "http://172.16.9.68/", "172.16.9.68:554" o
    /// "rtsp://172.16.9.68:554". Devuelve el host (minúsculas) y el puerto si vino explícito sin protocolo o con rtsp://
    /// (el de un http://host:80 es el de la web del grabador, no el RTSP: se ignora). Lo que no es un host (usuario@,
    /// espacios) queda tal cual para que lo rechace la validación.
    /// </summary>
    public static (string Host, int? Puerto) SepararHost(string? valor)
    {
        var texto = (valor ?? string.Empty).Trim().ToLowerInvariant();
        var esquema = RegexEsquema().Match(texto);
        var tomaPuerto = !esquema.Success || esquema.Groups[1].Value == "rtsp";
        if (esquema.Success)
            texto = texto[esquema.Length..];
        var barra = texto.IndexOfAny(['/', '?', '#']);
        if (barra >= 0)
            texto = texto[..barra];
        int? puerto = null;
        var dosPuntos = texto.LastIndexOf(':');
        if (dosPuntos > 0 && texto.IndexOf(':') == dosPuntos
            && int.TryParse(texto[(dosPuntos + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var p))
        {
            texto = texto[..dosPuntos];
            if (tomaPuerto)
                puerto = p;
        }
        return (texto, puerto);
    }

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

    [GeneratedRegex(@"^([a-z][a-z0-9+.\-]*)://")]
    private static partial Regex RegexEsquema();
}
