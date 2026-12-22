using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.DTOs.Camaras;

/// <summary>Cámara del maestro único (Maestros → Cámaras, T-798 etapa 4; configurable desde el script 46).</summary>
public class CamaraDto
{
    public int CamaraId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public int LineaId { get; set; }
    public string LineaNombre { get; set; } = string.Empty;
    public int? EquipoId { get; set; }
    public string? EquipoNombre { get; set; }

    // Conexión
    public int? GrabadorId { get; set; }
    public string? GrabadorNombre { get; set; }
    public int? NumeroCanalGrabador { get; set; }

    /// <summary>PRINCIPAL o SECUNDARIO (null = PRINCIPAL).</summary>
    public string? StreamGrabador { get; set; }

    /// <summary>Ruta RTSP propia (manda sobre canal y stream).</summary>
    public string? RutaRtsp { get; set; }

    /// <summary>Ruta que usa el servicio (la propia o la del canal), o null si no tiene conexión cargada.</summary>
    public string? RutaEfectiva { get; set; }

    // Funciones
    public bool DetectaParadas { get; set; }
    public bool CreaDetenciones { get; set; }

    /// <summary>Umbral cargado (null = por defecto, 5 min).</summary>
    public int? UmbralDetencionSegundos { get; set; }

    /// <summary>Umbral efectivo en segundos y legible ("5 min", "45 s").</summary>
    public int UmbralSegundos { get; set; }
    public string UmbralTexto { get; set; } = string.Empty;

    public bool Cuenta { get; set; }

    /// <summary>MANGAS, ROLLOS, PAQUETES, BOLSONES o PALLETS (sólo si cuenta).</summary>
    public string? Magnitud { get; set; }

    /// <summary>CARRILES o PASOS (si cuenta o detecta paradas).</summary>
    public string? MetodoDeteccion { get; set; }

    public int? CantidadCarriles { get; set; }
    public bool CuentaProduccionOficial { get; set; }

    public bool ControlaCalidad { get; set; }
    public int? ModeloCalidadId { get; set; }
    public string? ModeloCalidadNombre { get; set; }

    /// <summary>
    /// Compatibilidad (antes del script 46 era una columna): CONTEO si cuenta o detecta paradas (la analiza el
    /// servicio de conteo), CALIDAD si no.
    /// </summary>
    public string Funcion { get; set; } = string.Empty;

    /// <summary>Calibración cargada en Maestros (null = la usa la del appsettings del servicio).</summary>
    public CalibracionCamara? Calibracion { get; set; }

    /// <summary>T-1143: aviso de la calibración que no impide guardar (p. ej. paradas por pasos sin rodillo), o null.</summary>
    public string? AvisoCalibracion { get; set; }

    /// <summary>
    /// T-1143 (punto 3): si cuenta con una combinación de método y magnitud no validada contra un conteo manual, el aviso
    /// (si ya es la producción oficial, que se conserva pero hay que validarla); null si está validada o no cuenta.
    /// </summary>
    public string? AvisoMagnitud { get; set; }

    public bool Habilitada { get; set; }
    public bool Activo { get; set; }

    /// <summary>Hora del último lote recibido (hora de planta), o null si nunca mandó.</summary>
    public DateTimeOffset? UltimoDatoRecibido { get; set; }

    /// <summary>Minutos desde el último dato (al consultar), o null.</summary>
    public int? MinutosDesdeUltimoDato { get; set; }

    /// <summary>VERDE (≤ 5 min), AMARILLO (≤ 30 min), ROJO o SIN_DATOS (nunca mandó).</summary>
    public string EstadoUltimoDato { get; set; } = string.Empty;
}

/// <summary>
/// T-1143 (punto 3) · Configuración del maestro de cámaras (appsettings de la API → sección Camaras).
/// </summary>
public class CamarasOpciones
{
    public const string Seccion = "Camaras";

