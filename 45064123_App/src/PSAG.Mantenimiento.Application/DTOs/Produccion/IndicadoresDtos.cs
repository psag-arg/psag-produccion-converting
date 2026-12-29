using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.DTOs.Produccion;

// T-798 etapa 5 · Indicadores: presupuesto (PRD_ParametrosLineaProducto, snapshot en el tramo) vs. real
// (PRD_ProduccionesTurno + detenciones que cuentan). Horas en hora de planta. "Sin datos" nunca es 0.

/// <summary>Acción del supervisor sobre la producción oficial de un tramo (POST api/turnos-produccion/{id}/produccion).</summary>
public static class AccionProduccionTurno
{
    /// <summary>Confirma lo de la cámara: CantidadOficial = CantidadCamara, VALIDADA.</summary>
    public const string Validar = "VALIDAR";
    /// <summary>Corrige lo de la cámara (CAMARA_CORREGIDA, con motivo), VALIDADA.</summary>
    public const string Corregir = "CORREGIR";
    /// <summary>Carga a mano (MANUAL; p. ej. bolsones sin cámara), VALIDADA.</summary>
    public const string Manual = "MANUAL";

    public static readonly IReadOnlyList<string> Todas = [Validar, Corregir, Manual];
}

public class RegistrarProduccionTurnoRequest
{
    /// <summary>Tramo de producto (cerrado) del turno.</summary>
    public long TurnoProduccionProductoId { get; set; }

    /// <summary>MANGAS, ROLLOS, PAQUETES, BOLSONES o PALLETS.</summary>
    public string Magnitud { get; set; } = string.Empty;

    /// <summary>VALIDAR, CORREGIR o MANUAL.</summary>
    public string Accion { get; set; } = string.Empty;

    /// <summary>Obligatoria en CORREGIR y MANUAL (&gt;= 0). Se ignora en VALIDAR.</summary>
    public decimal? Cantidad { get; set; }

    /// <summary>Obligatorio en CORREGIR; opcional en MANUAL.</summary>
    public string? Motivo { get; set; }
}

/// <summary>Fila de producción oficial (vigente o histórica) de un tramo.</summary>
public class ProduccionTurnoDto
{
    public long ProduccionTurnoId { get; set; }
    public long TurnoProduccionProductoId { get; set; }
    public string Magnitud { get; set; } = string.Empty;
    public decimal? CantidadCamara { get; set; }
    public int? MinutosConDatos { get; set; }
    public decimal? CantidadOficial { get; set; }
    public string Origen { get; set; } = string.Empty;
    public string EstadoValidacion { get; set; } = string.Empty;
    public string? ValidadoPorUsuarioId { get; set; }
    public DateTimeOffset? FechaHoraValidacion { get; set; }
    public string RegistradoPorUsuarioId { get; set; } = string.Empty;
    public DateTimeOffset FechaHoraRegistro { get; set; }
    public string? Motivo { get; set; }
    public long? AnuladoPorId { get; set; }

    public static ProduccionTurnoDto De(ProduccionTurno p, TimeZoneInfo zonaPlanta) => new()
    {
        ProduccionTurnoId = p.ProduccionTurnoId,
        TurnoProduccionProductoId = p.TurnoProduccionProductoId,
        Magnitud = p.Magnitud,
        CantidadCamara = p.CantidadCamara,
        MinutosConDatos = p.MinutosConDatos,
        CantidadOficial = p.CantidadOficial,
        Origen = p.Origen.ToString(),
        EstadoValidacion = p.EstadoValidacion.ToString(),
        ValidadoPorUsuarioId = p.ValidadoPorUsuarioId,
        FechaHoraValidacion = HoraPlanta.En(p.FechaHoraValidacion, zonaPlanta),
        RegistradoPorUsuarioId = p.RegistradoPorUsuarioId,
        FechaHoraRegistro = HoraPlanta.En(p.FechaHoraRegistro, zonaPlanta)!.Value,
        Motivo = p.Motivo,
        AnuladoPorId = p.AnuladoPorId
    };
}

