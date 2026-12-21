namespace PSAG.Mantenimiento.Web.Models;

/// <summary>Cámara del maestro único (Maestros → Cámaras, T-798 etapa 4; configurable desde el script 46). Espejo del DTO de la API.</summary>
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
    public string? StreamGrabador { get; set; }
    public string? RutaRtsp { get; set; }
    public string? RutaEfectiva { get; set; }

    // Funciones
    public bool DetectaParadas { get; set; }
    public bool CreaDetenciones { get; set; }
    public int? UmbralDetencionSegundos { get; set; }
    public int UmbralSegundos { get; set; } = 300;
    public string UmbralTexto { get; set; } = "5 min";
    public bool Cuenta { get; set; }
    public string? Magnitud { get; set; }
    public string? MetodoDeteccion { get; set; }
    public int? CantidadCarriles { get; set; }
    public bool CuentaProduccionOficial { get; set; }
    public bool ControlaCalidad { get; set; }
    public int? ModeloCalidadId { get; set; }
    public string? ModeloCalidadNombre { get; set; }

    /// <summary>Compatibilidad: CONTEO si cuenta o detecta paradas; CALIDAD si no (lo calcula la API).</summary>
    public string Funcion { get; set; } = "CONTEO";

    /// <summary>Calibración de Maestros (null = la del appsettings del servicio).</summary>
    public CalibracionCamaraDto? Calibracion { get; set; }

    /// <summary>T-1143: aviso de la API sobre la calibración guardada (no impidió guardar), o null.</summary>
    public string? AvisoCalibracion { get; set; }

    /// <summary>T-1143 (punto 3): aviso de la API si cuenta con una combinación de método y magnitud no validada, o null.</summary>
    public string? AvisoMagnitud { get; set; }

    public bool Habilitada { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset? UltimoDatoRecibido { get; set; }
    public int? MinutosDesdeUltimoDato { get; set; }

    /// <summary>VERDE, AMARILLO, ROJO o SIN_DATOS (lo calcula la API).</summary>
    public string EstadoUltimoDato { get; set; } = string.Empty;

    /// <summary>La analiza el servicio de conteo (cuenta o detecta paradas): tiene método y calibración.</summary>
    public bool LaAnalizaElServicio => Cuenta || DetectaParadas;
}

/// <summary>
/// T-1143 (punto 3) · Combinación de método y magnitud (GET api/camaras/combinaciones): algoritmo que usa el servicio,
/// si está validada y, si no, el aviso y el motivo por el que no puede ser la producción oficial. Lo decide la API.
/// </summary>
public class CombinacionMagnitudDto
{
    public string MetodoDeteccion { get; set; } = string.Empty;
    public string Magnitud { get; set; } = string.Empty;
    public string Algoritmo { get; set; } = string.Empty;
    public bool Validada { get; set; }
    public string? Aviso { get; set; }
    public string? MotivoNoOficial { get; set; }
    public string? AvisoOficialExistente { get; set; }
}

/// <summary>
/// Calibración (zonas y umbrales). Misma forma que CalibracionCamara de la API y que una entrada de ConteoCamara:Camaras
/// del servicio. Todo opcional: vacío = el valor del servicio.
/// </summary>
public class CalibracionCamaraDto
{
    public CalibracionFuenteDto? Fuente { get; set; }
    public CalibracionAnalisisDto? Analisis { get; set; }
    public CalibracionPasosDto? Mangas { get; set; }
    public CalibracionCarrilesDto? Zonas { get; set; }
    public CalibracionVigilanciaDto? Vigilancia { get; set; }
}

public class CalibracionFuenteDto
{
    public int? Fps { get; set; }
    public int? AnchoDecodificado { get; set; }
    public int? AltoDecodificado { get; set; }
}

public class CalibracionAnalisisDto
{
    public int? SegundosVentana { get; set; }
    public double? FrecuenciaNominalHz { get; set; }
    public double? FraccionMinimaNominal { get; set; }
    public double? AmplitudMinima { get; set; }
    public int? VentanasParaConfirmar { get; set; }
    public int? VentanasParaConfirmarArranque { get; set; }
    public int? SegundosMinimosParada { get; set; }
}

public class CalibracionRectanguloDto
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Ancho { get; set; }
    public int Alto { get; set; }
}

