using PSAG.Mantenimiento.Domain.Common;

namespace PSAG.Mantenimiento.Domain.Entities;

/// <summary>
/// Cámara (el dispositivo) — T-798 etapa 4, diseño 2.4. Maestro único: tiene línea, equipo, conexión y calibración,
/// y está habilitada o no. Borrado lógico con <see cref="CatalogoBase.Activo"/>.
/// <para>
/// Cámaras configurables (script 46): una cámara puede tener hasta tres funciones a la vez, cada una con su tilde:
/// <list type="bullet">
/// <item><see cref="DetectaParadas"/> (y opcionalmente <see cref="CreaDetenciones"/>): detecta que el equipo paró.</item>
/// <item><see cref="Cuenta"/>: cuenta una <see cref="Magnitud"/> (mangas, bolsones, paquetes...).</item>
/// <item><see cref="ControlaCalidad"/>: detecta defectos con un <see cref="ModeloCalidad"/> (opcional: sin modelo, el
/// detector es externo y manda por un punto de control de calidad).</item>
/// </list>
/// La conexión (grabador, canal, stream) y la calibración (zonas y umbrales) también se cargan acá: el servicio
/// PSAG_ConteoCamara no necesita un appsettings por cámara.
/// </para>
/// <para>
/// <see cref="Habilitada"/> es la única fuente de verdad para el servicio PSAG_ConteoCamara: pide
/// <c>GET api/camaras/configuracion</c> y corre las habilitadas que detectan paradas o cuentan.
/// </para>
/// </summary>
[CodigoCatalogo("una cámara", SinEspacios = true)]
public class Camara : CatalogoBase, ICatalogoConCodigo
{
    public const int LargoCodigo = 30;
    public const int LargoNombre = 100;
    public const int LargoRutaRtsp = 200;

    /// <summary>Máximo de la calibración guardada (JSON). Una calibración real ocupa menos de 2 KB.</summary>
    public const int LargoCalibracion = 8000;

    public int CamaraId { get; set; }

    /// <summary>Clave con el servicio. Única, en mayúsculas, sin significado (la línea va por FK).</summary>
    public string Codigo { get; set; } = string.Empty;

    public string Nombre { get; set; } = string.Empty;
    public int LineaId { get; set; }

    /// <summary>Equipo (cuerpo) que ve. De referencia: la detención automática no lo copia (lo declara el operador).</summary>
    public int? EquipoId { get; set; }

    // ===================== Conexión =====================

    /// <summary>Grabador (NVR o DVR) por el que se lee la cámara. Null = el del archivo de credenciales del servicio (como hasta el script 46).</summary>
    public int? GrabadorId { get; set; }

    /// <summary>Canal del grabador (8, 9, 10): /Streaming/Channels/{canal}01 (o la plantilla del grabador, script 48).</summary>
    public int? NumeroCanalGrabador { get; set; }

    /// <summary>PRINCIPAL (alta resolución, {canal}01) o SECUNDARIO ({canal}02). Null = PRINCIPAL.</summary>
    public string? StreamGrabador { get; set; }

    /// <summary>
    /// Ruta RTSP propia (p. ej. una cámara IP que no va por el grabador). Si está, manda sobre canal y stream. Sólo la
    /// ruta (empieza con "/"): nunca usuario, clave ni host.
    /// </summary>
    public string? RutaRtsp { get; set; }

    // ===================== Funciones =====================

    /// <summary>Detecta paradas del equipo que mira.</summary>
    public bool DetectaParadas { get; set; }

    /// <summary>Da de alta detenciones automáticas (pendientes de declaración) cuando una parada llega al umbral. Requiere <see cref="DetectaParadas"/>.</summary>
    public bool CreaDetenciones { get; set; }

    /// <summary>
    /// Umbral de detención en segundos (30 a 14400). Null = el por defecto (5 min). Lo resuelve
    /// <c>DetencionCamaraReglas.UmbralSegundos</c>.
    /// </summary>
    public int? UmbralDetencionSegundos { get; set; }

    /// <summary>Cuenta producción (la <see cref="Magnitud"/>).</summary>
    public bool Cuenta { get; set; }

    /// <summary>MANGAS, ROLLOS, PAQUETES, BOLSONES o PALLETS. Obligatoria si <see cref="Cuenta"/>; nula si no.</summary>
    public string? Magnitud { get; set; }

    /// <summary>
    /// Cómo analiza el video el servicio: CARRILES (brillo por carril, cámara 09) o PASOS (pasos por una zona, cámaras
    /// 10 y 8). Obligatorio si cuenta o detecta paradas.
    /// </summary>
    public string? MetodoDeteccion { get; set; }

    /// <summary>4 en la 09, 1 en la 10 y la 8.</summary>
    public byte? CantidadCarriles { get; set; }

    /// <summary>
    /// La cámara que alimenta el real de su magnitud en la línea. Una por línea y magnitud (índice único filtrado).
    /// Requiere <see cref="Cuenta"/>.
    /// </summary>
    public bool CuentaProduccionOficial { get; set; }

    /// <summary>Controla calidad (defectos).</summary>
    public bool ControlaCalidad { get; set; }

    /// <summary>Qué defecto busca (catálogo CAM_ModelosCalidad). Sólo con <see cref="ControlaCalidad"/>.</summary>
    public int? ModeloCalidadId { get; set; }