    /// <summary>
    /// Combinaciones "MÉTODO:MAGNITUD" validadas contra un conteo manual que se suman a las validadas con video
    /// (PASOS:MANGAS y CARRILES:ROLLOS, que están siempre). Ej.: "PASOS:BOLSONES" cuando se valide la cámara 8.
    /// Sólo con una combinación validada la cámara puede ser la producción oficial.
    /// </summary>
    public List<string> CombinacionesValidadas { get; set; } = [];
}

/// <summary>
/// T-1143 (punto 3) · Una combinación de método y magnitud para Maestros → Cámaras (GET api/camaras/combinaciones):
/// qué algoritmo usa el servicio, si está validada y, si no, el aviso y por qué no puede ser la producción oficial.
/// </summary>
public class CombinacionMagnitudDto
{
    public string MetodoDeteccion { get; set; } = string.Empty;
    public string Magnitud { get; set; } = string.Empty;

    /// <summary>"mangas" (pulsos en una zona) o "carriles" (brillo por carril).</summary>
    public string Algoritmo { get; set; } = string.Empty;

    public bool Validada { get; set; }

    /// <summary>Aviso para mostrar bajo el selector (null si está validada).</summary>
    public string? Aviso { get; set; }

    /// <summary>Por qué no se puede marcar como producción oficial (null si se puede).</summary>
    public string? MotivoNoOficial { get; set; }

    /// <summary>Aviso para una cámara que YA era oficial con esta combinación (se conserva); null si está validada.</summary>
    public string? AvisoOficialExistente { get; set; }
}

/// <summary>Alta y edición de una cámara.</summary>
public class GuardarCamaraRequest
{
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public int LineaId { get; set; }
    public int? EquipoId { get; set; }

    public int? GrabadorId { get; set; }
    public int? NumeroCanalGrabador { get; set; }
    public string? StreamGrabador { get; set; }
    public string? RutaRtsp { get; set; }

    public bool DetectaParadas { get; set; }
    public bool CreaDetenciones { get; set; }

    /// <summary>30 a 14400 segundos; vacío = 5 min.</summary>
    public int? UmbralDetencionSegundos { get; set; }

    /// <summary>Cuenta producción. Null = lo dice <see cref="Funcion"/> (clientes de antes del script 46).</summary>
    public bool? Cuenta { get; set; }

    public string? Magnitud { get; set; }
    public string? MetodoDeteccion { get; set; }
    public int? CantidadCarriles { get; set; }
    public bool CuentaProduccionOficial { get; set; }

    /// <summary>Controla calidad. Null = lo dice <see cref="Funcion"/> (clientes de antes del script 46).</summary>
    public bool? ControlaCalidad { get; set; }

    public int? ModeloCalidadId { get; set; }

    /// <summary>Compatibilidad: CONTEO o CALIDAD, sólo si no vienen <see cref="Cuenta"/> ni <see cref="ControlaCalidad"/>.</summary>
    public string? Funcion { get; set; }

    /// <summary>
    /// Zonas y umbrales. Vacía = la del appsettings del servicio. Null = se conserva la guardada, salvo que
    /// <see cref="ReemplazarCalibracion"/> sea true (entonces se borra y vuelve a la del servicio).
    /// </summary>
    public CalibracionCamara? Calibracion { get; set; }

    /// <summary>True: <see cref="Calibracion"/> reemplaza a la guardada aunque venga null (la manda la pantalla de Maestros).</summary>
    public bool ReemplazarCalibracion { get; set; }

    public bool Habilitada { get; set; }
    public bool Activo { get; set; } = true;
}

/// <summary>
/// Lo que pide el servicio PSAG_ConteoCamara (GET api/camaras/configuracion, con la clave de ingesta): cada cámara
/// habilitada y activa. El servicio corre las que cuentan o detectan paradas (<see cref="Funcion"/> = CONTEO).
/// </summary>
public class CamaraConfiguracionDto
{
    /// <summary>T-1218: id de la cámara. Si la renombran, el servicio la reconoce (mueve sus lotes pendientes al código nuevo).</summary>
    public int CamaraId { get; set; }

    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public int LineaId { get; set; }
    public string LineaNombre { get; set; } = string.Empty;

