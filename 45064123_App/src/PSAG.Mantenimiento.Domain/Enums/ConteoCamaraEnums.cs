namespace PSAG.Mantenimiento.Domain.Enums;

/// <summary>
/// Estado de un carril en un minuto, según la cámara (T-610). Es el estado con más segundos en el minuto.
/// </summary>
public enum EstadoCarrilCamara
{
    /// <summary>Pasan rollos a la frecuencia de corte.</summary>
    MARCHA = 1,
    /// <summary>No pasa nada por el carril.</summary>
    PARADA = 2,
    /// <summary>Movimiento irregular: rollos pegados o avance a los tirones.</summary>
    ACUMULACION = 3,
    /// <summary>No hubo video (corte del NVR, servicio detenido).</summary>
    SIN_SENAL = 4
}

/// <summary>
/// Tipo de parada detectada por la cámara (T-610).
/// </summary>
public enum TipoParadaCamara
{
    /// <summary>En algún momento quedaron quietos todos los carriles: paró la cortadora.</summary>
    PARADA = 1,
    /// <summary>Nunca pararon todos: uno o más carriles quietos o irregulares mientras otros seguían.</summary>
    ACUMULACION = 2,
    /// <summary>
    /// Cámara de la rebobinadora (T-610, cámara 10): el rodillo siguió girando pero no pasó ninguna manga por la
    /// mesa (manga trabada o máquina vacía). Cuenta como parada; el empalme no llega acá porque siguen pasando mangas.
    /// </summary>
    SIN_MANGAS = 3
}

/// <summary>
/// Cruce de una parada de cámara con las detenciones cargadas (se calcula al consultar, no se guarda:
/// las detenciones se cargan después de la parada).
/// </summary>
public enum CruceDetencionCamara
{
    /// <summary>Hay una detención de la misma línea con horario que se superpone.</summary>
    CON_DETENCION = 1,
    /// <summary>Hay una detención de la misma línea, día y turno pero sin horario: puede ser esta.</summary>
    POSIBLE = 2,
    /// <summary>No hay ninguna detención que la explique: el supervisor la tiene que revisar.</summary>
    SIN_DETENCION = 3
}

/// <summary>
/// Alerta de la cámara (T-610): no hay imagen confiable. Mientras dura, el servicio no detecta paradas
/// (no crea detenciones falsas); queda registrada para que se vea en la app.
/// </summary>
public enum TipoAlertaCamara
{
    /// <summary>La imagen quedó congelada: el reloj de la cámara no avanza o el cuadro es idéntico.</summary>
    CONGELADA = 1,
    /// <summary>No llega video del grabador (pérdida de conexión).</summary>
    SIN_VIDEO = 2,
    /// <summary>
    /// T-798 etapa 4: hay un turno ABIERTO de la línea y la cámara que cuenta la producción oficial no manda minutos
    /// hace más de N minutos. "Sin datos" no es producción cero. La abre el job de la API y se cierra al llegar un minuto.
    /// </summary>
    SIN_DATOS = 3,
    /// <summary>T-798 etapa 4: la cámara está habilitada en Maestros pero el servicio no tiene su calibración local.</summary>
    SIN_CONFIGURACION = 4
}

/// <summary>
/// Función "vieja" de la cámara (CAM_Camaras.Funcion hasta el script 46). Desde el script 46 la cámara tiene tres
/// tildes (DetectaParadas, Cuenta, ControlaCalidad); este valor sólo se sigue mandando en la configuración del servicio
/// para que un servicio de antes del script 46 siga andando: CONTEO = la analiza el servicio.
/// </summary>
public static class FuncionCamara
{
    /// <summary>La analiza el servicio PSAG_ConteoCamara (cuenta o detecta paradas).</summary>
    public const string Conteo = "CONTEO";

    /// <summary>Sólo calidad (o nada): el servicio de conteo no la corre.</summary>
    public const string Calidad = "CALIDAD";

    public static readonly IReadOnlyList<string> Todas = [Conteo, Calidad];
}

/// <summary>Stream del grabador Hikvision (CAM_Camaras.StreamGrabador): /Streaming/Channels/{canal}01 o {canal}02.</summary>
public static class StreamGrabador
{
    public const string Principal = "PRINCIPAL";
    public const string Secundario = "SECUNDARIO";

    public static readonly IReadOnlyList<string> Todos = [Principal, Secundario];

    /// <summary>Ruta RTSP del canal en un grabador Hikvision.</summary>
    public static string Ruta(int canal, string? stream) =>
        $"/Streaming/Channels/{canal}{(stream == Secundario ? "02" : "01")}";
}

/// <summary>Tipo de grabador (CAM_Grabadores.Tipo, script 48, T-1150).</summary>
public static class TipoGrabador
{
    /// <summary>NVR de cámaras IP (Hikvision): /Streaming/Channels/{canal}01.</summary>
    public const string Nvr = "NVR";

    /// <summary>DVR de cámaras analógicas: por defecto la ruta Hikvision; editable con la plantilla del grabador.</summary>
    public const string Dvr = "DVR";

    public static readonly IReadOnlyList<string> Todos = [Nvr, Dvr];
}

/// <summary>Estado del clip de calibración (CAM_ClipsCalibracion.Estado, script 47).</summary>
public static class EstadoClipCalibracion
{
    /// <summary>Pedido desde la Web; lo tiene que bajar el servicio de conteo.</summary>
    public const string Pedido = "PEDIDO";

    /// <summary>El clip está en disco y se puede ver.</summary>
    public const string Listo = "LISTO";

    /// <summary>El servicio no lo pudo bajar (o no respondió a tiempo).</summary>
    public const string Error = "ERROR";

    public static readonly IReadOnlyList<string> Todos = [Pedido, Listo, Error];
}

/// <summary>Estado de un modelo de calidad (CAM_ModelosCalidad.Estado).</summary>
public static class EstadoModeloCalidad
{
    /// <summary>Se puede asignar a una cámara para juntar imágenes y probar; todavía no genera defectos confiables.</summary>
    public const string EnDesarrollo = "EN_DESARROLLO";

    /// <summary>Probado: sus defectos cuentan.</summary>
    public const string Disponible = "DISPONIBLE";

    public static readonly IReadOnlyList<string> Todos = [EnDesarrollo, Disponible];
}

/// <summary>Cómo detecta la cámara de conteo (CAM_Camaras.MetodoDeteccion). Se guarda como texto (CHECK).</summary>
public static class MetodoDeteccionCamara
{
    /// <summary>Brillo de cada carril a la salida de la cortadora (cámara 09).</summary>
    public const string Carriles = "CARRILES";

    /// <summary>Pasos por una zona: mangas en la mesa de la rebobinadora (10) o bolsones (8).</summary>
    public const string Pasos = "PASOS";

    public static readonly IReadOnlyList<string> Todos = [Carriles, Pasos];
}
