using PSAG.Mantenimiento.Domain.Common;

namespace PSAG.Mantenimiento.Domain.Entities;

/// <summary>
/// Representa una línea de producción en el área de Converting.
/// En planta la llaman "la máquina" (ej: "la Futura 2", "la Tango 1").
/// </summary>
[CodigoCatalogo("una línea")]
public class Linea : CatalogoBase, ICatalogoConCodigo
{
    public int LineaId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }

    /// <summary>
    /// T-1253 · "Detenciones: mirar solo el rodillo" (Maestros → Líneas). Null = NO (PARADA y SIN_MANGAS cuentan igual). Con
    /// fecha = SÍ desde ese instante (UTC, el de tildar): desde ahí una parada de cámara con el rodillo girando (SIN_MANGAS) no
    /// es detención ni microcorte. Lo resuelve <see cref="Services.DetencionSoloRodilloReglas"/>.
    /// </summary>
    public DateTimeOffset? DetencionSoloRodilloDesde { get; set; }

    /// <summary>
    /// T-1251 ajuste · Velocidad máxima de la máquina (m/min, Maestros → Líneas). El gráfico de velocidad no muestra nada por encima
    /// (tope por punto y eje). Null = 700 m/min (<see cref="Services.VelocidadVisibleReglas.VelocidadMaximaPorDefecto"/>).
    /// </summary>
    public decimal? VelocidadMaximaMetrosMinuto { get; set; }

    // Navegación
    public virtual ICollection<Equipo> Equipos { get; set; } = new List<Equipo>();
    public virtual ICollection<Detencion> Detenciones { get; set; } = new List<Detencion>();
    public virtual ICollection<OperadorLinea> OperadoresLinea { get; set; } = new List<OperadorLinea>();

    // Navegación - Eje 2: Variables de proceso
    public virtual ICollection<ParametroLineaProducto> ParametrosLineaProducto { get; set; } = new List<ParametroLineaProducto>();
    public virtual ICollection<GrupoParametro> GruposParametros { get; set; } = new List<GrupoParametro>();
    public virtual ICollection<EstandarParametro> Estandares { get; set; } = new List<EstandarParametro>();
    public virtual ICollection<RegistroProceso> RegistrosProceso { get; set; } = new List<RegistroProceso>();
}
