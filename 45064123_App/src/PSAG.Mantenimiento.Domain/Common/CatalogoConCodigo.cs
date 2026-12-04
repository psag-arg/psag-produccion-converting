namespace PSAG.Mantenimiento.Domain.Common;

/// <summary>
/// T-1118: catálogo con <c>Codigo</c> único (UNIQUE sin filtro en la base). Si el alta llega sin código, al guardar se
/// genera desde el <c>Nombre</c> (<see cref="Services.GeneradorCodigoCatalogo"/>); en la edición, un código vacío conserva el
/// que tenía. Lo resuelve el contexto de EF en <c>SaveChanges</c> para todos los caminos de alta (controllers y servicios).
/// </summary>
public interface ICatalogoConCodigo
{
    string Codigo { get; set; }
    string Nombre { get; set; }
}

/// <summary>
/// Cómo se nombra el catálogo en los mensajes ("Ya existe {Descripcion} con el código X") y si su código admite espacios
/// (calidad y cámaras no: el generado usa guiones).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CodigoCatalogoAttribute(string descripcion) : Attribute
{
    /// <summary>Con artículo indefinido: "una línea", "un equipo".</summary>
    public string Descripcion { get; } = descripcion;

    public bool SinEspacios { get; init; }
}

/// <summary>Código explícito que ya usa otro registro del mismo catálogo (la API responde 409).</summary>
public sealed class CodigoDuplicadoException(string descripcion, string codigo, Exception? inner = null)
    : Exceptions.DomainException("CODIGO_DUPLICADO", $"Ya existe {descripcion} con el código {codigo}.", inner!)
{
    public string Codigo { get; } = codigo;
}
