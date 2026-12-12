using PSAG.Mantenimiento.Domain.Common;

namespace PSAG.Mantenimiento.Domain.Entities;

/// <summary>
/// Tipo de falla (primer nivel del árbol de clasificación).
/// Ejemplo: Mecánica, Eléctrica, Operativa, Calidad.
/// </summary>
[CodigoCatalogo("un tipo de falla")]
public class TipoFalla : CatalogoBase, ICatalogoConCodigo
{
    public int TipoFallaId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }

    /// <summary>
    /// Indica si se requiere descripción adicional al seleccionar este tipo (ej: "Otro").
    /// </summary>
    public bool RequiereDescripcion { get; set; }

    /// <summary>
    /// Color de presentación en formato #RRGGBB. Si es nulo, se usa el mapa de colores por defecto.
    /// </summary>
    public string? Color { get; set; }

    /// <summary>
    /// T-798: si las detenciones de este tipo suman en indisponibilidad y eficiencia (no programadas).
    /// En 0 (por ejemplo, paradas programadas) se registran igual pero no suman. Por defecto, sí.
    /// </summary>
    public bool CuentaParaIndicadores { get; set; } = true;

    // Navegación
    public virtual ICollection<Detencion> Detenciones { get; set; } = new List<Detencion>();
    public virtual ICollection<DetalleFalla> DetallesFalla { get; set; } = new List<DetalleFalla>();
}