    // ===================== Calibración =====================

    /// <summary>
    /// Calibración del análisis (zonas y umbrales) en JSON, con la forma de una entrada de ConteoCamara:Camaras del
    /// servicio (Fuente, Analisis, Mangas, Zonas, Vigilancia) y sólo las claves permitidas
    /// (<c>CalibracionCamaraReglas</c>). Null = la calibración local del servicio (appsettings), como hasta el script 46.
    /// </summary>
    public string? CalibracionJson { get; set; }

    // ===================== Estado =====================

    /// <summary>El servicio la corre. Única fuente de verdad.</summary>
    public bool Habilitada { get; set; }

    /// <summary>Hora del último lote recibido (se actualiza en cada ingesta).</summary>
    public DateTimeOffset? UltimoDatoRecibido { get; set; }

    /// <summary>Cuenta producción (antes: Funcion = CONTEO).</summary>
    public bool EsConteo => Cuenta;

    /// <summary>El servicio PSAG_ConteoCamara analiza su video (cuenta o detecta paradas) y le acepta minutos y paradas.</summary>
    public bool LaAnalizaElServicio => Cuenta || DetectaParadas;

    // Navegación
    public virtual Linea Linea { get; set; } = null!;
    public virtual Equipo? Equipo { get; set; }
    public virtual Grabador? Grabador { get; set; }
    public virtual ModeloCalidad? ModeloCalidad { get; set; }
}

/// <summary>
/// Grabador de cámaras: CAM_Grabadores (script 46; credenciales y tipo desde el script 48, T-1150).
/// <para>
/// Credenciales: <see cref="Usuario"/> y <see cref="ClaveCifrada"/> (cifrada con ASP.NET Core Data Protection en la API;
/// la clave en claro nunca se guarda ni vuelve a la Web). La API se la pasa descifrada sólo al servicio de conteo por el
/// endpoint interno de configuración (clave de ingesta). Sin usuario y clave en la base, el servicio usa el archivo
/// <c>{CarpetaCredenciales}\{Credencial}.env</c> del servidor (como hasta el 48). En los dos casos manda <see cref="Host"/>.
/// </para>
/// </summary>
[CodigoCatalogo("un grabador", SinEspacios = true)]
public class Grabador : CatalogoBase, ICatalogoConCodigo
{
    public const int LargoCodigo = 30;
    public const int LargoNombre = 100;
    public const int LargoHost = 100;
    public const int LargoCredencial = 40;
    public const int LargoTipo = 10;
    public const int LargoUsuario = 100;
    public const int LargoClave = 128;
    public const int LargoPlantillaRutaRtsp = 200;

    public int GrabadorId { get; set; }

    /// <summary>Único, en mayúsculas (ej.: NVR-PLANTA).</summary>
    public string Codigo { get; set; } = string.Empty;

    public string Nombre { get; set; } = string.Empty;

    /// <summary>NVR (IP, Hikvision) o DVR (analógico). Ver <see cref="Enums.TipoGrabador"/>.</summary>
    public string Tipo { get; set; } = Enums.TipoGrabador.Nvr;

    /// <summary>IP o nombre (ej.: 172.16.9.67). Sin protocolo, usuario ni puerto (el puerto va en <see cref="PuertoRtsp"/>).</summary>
    public string Host { get; set; } = string.Empty;

    public int PuertoRtsp { get; set; } = 554;

    /// <summary>
    /// Respaldo: nombre del archivo de credenciales en el servidor, sin extensión (ej.: nvr → nvr.env). Letras, números,
    /// - y _. Null = sin archivo (usa <see cref="Usuario"/> y <see cref="ClaveCifrada"/>).
    /// </summary>
    public string? Credencial { get; set; }

    /// <summary>Usuario del grabador (null = usa el archivo <see cref="Credencial"/>).</summary>
    public string? Usuario { get; set; }

    /// <summary>Clave cifrada con Data Protection (nunca en claro). Va junto con <see cref="Usuario"/>.</summary>
    public string? ClaveCifrada { get; set; }

    /// <summary>
    /// Sólo DVR: ruta RTSP con marcadores {canal}, {stream} (01/02) y {subtipo} (0/1). Null = la de Hikvision
    /// (/Streaming/Channels/{canal}01). La ruta propia de la cámara manda sobre ésta.
    /// </summary>
    public string? PlantillaRutaRtsp { get; set; }

    /// <summary>Tiene usuario y clave cargados en la base.</summary>
    public bool TieneCredencialesEnBase => Usuario != null && ClaveCifrada != null;
}

/// <summary>
/// Modelo de calidad (qué defecto detecta una cámara): CAM_ModelosCalidad (script 46). Cada modelo nuevo lo agrega el
/// desarrollo por script cuando está hecho; en Maestros → Cámaras aparece en la lista desplegable.
/// </summary>
public class ModeloCalidad : CatalogoBase
{
    public int ModeloCalidadId { get; set; }

    /// <summary>Único (ej.: FALTANTE_PAQUETE_BOLSON).</summary>
    public string Codigo { get; set; } = string.Empty;

    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }

    /// <summary>EN_DESARROLLO o DISPONIBLE (<see cref="Enums.EstadoModeloCalidad"/>).</summary>
    public string Estado { get; set; } = Enums.EstadoModeloCalidad.EnDesarrollo;
}