/// <summary>Real vs. objetivo de una magnitud (suma de tramos; el % sólo con los tramos que tienen los dos datos).</summary>
public class ComparacionProduccionDto
{
    public string Magnitud { get; set; } = string.Empty;

    /// <summary>Objetivo contra el que se mide el %: a la hora si el turno está abierto, el del turno si cerró.</summary>
    public decimal? Objetivo { get; set; }

    /// <summary>T-805 · Objetivo del TURNO COMPLETO (misma regla, <c>ObjetivoTurnoReglas</c>); igual a Objetivo si cerró.</summary>
    public decimal? ObjetivoTurno { get; set; }

    public decimal? Real { get; set; }

    /// <summary>Σ real ÷ Σ objetivo × 100 (un decimal). Null si el estado no es OK.</summary>
    public decimal? Porcentaje { get; set; }

    /// <summary>OK, SIN_OBJETIVO o SIN_DATOS.</summary>
    public string Estado { get; set; } = string.Empty;

    /// <summary>Incluye real PENDIENTE (sin validar) o PARCIAL (tramo abierto).</summary>
    public bool Provisorio { get; set; }

    /// <summary>Tramos con objetivo y sin real (no entran en el %).</summary>
    public int TramosSinDatos { get; set; }

    /// <summary>Tramos (o turnos sin producto) sin objetivo.</summary>
    public int TramosSinObjetivo { get; set; }

    /// <summary>
    /// T-1143 (punto 4) · Ninguna línea de la fila tiene cámara oficial de esta magnitud (Activo + Habilitada + Cuenta +
    /// CuentaProduccionOficial). Pasa en la Eficiencia (MANGAS) de una línea sin cámara oficial de mangas: SIN_DATOS, y la
    /// pantalla lo dice; y en los campos obsoletos Mangas/Bolsones cuando la magnitud no está en la lista.
    /// </summary>
    public bool SinCamaraOficial { get; set; }

    /// <summary>
    /// T-1143 (P4) · Todos los turnos de la fila son SIN producto (sin ningún tramo): el real es lo que contó la cámara
    /// oficial en la ventana del turno, sin objetivo y no oficial. En la Eficiencia: SIN_DATOS, "sin producto declarado".
    /// </summary>
    public bool SinProducto { get; set; }

    /// <summary>
    /// T-1143 (P4) · Parte del <see cref="Real"/> que viene de turnos sin producto (cámara, no oficial); null si no hay.
    /// Suma en el real, nunca en el objetivo ni en el %.
    /// </summary>
    public decimal? RealSinProducto { get; set; }

    /// <summary>T-1143 (punto 4): la magnitud sin cámara oficial (SIN_DATOS, sin objetivo ni real).</summary>
    public static ComparacionProduccionDto SinCamara(string magnitud) => new()
    {
        Magnitud = magnitud,
        Estado = EstadoIndicador.SinDatos,
        SinCamaraOficial = true
    };
}

/// <summary>Una magnitud de un tramo: objetivo prorrateado, real y de dónde sale.</summary>
public class MagnitudTramoDto
{
    public string Magnitud { get; set; } = string.Empty;
    public decimal? Objetivo { get; set; }

    /// <summary>T-805 · Objetivo del tramo para el turno completo (con los huecos sin producto que le tocan).</summary>
    public decimal? ObjetivoTurno { get; set; }
    public decimal? Real { get; set; }

    /// <summary>VALIDADA, PENDIENTE, PARCIAL o SIN_DATOS (SIN_PRODUCTO sólo en turnos sin tramos, T-1143 P4).</summary>
    public string EstadoReal { get; set; } = string.Empty;
    public bool Provisorio { get; set; }

    /// <summary>La línea tiene cámara oficial de esta magnitud.</summary>
    public bool TieneCamaraOficial { get; set; }

    /// <summary>Fila vigente de PRD_ProduccionesTurno (null si el tramo está abierto o no hay fila).</summary>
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

    /// <summary>Duración del tramo (hasta ahora si está abierto).</summary>
    public decimal MinutosTramo { get; set; }

    /// <summary>Minutos que cuentan para el objetivo del %: a la hora (turno abierto) o del turno (cerrado), según ObjetivoTurnoReglas (T-805).</summary>
    public decimal MinutosObjetivo { get; set; }