public class CalibracionPasosDto
{
    public int? AnchoImagen { get; set; }
    public int? AltoImagen { get; set; }
    public CalibracionRectanguloDto? Mesa { get; set; }
    public CalibracionRectanguloDto? Rodillo { get; set; }
    public bool? UsarRodillo { get; set; }
    public double? UmbralPasoAlto { get; set; }
    public double? UmbralPasoBajo { get; set; }
    public double? SegundosMinimosEntrePasos { get; set; }
    public double? UmbralRodilloGira { get; set; }
    public double? FraccionRodilloQuieto { get; set; }
    public double? FraccionRodilloGiraParaMarcha { get; set; }
    public bool? DescontarMangasEnParada { get; set; }
    public string? DetectorParadas { get; set; }
    public double? SegundosSinMangasParaParada { get; set; }
    public int? MangasParaReanudar { get; set; }
    public double? SegundosRodilloQuietoParaParada { get; set; }
}

public class CalibracionCarrilesDto
{
    public int? AnchoImagen { get; set; }
    public int? AltoImagen { get; set; }
    public List<CalibracionCarrilDto>? Carriles { get; set; }
}

public class CalibracionCarrilDto
{
    public int Carril { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Lado { get; set; } = 32;
}

public class CalibracionVigilanciaDto
{
    public double? SegundosCongelado { get; set; }
    public int? SegundosSinVideoParaAlerta { get; set; }
}

/// <summary>
/// Grabador de cámaras (NVR IP o DVR analógico; credenciales desde el script 48, T-1150). La API nunca manda la clave:
/// sólo <see cref="TieneClave"/>. <see cref="Clave"/> y <see cref="BorrarClave"/> son del formulario (sólo escritura).
/// </summary>
public class GrabadorDto
{
    public const string PlantillaHikvision = "/Streaming/Channels/{canal}{stream}";

    public int GrabadorId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;

    /// <summary>NVR (cámaras IP) o DVR (analógicas).</summary>
    public string Tipo { get; set; } = "NVR";

    public string Host { get; set; } = string.Empty;
    public int PuertoRtsp { get; set; } = 554;

    /// <summary>Archivo de credenciales del servidor (respaldo), sin .env; vacío = ninguno.</summary>
    public string? Credencial { get; set; }

    public string? Usuario { get; set; }
    public bool TieneClave { get; set; }

    /// <summary>Sólo DVR: plantilla de la ruta RTSP ({canal}, {stream}, {subtipo}); vacía = la de Hikvision.</summary>
    public string? PlantillaRutaRtsp { get; set; }

    public string PlantillaEfectiva { get; set; } = PlantillaHikvision;
    public bool Activo { get; set; } = true;
    public int Camaras { get; set; }

    // ===== Sólo del formulario (nunca vienen de la API) =====

    /// <summary>Clave nueva; vacía = no se cambia.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Clave { get; set; }

    /// <summary>Borrar usuario y clave (vuelve al archivo de credenciales).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool BorrarClave { get; set; }

    public bool EsDvr => string.Equals(Tipo, "DVR", StringComparison.OrdinalIgnoreCase);

    public string TipoTexto => EsDvr ? "DVR analógico" : "NVR IP";

    /// <summary>De dónde salen las credenciales, para la tabla.</summary>
    public string TextoCredenciales =>
        TieneClave ? $"{Usuario} · clave cargada"
        : !string.IsNullOrWhiteSpace(Credencial) ? $"archivo {Credencial}.env (servidor)"
        : "sin credenciales";
}

/// <summary>Modelo de calidad (qué defecto detecta).</summary>
public class ModeloCalidadDto
{
    public int ModeloCalidadId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public string Estado { get; set; } = string.Empty;
}

/// <summary>Estado del clip de calibración de una cámara (script 47). Espejo del DTO de la API.</summary>
public class ClipCalibracionDto
{
    public int CamaraId { get; set; }

    /// <summary>SIN_PEDIDO, PEDIDO, LISTO o ERROR.</summary>
    public string Estado { get; set; } = "SIN_PEDIDO";

    public DateTimeOffset? FechaHoraPedido { get; set; }
    public DateTimeOffset? Desde { get; set; }
    public int Segundos { get; set; }
    public bool TieneClip { get; set; }
    public DateTimeOffset? FechaHoraClip { get; set; }
    public int? Bytes { get; set; }
    public int? AnchoOriginal { get; set; }
    public int? AltoOriginal { get; set; }
    public string? Error { get; set; }
}
/// <summary>Vista casi en vivo: la última foto (JPEG) o por qué no hay. Espejo del DTO de la API.</summary>
public class VistaEnVivoDto
{
    public byte[]? Foto { get; set; }
    public long? Version { get; set; }
    public DateTimeOffset? FechaFoto { get; set; }
    public string? Error { get; set; }
    public bool Vieja { get; set; }
}
