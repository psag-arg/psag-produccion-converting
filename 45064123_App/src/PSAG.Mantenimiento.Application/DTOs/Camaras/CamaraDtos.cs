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

    public bool Habilitada { get; set; }
    public bool Activo { get; set; }

    /// <summary>Hora del último lote recibido (hora de planta), o null si nunca mandó.</summary>
    public DateTimeOffset? UltimoDatoRecibido { get; set; }

    /// <summary>Minutos desde el último dato (al consultar), o null.</summary>
    public int? MinutosDesdeUltimoDato { get; set; }

    /// <summary>VERDE (≤ 5 min), AMARILLO (≤ 30 min), ROJO o SIN_DATOS (nunca mandó).</summary>
    public string EstadoUltimoDato { get; set; } = string.Empty;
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
}

/// <summary>Conexión del grabador para el servicio: host, puerto y nombre del archivo de credenciales (sin la clave).</summary>
public class GrabadorConexionDto
{
    public string Codigo { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int PuertoRtsp { get; set; }
    public string Credencial { get; set; } = string.Empty;
}

/// <summary>Grabador (Maestros → Cámaras → Grabadores, script 46).</summary>
public class GrabadorDto
{
    public int GrabadorId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int PuertoRtsp { get; set; }
    public string Credencial { get; set; } = string.Empty;
    public bool Activo { get; set; }

    /// <summary>Cámaras activas que lo usan.</summary>
    public int Camaras { get; set; }
}

public class GuardarGrabadorRequest
{
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int PuertoRtsp { get; set; } = 554;
    public string Credencial { get; set; } = string.Empty;
    public bool Activo { get; set; } = true;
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