    /// <summary>T-805 · Minutos del turno completo que le tocan al tramo (su duración + huecos sin producto, escalados).</summary>
    public decimal MinutosObjetivoTurno { get; set; }

    public int? MangasObjetivoTurno { get; set; }
    public int? BolsonesObjetivoTurno { get; set; }
    public int MinutosTurnoReferencia { get; set; }
    public decimal? MetrosPorManga { get; set; }

    /// <summary>
    /// T-1143 (punto 4 / N5) · Una por magnitud con cámara oficial de la línea (Activo + Habilitada + Cuenta +
    /// CuentaProduccionOficial), en el orden de MagnitudProduccion.Todas. MANGAS y BOLSONES con su objetivo; las demás, sin.
    /// </summary>
    public List<MagnitudTramoDto> Magnitudes { get; set; } = [];

    /// <summary>OBSOLETO (T-1143, una versión): usar <see cref="Magnitudes"/>. Sin cámara oficial de mangas, vacío (SIN_DATOS).</summary>
    [Obsolete("T-1143: usar Magnitudes (lista por magnitud). Se quita en la versión siguiente.")]
    public MagnitudTramoDto Mangas { get; set; } = new();

    /// <summary>OBSOLETO (T-1143, una versión): usar <see cref="Magnitudes"/>.</summary>
    [Obsolete("T-1143: usar Magnitudes (lista por magnitud). Se quita en la versión siguiente.")]
    public MagnitudTramoDto Bolsones { get; set; } = new();

    /// <summary>Eficiencia del tramo (mangas). Sin cámara oficial de mangas: SIN_DATOS con SinCamaraOficial.</summary>
    public ComparacionProduccionDto Eficiencia { get; set; } = new();

    /// <summary>m/min de corrida del tramo (cámara oficial de mangas, T-1115: Σ mangas × metros ÷ Σ minutos de corrida; no depende del largo del rango).</summary>
    public decimal? VelocidadMetrosMinuto { get; set; }

    /// <summary>Minutos de corrida del tramo redondeados (compatibilidad; T-1115: Σ segundos de marcha ÷ 60).</summary>
    public int MinutosMarcha { get; set; }

    /// <summary>T-1115 · Minutos de corrida del tramo con un decimal (los minutos parciales cuentan sus segundos de marcha).</summary>
    public decimal MinutosCorrida { get; set; }

    /// <summary>Todas las filas de producción oficial del tramo (vigentes y anuladas), en orden de registro.</summary>
    public List<ProduccionTurnoDto> Producciones { get; set; } = [];
}

