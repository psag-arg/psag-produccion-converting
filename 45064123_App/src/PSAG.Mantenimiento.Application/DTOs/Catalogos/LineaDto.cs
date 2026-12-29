namespace PSAG.Mantenimiento.Application.DTOs.Catalogos;

public class LineaDto
{
    public int LineaId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; }

    /// <summary>T-1253 · "Detenciones: mirar solo el rodillo" tildado (ver <see cref="DetencionSoloRodilloDesde"/>).</summary>
    public bool DetencionSoloRodillo { get; set; }

    /// <summary>T-1253 · Desde cuándo rige el tilde (las paradas anteriores se ven como antes). Null = no tildado.</summary>
    public DateTimeOffset? DetencionSoloRodilloDesde { get; set; }

    /// <summary>T-1253 · Aviso (no bloquea) si la línea tiene el tilde y su cámara no puede ver el rodillo. Null si no hay nada que avisar.</summary>
    public string? AvisoSoloRodillo { get; set; }

    /// <summary>T-1251 ajuste · Velocidad máxima de la máquina (m/min). Null = 700 por defecto.</summary>
    public decimal? VelocidadMaximaMetrosMinuto { get; set; }
}

public class CrearLineaRequest
{
    /// <summary>Opcional (T-1118): vacío o sin mandar, la API lo genera desde el nombre.</summary>
    public string? Codigo { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }

    /// <summary>T-1253 · Tilde "Detenciones: mirar solo el rodillo". Sin mandar (null) o false: no.</summary>
    public bool? DetencionSoloRodillo { get; set; }

    /// <summary>T-1251 ajuste · Velocidad máxima de la máquina (m/min, 100 a 2000). Vacío = 700 por defecto.</summary>
    public decimal? VelocidadMaximaMetrosMinuto { get; set; }
}

public class ActualizarLineaRequest
{
    /// <summary>Opcional (T-1118): vacío o sin mandar, se conserva el código que tiene.</summary>
    public string? Codigo { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; }

    /// <summary>
    /// T-1253 · Tilde "Detenciones: mirar solo el rodillo": true lo tilda (rige desde ahora; si ya estaba, conserva su fecha), false lo
    /// destilda. Null (sin mandar) no lo cambia.
    /// </summary>
    public bool? DetencionSoloRodillo { get; set; }

    /// <summary>T-1251 ajuste · Velocidad máxima de la máquina (m/min, 100 a 2000). Vacío = 700 por defecto.</summary>
    public decimal? VelocidadMaximaMetrosMinuto { get; set; }
}