    /// <summary>Canal del grabador (si el appsettings del servicio no trae ruta ni canal, usa éste).</summary>
    public int? Canal { get; set; }

    /// <summary>CONTEO si la analiza el servicio (cuenta o detecta paradas); CALIDAD si no. Lo entiende un servicio de antes del script 46.</summary>
    public string Funcion { get; set; } = string.Empty;

    public bool Cuenta { get; set; }
    public string? Magnitud { get; set; }
    public string? MetodoDeteccion { get; set; }
    public int? CantidadCarriles { get; set; }
    public bool DetectaParadas { get; set; }
    public bool CreaDetenciones { get; set; }

    /// <summary>Umbral efectivo de detención, en segundos.</summary>
    public int UmbralDetencionSegundos { get; set; }

    /// <summary>Grabador cargado en Maestros (null = el del archivo de credenciales del servicio).</summary>
    public GrabadorConexionDto? Grabador { get; set; }

    /// <summary>Ruta RTSP efectiva (la propia o la del canal y stream), o null.</summary>
    public string? RutaRtsp { get; set; }

    /// <summary>Calibración de Maestros en JSON (forma de ConteoCamara:Camaras), o null = la local del servicio.</summary>
    public string? CalibracionJson { get; set; }

    /// <summary>
    /// T-1217: mínimo entre mangas del producto que corre ahora en la línea (parámetro línea + producto vigente del tramo
    /// vigente del turno ABIERTO), en segundos. Null = la cámara usa el suyo (sin turno, sin producto, sin valor o 0, o la
    /// cámara no es de pasos de MANGAS). El servicio lo aplica EN CALIENTE: no reinicia la cámara.
    /// </summary>
    public double? SegundosMinimosEntreMangasProducto { get; set; }

    /// <summary>T-1217: PRODUCTO (pisa el de la cámara) o CAMARA; null si la cámara no toma el del producto (no es pasos de MANGAS).</summary>
    public string? OrigenMinimoEntreMangas { get; set; }

    /// <summary>T-1217: producto que corre en la línea (para el log del servicio); null sin turno abierto o sin producto.</summary>
    public string? ProductoMinimoEntreMangas { get; set; }
}

/// <summary>
/// T-1217 · Sólo el mínimo entre mangas por cámara (GET api/camaras/configuracion/minimos-mangas): el servicio lo pide más
/// seguido que la configuración completa (Api:SegundosRefrescoMinimoEntreMangas, 60 s) sin descifrar claves ni armar todo.
/// Sólo las cámaras habilitadas de pasos que cuentan MANGAS.
/// </summary>
public class MinimoEntreMangasCamaraDto
{
    public string Codigo { get; set; } = string.Empty;

    /// <summary>Segundos del producto; null = usa el de la cámara.</summary>
    public double? SegundosProducto { get; set; }

    /// <summary>PRODUCTO o CAMARA.</summary>
    public string Origen { get; set; } = string.Empty;

    /// <summary>Producto que corre (null sin turno abierto o sin producto).</summary>
    public string? Producto { get; set; }
}

/// <summary>
/// Conexión del grabador para el servicio de conteo (sólo por los endpoints internos de api/camaras/configuracion, con la
/// clave de ingesta): host, puerto, tipo y credenciales. Con usuario y clave en la base van <see cref="Usuario"/> y
/// <see cref="Clave"/> (descifrada); si no, el servicio usa el archivo <see cref="Credencial"/>.env (respaldo, script 46).
/// </summary>
public class GrabadorConexionDto
{
    public string Codigo { get; set; } = string.Empty;
    public string Tipo { get; set; } = TipoGrabador.Nvr;
    public string Host { get; set; } = string.Empty;
    public int PuertoRtsp { get; set; }