/// <summary>GET api/indicadores/turno/{id}: detalle del turno.</summary>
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

    /// <summary>T-805 · El "ahora" (hora de planta) con el que se calcularon todos los números de la respuesta.</summary>
    public DateTimeOffset CalculadoEn { get; set; }

    public DateTimeOffset InicioProgramado { get; set; }
    public DateTimeOffset FinProgramado { get; set; }

    /// <summary>Snapshot del turno; si era 0, recalculado desde la programación.</summary>
    public int MinutosProgramados { get; set; }

    /// <summary>Σ MinutosEfectivos de las detenciones del turno que cuentan para indicadores.</summary>
    public int MinutosParadaQueCuentan { get; set; }

    /// <summary>% (un decimal); null sin minutos programados.</summary>
    public decimal? Indisponibilidad { get; set; }

    /// <summary>
    /// Turno sin tramos de producto: "sin objetivo". T-1143 (P4): igual se ve lo que contó la cámara (Produccion, con
    /// SinProducto y estado SIN_PRODUCTO): "cámara (sin producto, no oficial)".
    /// </summary>
    public bool ACompletar { get; set; }

    /// <summary>
    /// T-1143 (punto 4 / N5) · Producción por magnitud: una por cada cámara oficial de la línea (Activo + Habilitada +
    /// Cuenta + CuentaProduccionOficial), en el orden de MagnitudProduccion.Todas. Objetivo sólo MANGAS y BOLSONES.
    /// </summary>
    public List<ComparacionProduccionDto> Produccion { get; set; } = [];

    /// <summary>OBSOLETO (T-1143, una versión): usar <see cref="Produccion"/>. Sin cámara oficial, SIN_DATOS con SinCamaraOficial.</summary>
    [Obsolete("T-1143: usar Produccion (lista por magnitud). Se quita en la versión siguiente.")]
    public ComparacionProduccionDto Mangas { get; set; } = new();

    /// <summary>OBSOLETO (T-1143, una versión): usar <see cref="Produccion"/>.</summary>
    [Obsolete("T-1143: usar Produccion (lista por magnitud). Se quita en la versión siguiente.")]
    public ComparacionProduccionDto Bolsones { get; set; } = new();

    /// <summary>
    /// = la de MANGAS (Σ real ÷ Σ objetivo prorrateado). T-1143: sin cámara oficial de mangas, SIN_DATOS con
    /// SinCamaraOficial (la pantalla dice por qué).
    /// </summary>
    public ComparacionProduccionDto Eficiencia { get; set; } = new();

    public decimal? VelocidadMetrosMinuto { get; set; }

    /// <summary>T-1143 (N3): microcortes del turno (como en la fila de Presupuesto vs. real). Null sin cámara de conteo.</summary>
    public int? Microcortes { get; set; }
    public int? SegundosMicrocortes { get; set; }
    public int? MinutosMicrocortes { get; set; }

    /// <summary>T-1143 (N3): minutos de microcortes ÷ minutos programados, con un decimal.</summary>
    public decimal? PorcentajeMicrocortes { get; set; }

    public List<TramoIndicadorDto> Tramos { get; set; } = [];

    /// <summary>
    /// T-1143 (N6b): detenciones LARGAS del turno (DET_Detenciones: superaron el umbral de la cámara o se cargaron a
    /// mano; los microcortes nunca están acá), con las pendientes de declarar y las programadas marcadas. Σ minutos
    /// efectivos de las que cuentan = <see cref="MinutosParadaQueCuentan"/>.
    /// </summary>
    public List<DetencionTurnoDto> Detenciones { get; set; } = [];
}

/// <summary>
/// T-1143 (N6d) · GET api/indicadores/turnos: el DETALLE de cada turno del filtro de Presupuesto vs. real (para imprimir),
/// en el orden de la grilla, hasta <see cref="Maximo"/> turnos.
/// </summary>
public class TurnosIndicadoresDto
{
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public int? LineaId { get; set; }
    public string? LineaNombre { get; set; }
    public DateTimeOffset CalculadoEn { get; set; }

    /// <summary>Turnos que tiene el filtro (puede ser más que los que vienen).</summary>
    public int TotalTurnos { get; set; }

    /// <summary>Tope de turnos de la respuesta.</summary>
    public int Maximo { get; set; }

    public List<IndicadoresTurnoDto> Turnos { get; set; } = [];
}

/// <summary>T-1143 (N6b): una detención larga en el DETALLE del turno (hora de planta).</summary>
public class DetencionTurnoDto
{
    public long DetencionId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public DateTimeOffset? FechaHoraParada { get; set; }
    public DateTimeOffset? FechaHoraArranque { get; set; }

    /// <summary>Minutos efectivos (los que suman en la indisponibilidad; 0 en una pendiente hasta declararla).</summary>
    public int MinutosEfectivos { get; set; }

    /// <summary>Pendiente: segundos que detectó la cámara (DetencionCamaraReglas.SegundosDetectados); si no, null.</summary>
    public int? SegundosDetectados { get; set; }

    public string? TipoFallaNombre { get; set; }
    public string? EquipoNombre { get; set; }
    public string? DetalleFallaNombre { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public string EstadoActual { get; set; } = string.Empty;
    public string EstadoActualDescripcion { get; set; } = string.Empty;
    public string OrigenRegistro { get; set; } = string.Empty;

    /// <summary>Pendiente de declarar (la creó la cámara y nadie la declaró).</summary>
    public bool PendienteDeclaracion { get; set; }

    /// <summary>Suma en la indisponibilidad (DetencionIndicadores.Cuenta). Declarada que no cuenta = programada.</summary>
    public bool Cuenta { get; set; }

    /// <summary>Programada: declarada con un tipo de falla que no cuenta para los indicadores.</summary>
    public bool Programada { get; set; }

    public bool VieneDelTurnoAnterior { get; set; }
}

/// <summary>Cómo agrupar el presupuesto vs. real.</summary>
public static class AgrupacionIndicadores
{
    public const string Turno = "turno";
    public const string Dia = "dia";
    public const string Producto = "producto";
    public const string Linea = "linea";

