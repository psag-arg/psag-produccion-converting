namespace PSAG.Mantenimiento.Web.Models;

public class LineaDto
{
    public int LineaId { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; }

    /// <summary>T-1253 · "Detenciones: mirar solo el rodillo" (la API pone desde cuándo al tildar).</summary>
    public bool DetencionSoloRodillo { get; set; }

    /// <summary>T-1253 · Desde cuándo rige el tilde (hora de planta). Sólo lectura: lo pone la API.</summary>
    public DateTimeOffset? DetencionSoloRodilloDesde { get; set; }

    /// <summary>T-1253 · Aviso de la API si la cámara de la línea no puede ver el rodillo (no bloquea).</summary>
    public string? AvisoSoloRodillo { get; set; }

    /// <summary>T-1251 ajuste · Velocidad máxima de la máquina (m/min); vacío = 700.</summary>
    public decimal? VelocidadMaximaMetrosMinuto { get; set; }
}

public class EquipoDto
{
    public int EquipoId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int LineaId { get; set; }
    public string? LineaNombre { get; set; }
    public int Orden { get; set; }
    public bool Critico { get; set; }
    public bool Activo { get; set; }
}

public class TipoFallaDto
{
    public int TipoFallaId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }
    public string? Color { get; set; }
    public bool Activo { get; set; }

    /// <summary>T-798: las detenciones de este tipo suman en indisponibilidad y eficiencia (por defecto, sí).</summary>
    public bool CuentaParaIndicadores { get; set; } = true;
}

public class DetalleFallaDto
{
    public int DetalleFallaId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int? TipoFallaId { get; set; }
    public string? TipoFallaNombre { get; set; }
    public int? EquipoId { get; set; }
    public string? EquipoNombre { get; set; }
    public int Orden { get; set; }
    public bool RequiereDescripcion { get; set; }
    public bool Activo { get; set; }
}

public class TurnoDto
{
    public int TurnoId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public TimeSpan HoraInicio { get; set; }
    public TimeSpan HoraFin { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; }
    public int DuracionMinutos { get; set; }

    /// <summary>Turno automático: minutos después del fin en que el operario todavía declara lo suyo (0–240).</summary>
    public int ToleranciaCierreOperadorMinutos { get; set; } = 30;
}

public class MaquinistaDto
{
    public int UsuarioLineaId { get; set; }
    public string UsuarioId { get; set; } = string.Empty;
    public string NombreUsuario { get; set; } = string.Empty;
    public string EmailUsuario { get; set; } = string.Empty;
    public int LineaId { get; set; }
    public string LineaNombre { get; set; } = string.Empty;
    public DateTimeOffset FechaAsignacion { get; set; }
}

public class ReglaAnalisisDto
{
    public int ReglaAnalisisId { get; set; }
    public int? LineaId { get; set; }
    public string? LineaNombre { get; set; }
    public int TipoFallaId { get; set; }
    public string TipoFallaNombre { get; set; } = string.Empty;
    public int? EquipoId { get; set; }
    public string? EquipoNombre { get; set; }
    public int MinutosMinimos { get; set; }
    public string? ResponsableRol { get; set; }
    public string? ResponsableUsuarioId { get; set; }
    public string? ResponsableUsuarioNombre { get; set; }
    public bool Activo { get; set; }
}

public class DiaProgramadoDto
{
    public DateOnly Fecha { get; set; }
    public decimal Horas { get; set; }
    public string Origen { get; set; } = "ESTANDAR";
    public string? Turnos { get; set; }
    public string? Motivo { get; set; }
    public int? TiempoProgramadoDiaId { get; set; }
}