    /// <summary>Archivo de credenciales del servidor (sin extensión), o null.</summary>
    public string? Credencial { get; set; }

    /// <summary>Usuario de la base (null = usar el archivo <see cref="Credencial"/>).</summary>
    public string? Usuario { get; set; }

    /// <summary>Clave descifrada (sólo para el servicio). Nunca se loguea.</summary>
    public string? Clave { get; set; }

    /// <summary>
    /// La API no pudo descifrar la clave (llaves de Data Protection cambiadas o sin acceso): el servicio no conecta esta
    /// cámara ni usa el .env en su lugar, y alerta con este motivo.
    /// </summary>
    public string? ErrorCredenciales { get; set; }

    public override string ToString() => $"{Codigo} ({Host}:{PuertoRtsp})";
}

/// <summary>Grabador (Maestros → Cámaras → Grabadores, script 46; tipo y credenciales desde el 48). Nunca trae la clave.</summary>
public class GrabadorDto
{
    public int GrabadorId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;

    /// <summary>NVR (cámaras IP) o DVR (analógicas).</summary>
    public string Tipo { get; set; } = TipoGrabador.Nvr;

    public string Host { get; set; } = string.Empty;
    public int PuertoRtsp { get; set; }

    /// <summary>Archivo de credenciales del servidor (respaldo), o null.</summary>
    public string? Credencial { get; set; }

    public string? Usuario { get; set; }

    /// <summary>Tiene clave cargada (la clave nunca sale de la API salvo al servicio de conteo).</summary>
    public bool TieneClave { get; set; }

    /// <summary>Sólo DVR: plantilla de la ruta RTSP (null = la de Hikvision).</summary>
    public string? PlantillaRutaRtsp { get; set; }

    /// <summary>La plantilla que se usa (la propia o la de Hikvision), para mostrar.</summary>
    public string PlantillaEfectiva { get; set; } = string.Empty;

    public bool Activo { get; set; }

    /// <summary>Cámaras activas que lo usan.</summary>
    public int Camaras { get; set; }
}

/// <summary>
/// Alta y edición de un grabador. La clave es de sólo escritura: vacía = no se cambia; <see cref="BorrarClave"/> = se
/// borran usuario y clave (el servicio vuelve al archivo de credenciales).
/// </summary>
public class GuardarGrabadorRequest
{
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;

    /// <summary>NVR o DVR (vacío = NVR).</summary>
    public string? Tipo { get; set; }

    /// <summary>IP o nombre; acepta "http://172.16.9.68", "172.16.9.68" o "172.16.9.68:554" (el puerto pasa a <see cref="PuertoRtsp"/>).</summary>
    public string Host { get; set; } = string.Empty;

    public int PuertoRtsp { get; set; } = 554;

    /// <summary>Archivo de credenciales del servidor (respaldo); vacío = ninguno.</summary>
    public string? Credencial { get; set; }

    public string? Usuario { get; set; }

    /// <summary>Clave nueva. Vacía o null = se conserva la guardada.</summary>
    public string? Clave { get; set; }

    /// <summary>True: se borran usuario y clave.</summary>
    public bool BorrarClave { get; set; }

    /// <summary>Sólo DVR: plantilla de la ruta con {canal} (y {stream} o {subtipo}). Vacía = la de Hikvision.</summary>
    public string? PlantillaRutaRtsp { get; set; }

    public bool Activo { get; set; } = true;

    /// <summary>Nunca muestra la clave (por si alguien loguea el pedido entero).</summary>
    public override string ToString() => $"{Codigo} {Nombre} ({Host}:{PuertoRtsp}, {Tipo})";
}

/// <summary>Modelo de calidad (lista desplegable de Maestros → Cámaras).</summary>
public class ModeloCalidadDto
{
    public int ModeloCalidadId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }

    /// <summary>EN_DESARROLLO o DISPONIBLE.</summary>
    public string Estado { get; set; } = string.Empty;
}
