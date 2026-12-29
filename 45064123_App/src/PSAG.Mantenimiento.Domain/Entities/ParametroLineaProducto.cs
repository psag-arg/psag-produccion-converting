namespace PSAG.Mantenimiento.Domain.Entities;

/// <summary>
/// Parametrización línea-producto (tabla PRD_ParametrosLineaProducto, ex LineasProductos) = PRESUPUESTO.
/// Por vigencia: el vigente para una fecha es el de mayor <see cref="VigenteDesde"/> menor o igual a esa fecha
/// (ver <see cref="Services.ParametroLineaProductoVigencia"/>). <see cref="Habilitado"/> dice si el producto
/// se puede producir en la línea (lo usa Control de Proceso para listar productos).
/// </summary>
public class ParametroLineaProducto
{
    public const int MinutosTurnoReferenciaPorDefecto = 480;

    public int ParametroLineaProductoId { get; set; }
    public int LineaId { get; set; }
    public int ProductoMaestroId { get; set; }
    public DateOnly VigenteDesde { get; set; }
    public bool Habilitado { get; set; } = true;

    /// <summary>Objetivo de mangas por turno. Null = sin objetivo.</summary>
    public int? MangasObjetivoTurno { get; set; }

    /// <summary>Objetivo de bolsones por turno. Null = no se mide (sin datos).</summary>
    public int? BolsonesObjetivoTurno { get; set; }

    public int MinutosTurnoReferencia { get; set; } = MinutosTurnoReferenciaPorDefecto;

    /// <summary>
    /// T-1217 (script 49): mínimo entre mangas para este producto en esta línea, en segundos (0,1 a 60). Null o 0 = la
    /// cámara usa el suyo (calibración). Si está cargado, la cámara de mangas de la línea lo usa mientras el producto
    /// corre (<see cref="Services.MinimoEntreMangasReglas"/>). Sin snapshot en el tramo: rige el valor vigente.
    /// </summary>
    public decimal? SegundosMinimosEntreMangas { get; set; }

    // Navegación
    public virtual Linea Linea { get; set; } = null!;
    public virtual ProductoMaestro ProductoMaestro { get; set; } = null!;
}
