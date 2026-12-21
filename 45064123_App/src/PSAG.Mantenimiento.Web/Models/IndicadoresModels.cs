namespace PSAG.Mantenimiento.Web.Models;

// T-798 etapa 5 · Indicadores (api/indicadores): espejo de los DTO de la API. Los números los calcula la API.

public class ComparacionProduccionDto
{
    public string Magnitud { get; set; } = string.Empty;

    /// <summary>Objetivo del %: a la hora (turno abierto) o del turno (cerrado).</summary>
    public decimal? Objetivo { get; set; }

    /// <summary>T-805 · Objetivo del turno completo (la misma regla en todas las pantallas).</summary>
    public decimal? ObjetivoTurno { get; set; }
    public decimal? Real { get; set; }
    public decimal? Porcentaje { get; set; }

    /// <summary>OK, SIN_OBJETIVO o SIN_DATOS.</summary>
    public string Estado { get; set; } = string.Empty;
    public bool Provisorio { get; set; }
    public int TramosSinDatos { get; set; }
    public int TramosSinObjetivo { get; set; }

    /// <summary>T-1143 (punto 4): ninguna línea de la fila tiene cámara oficial de esta magnitud (eficiencia sin cámara de mangas).</summary>
    public bool SinCamaraOficial { get; set; }

    /// <summary>T-1143 (P4): todos los turnos de la fila son sin producto (real = cámara, sin objetivo, no oficial).</summary>
    public bool SinProducto { get; set; }

    /// <summary>T-1143 (P4): parte del real que viene de turnos sin producto (cámara, no oficial); null si no hay.</summary>
    public decimal? RealSinProducto { get; set; }
}

public class FilaPresupuestoRealDto
{
    public string Clave { get; set; } = string.Empty;
    public string Etiqueta { get; set; } = string.Empty;
    public long? TurnoProduccionId { get; set; }
    public int? LineaId { get; set; }
    public string? LineaNombre { get; set; }
    public DateOnly? FechaProduccion { get; set; }
    public string? TurnoCodigo { get; set; }
    public string? TurnoNombre { get; set; }
    public int? ProductoMaestroId { get; set; }
    public string? ProductoNombre { get; set; }
    public int Turnos { get; set; }
    public bool IncluyeAbiertos { get; set; }
    public int? MinutosProgramados { get; set; }
    public int? MinutosParadaQueCuentan { get; set; }
    public decimal? Indisponibilidad { get; set; }

    /// <summary>T-1143 (punto 4 / N5): producción por magnitud (las de las cámaras oficiales de las líneas de la fila).</summary>
    public List<ComparacionProduccionDto> Produccion { get; set; } = [];
    public ComparacionProduccionDto Eficiencia { get; set; } = new();
    public decimal? VelocidadMetrosMinuto { get; set; }

    // T-803 · Microcortes (null = la línea no tiene cámara de conteo)
    public int? Microcortes { get; set; }
    public int? SegundosMicrocortes { get; set; }
    public int? MinutosMicrocortes { get; set; }
    public decimal? PorcentajeMicrocortes { get; set; }
}

public class PresupuestoRealDto
{
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public int? LineaId { get; set; }
    public int? ProductoMaestroId { get; set; }
    public string Agrupar { get; set; } = "turno";
    public DateTimeOffset CalculadoEn { get; set; }

    /// <summary>T-1143 (punto 4 / N5): las magnitudes (columnas) de todas las filas, en orden.</summary>
    public List<string> Magnitudes { get; set; } = [];
    public List<FilaPresupuestoRealDto> Filas { get; set; } = [];
    public FilaPresupuestoRealDto Total { get; set; } = new();
}

// ===================== Detalle del turno (GET api/indicadores/turno/{id}, T-798 etapa 6) =====================

public class ProduccionTurnoDto
{
    public long ProduccionTurnoId { get; set; }
    public long TurnoProduccionProductoId { get; set; }
    public string Magnitud { get; set; } = string.Empty;
    public decimal? CantidadCamara { get; set; }
    public int? MinutosConDatos { get; set; }
    public decimal? CantidadOficial { get; set; }

    /// <summary>CAMARA, CAMARA_CORREGIDA o MANUAL.</summary>
    public string Origen { get; set; } = string.Empty;

    /// <summary>PENDIENTE, VALIDADA o SIN_DATOS.</summary>
    public string EstadoValidacion { get; set; } = string.Empty;
    public string? ValidadoPorUsuarioId { get; set; }
    public DateTimeOffset? FechaHoraValidacion { get; set; }
    public string RegistradoPorUsuarioId { get; set; } = string.Empty;
    public DateTimeOffset FechaHoraRegistro { get; set; }
    public string? Motivo { get; set; }
    public long? AnuladoPorId { get; set; }
}

public class MagnitudTramoDto
{
    public string Magnitud { get; set; } = string.Empty;
    public decimal? Objetivo { get; set; }
    public decimal? ObjetivoTurno { get; set; }
    public decimal? Real { get; set; }

