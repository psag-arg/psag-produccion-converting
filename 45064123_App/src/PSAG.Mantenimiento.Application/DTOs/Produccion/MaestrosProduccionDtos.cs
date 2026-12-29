namespace PSAG.Mantenimiento.Application.DTOs.Produccion;

// T-798 etapa 6 · Maestros de producción: productos maestro con sus SKU (bolsón / pallet) y la parametrización
// línea + producto (presupuesto, por vigencia). Sólo el administrador los modifica; nada se borra.

public class ProductoMaestroDto
{
    public int ProductoMaestroId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; }
    public string? TipoProducto { get; set; }
    public decimal? MetrosPorManga { get; set; }
    public int? RollosPorManga { get; set; }
    public int? RollosPorPaquete { get; set; }

    /// <summary>SKU del maestro (también los inactivos; la pantalla los filtra).</summary>
    public List<ProductoSkuDto> Skus { get; set; } = [];
}

public class GuardarProductoMaestroRequest
{
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
    public string? TipoProducto { get; set; }
    public decimal? MetrosPorManga { get; set; }
    public int? RollosPorManga { get; set; }
    public int? RollosPorPaquete { get; set; }
    public bool Activo { get; set; } = true;
}

public class ProductoSkuDto
{
    public int ProductoSkuId { get; set; }
    public int ProductoMaestroId { get; set; }
    public string CodigoSku { get; set; } = string.Empty;
    public string? Descripcion { get; set; }

    /// <summary>BOLSON o PALLET.</summary>
    public string TipoSku { get; set; } = string.Empty;
    public int? PaquetesPorBolson { get; set; }
    public int? SkuContenidoId { get; set; }
    public string? SkuContenidoCodigo { get; set; }
    public int? BolsonesPorPallet { get; set; }
    public bool Activo { get; set; }
}

public class GuardarProductoSkuRequest
{
    public int ProductoMaestroId { get; set; }
    public string CodigoSku { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public string TipoSku { get; set; } = string.Empty;
    public int? PaquetesPorBolson { get; set; }
    public int? SkuContenidoId { get; set; }
    public int? BolsonesPorPallet { get; set; }
    public bool Activo { get; set; } = true;
}

/// <summary>Estado de una fila de la parametrización respecto de hoy.</summary>
public static class EstadoVigenciaParametro
{
    /// <summary>Es la que rige hoy para su línea y producto.</summary>
    public const string Vigente = "VIGENTE";
    /// <summary>Empieza después de hoy.</summary>
    public const string Futura = "FUTURA";
    /// <summary>La reemplazó otra más nueva.</summary>
    public const string Reemplazada = "REEMPLAZADA";
}

public class ParametroLineaProductoDto
{
    public int ParametroLineaProductoId { get; set; }
    public int LineaId { get; set; }
    public string LineaNombre { get; set; } = string.Empty;
    public int ProductoMaestroId { get; set; }
    public string ProductoCodigo { get; set; } = string.Empty;
    public string ProductoNombre { get; set; } = string.Empty;
    public bool ProductoActivo { get; set; }
    public DateOnly VigenteDesde { get; set; }
    public bool Habilitado { get; set; }
    public int? MangasObjetivoTurno { get; set; }
    public int? BolsonesObjetivoTurno { get; set; }
    public int MinutosTurnoReferencia { get; set; }

    /// <summary>T-1216: metros por manga del producto (maestro, hoy); null si no se conoce.</summary>
    public decimal? MetrosPorManga { get; set; }

    /// <summary>
    /// T-1216: velocidad de marcha esperada (m/min, 1 decimal) = mangas por turno × metros por manga ÷ minutos del turno
    /// (<c>VelocidadEsperadaReglas</c>). Calculada, no se guarda; null si falta un dato (ver <see cref="VelocidadEsperadaFalta"/>).
    /// </summary>
    public decimal? VelocidadEsperada { get; set; }

    /// <summary>T-1216: "11.200 mangas × 30 m ÷ 480 min = 700 m/min".</summary>
    public string? VelocidadEsperadaCuenta { get; set; }

    /// <summary>T-1216: qué falta ("objetivo de mangas", "metros por manga"...); null si está completa.</summary>
    public string? VelocidadEsperadaFalta { get; set; }

    /// <summary>
    /// T-1217: mínimo entre mangas de este producto en esta línea (s). Null o 0 = la cámara usa el suyo. Si está cargado, la
    /// cámara de mangas de la línea lo usa mientras corre el producto (<c>MinimoEntreMangasReglas</c>).
    /// </summary>
    public decimal? SegundosMinimosEntreMangas { get; set; }

    /// <summary>VIGENTE, FUTURA o REEMPLAZADA (ver <see cref="EstadoVigenciaParametro"/>).</summary>
    public string EstadoVigencia { get; set; } = string.Empty;
}

/// <summary>
/// T-1217: mínimo entre mangas de la cámara de mangas de una línea (la oficial de MANGAS o, si no hay, la primera de pasos
/// que cuenta mangas), para la ayuda de Maestros → Parámetros línea + producto ("vacío o 0 = usa el de la cámara: X s").
/// </summary>
public class MinimoCamaraLineaDto
{
    public int LineaId { get; set; }
    public string CamaraCodigo { get; set; } = string.Empty;
    public string CamaraNombre { get; set; } = string.Empty;
    public bool Oficial { get; set; }

    /// <summary>Segundos de la calibración de Maestros → Cámaras; null = no está en Maestros (manda el appsettings del servicio).</summary>
    public double? SegundosCalibracion { get; set; }

    /// <summary>El que usa la cámara sin producto: el de Maestros o, si no está, el default del servicio (2,0 s).</summary>
    public double Segundos { get; set; }
}

public class GuardarParametroLineaProductoRequest
{
    public int LineaId { get; set; }
    public int ProductoMaestroId { get; set; }
    public DateOnly VigenteDesde { get; set; }
    public bool Habilitado { get; set; } = true;
    public int? MangasObjetivoTurno { get; set; }
    public int? BolsonesObjetivoTurno { get; set; }
    public int MinutosTurnoReferencia { get; set; } = 480;

    /// <summary>T-1217: opcional. Vacío o 0 = usa el de la cámara; si no, de 0,1 a 60 s.</summary>
    public decimal? SegundosMinimosEntreMangas { get; set; }
}