    public static readonly IReadOnlyList<string> Todas = [Turno, Dia, Producto, Linea];
}

public class IndicadoresProduccionFiltro
{
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public int? LineaId { get; set; }
    public int? ProductoMaestroId { get; set; }

    /// <summary>turno, dia, producto o linea (por defecto turno).</summary>
    public string? Agrupar { get; set; }
}

/// <summary>Una fila del presupuesto vs. real (o el total).</summary>
public class FilaPresupuestoRealDto
{
    /// <summary>Clave del grupo (id del turno, fecha yyyy-MM-dd, id de producto o de línea; "total").</summary>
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

    /// <summary>Turnos de producción que entran en la fila.</summary>
    public int Turnos { get; set; }

    /// <summary>Hay algún turno abierto (el real es parcial).</summary>
    public bool IncluyeAbiertos { get; set; }

    /// <summary>Null al agrupar o filtrar por producto (las paradas son del turno, no del tramo).</summary>
    public int? MinutosProgramados { get; set; }
    public int? MinutosParadaQueCuentan { get; set; }
    public decimal? Indisponibilidad { get; set; }

    /// <summary>
    /// T-1143 (punto 4 / N5) · Producción por magnitud: las magnitudes con cámara oficial en alguna línea de la fila (cada
    /// una suma sólo los turnos de las líneas que la tienen), en el orden de MagnitudProduccion.Todas.
    /// </summary>
    public List<ComparacionProduccionDto> Produccion { get; set; } = [];

    /// <summary>OBSOLETO (T-1143, una versión): usar <see cref="Produccion"/>.</summary>
    [Obsolete("T-1143: usar Produccion (lista por magnitud). Se quita en la versión siguiente.")]
    public ComparacionProduccionDto Mangas { get; set; } = new();

    /// <summary>OBSOLETO (T-1143, una versión): usar <see cref="Produccion"/>.</summary>
    [Obsolete("T-1143: usar Produccion (lista por magnitud). Se quita en la versión siguiente.")]
    public ComparacionProduccionDto Bolsones { get; set; } = new();

    /// <summary>MANGAS de la fila; sin cámara oficial de mangas en ninguna línea, SIN_DATOS con SinCamaraOficial.</summary>
    public ComparacionProduccionDto Eficiencia { get; set; } = new();
    public decimal? VelocidadMetrosMinuto { get; set; }

    /// <summary>T-803 · Microcortes (paradas de cámara más cortas que el umbral). Null si la línea no tiene cámara de conteo.</summary>
    public int? Microcortes { get; set; }
    public int? SegundosMicrocortes { get; set; }
    public int? MinutosMicrocortes { get; set; }

    /// <summary>T-1143 (N3): minutos de microcortes ÷ minutos programados (null por producto o sin cámara).</summary>
    public decimal? PorcentajeMicrocortes { get; set; }
}

/// <summary>GET api/indicadores/produccion: presupuesto vs. real por línea, turno, producto o día en un período.</summary>
public class PresupuestoRealDto
{
    /// <summary>T-805 · El "ahora" (hora de planta) con el que se calcularon los turnos abiertos.</summary>
    public DateTimeOffset CalculadoEn { get; set; }

    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    public int? LineaId { get; set; }
    public int? ProductoMaestroId { get; set; }
    public string Agrupar { get; set; } = AgrupacionIndicadores.Turno;

    /// <summary>T-1143 (punto 4 / N5) · Las columnas de producción: magnitudes de todas las filas, en orden.</summary>
    public List<string> Magnitudes { get; set; } = [];

    public List<FilaPresupuestoRealDto> Filas { get; set; } = [];
    public FilaPresupuestoRealDto Total { get; set; } = new();
}