    /// <summary>VALIDADA, PENDIENTE, PARCIAL o SIN_DATOS.</summary>
    public string EstadoReal { get; set; } = string.Empty;
    public bool Provisorio { get; set; }
    public bool TieneCamaraOficial { get; set; }
    public ProduccionTurnoDto? Vigente { get; set; }
}

public class TramoIndicadorDto
{
    public long TurnoProduccionProductoId { get; set; }
    public int ProductoMaestroId { get; set; }
    public string ProductoCodigo { get; set; } = string.Empty;
    public string ProductoNombre { get; set; } = string.Empty;
    public DateTimeOffset Desde { get; set; }
    public DateTimeOffset? Hasta { get; set; }
    public bool Abierto { get; set; }
    public decimal MinutosTramo { get; set; }
    public decimal MinutosObjetivo { get; set; }
    public decimal MinutosObjetivoTurno { get; set; }
    public int? MangasObjetivoTurno { get; set; }
    public int? BolsonesObjetivoTurno { get; set; }
    public int MinutosTurnoReferencia { get; set; }
    public decimal? MetrosPorManga { get; set; }

    /// <summary>T-1143 (punto 4 / N5): una por magnitud con cámara oficial de la línea, en orden.</summary>
    public List<MagnitudTramoDto> Magnitudes { get; set; } = [];
    public ComparacionProduccionDto Eficiencia { get; set; } = new();
    public decimal? VelocidadMetrosMinuto { get; set; }
    public int MinutosMarcha { get; set; }
    public List<ProduccionTurnoDto> Producciones { get; set; } = [];
}

public class IndicadoresTurnoDto
{
    public long TurnoProduccionId { get; set; }
    public int LineaId { get; set; }
    public string LineaNombre { get; set; } = string.Empty;
    public int TurnoId { get; set; }
    public string TurnoCodigo { get; set; } = string.Empty;
    public string TurnoNombre { get; set; } = string.Empty;
    public DateOnly FechaProduccion { get; set; }
    public string Estado { get; set; } = string.Empty;
    public bool Abierto { get; set; }

    /// <summary>T-805 · El "ahora" con el que la API calculó todos los números.</summary>
    public DateTimeOffset CalculadoEn { get; set; }
    public DateTimeOffset InicioProgramado { get; set; }
    public DateTimeOffset FinProgramado { get; set; }
    public int MinutosProgramados { get; set; }
    public int MinutosParadaQueCuentan { get; set; }
    public decimal? Indisponibilidad { get; set; }
    public bool ACompletar { get; set; }

    /// <summary>T-1143 (punto 4 / N5): producción por magnitud (las de las cámaras oficiales de la línea).</summary>
    public List<ComparacionProduccionDto> Produccion { get; set; } = [];
    public ComparacionProduccionDto Eficiencia { get; set; } = new();
    public decimal? VelocidadMetrosMinuto { get; set; }
    public int? Microcortes { get; set; }
    public int? SegundosMicrocortes { get; set; }
    public int? MinutosMicrocortes { get; set; }
    public decimal? PorcentajeMicrocortes { get; set; }
    public List<TramoIndicadorDto> Tramos { get; set; } = [];

    /// <summary>T-1143 (N6b): detenciones largas del turno (con pendientes y programadas marcadas).</summary>
    public List<DetencionTurnoDto> Detenciones { get; set; } = [];
}

/// <summary>T-1143 (N6d): GET api/indicadores/turnos, el detalle de cada turno del filtro (para imprimir), con tope.</summary>
public class TurnosIndicadoresDto
{
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public int? LineaId { get; set; }
    public string? LineaNombre { get; set; }
    public DateTimeOffset CalculadoEn { get; set; }
    public int TotalTurnos { get; set; }
    public int Maximo { get; set; }
    public List<IndicadoresTurnoDto> Turnos { get; set; } = [];
}

/// <summary>POST api/turnos-produccion/{id}/produccion: VALIDAR, CORREGIR o MANUAL.</summary>
public class RegistrarProduccionTurnoRequest
{
    public long TurnoProduccionProductoId { get; set; }
    public string Magnitud { get; set; } = string.Empty;
    public string Accion { get; set; } = string.Empty;
    public decimal? Cantidad { get; set; }
    public string? Motivo { get; set; }
}

/// <summary>T-1143 (N6b): una detención larga del DETALLE del turno (api/indicadores/turno/{id}).</summary>
public class DetencionTurnoDto
{
    public long DetencionId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public DateTimeOffset? FechaHoraParada { get; set; }
    public DateTimeOffset? FechaHoraArranque { get; set; }
    public int MinutosEfectivos { get; set; }
    public int? SegundosDetectados { get; set; }
    public string? TipoFallaNombre { get; set; }
    public string? EquipoNombre { get; set; }
    public string? DetalleFallaNombre { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public string EstadoActual { get; set; } = string.Empty;
    public string EstadoActualDescripcion { get; set; } = string.Empty;
    public string OrigenRegistro { get; set; } = string.Empty;
    public bool PendienteDeclaracion { get; set; }
    public bool Cuenta { get; set; }
    public bool Programada { get; set; }
    public bool VieneDelTurnoAnterior { get; set; }
}
