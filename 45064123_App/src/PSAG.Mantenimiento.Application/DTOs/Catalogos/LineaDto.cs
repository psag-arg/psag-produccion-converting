namespace PSAG.Mantenimiento.Application.DTOs.Catalogos;

public class LineaDto
{
    public int LineaId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; }
}

public class CrearLineaRequest
{
    /// <summary>Opcional (T-1118): vacío o sin mandar, la API lo genera desde el nombre.</summary>
    public string? Codigo { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
}

public class ActualizarLineaRequest
{
    /// <summary>Opcional (T-1118): vacío o sin mandar, se conserva el código que tiene.</summary>
    public string? Codigo { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; }
}
