namespace PSAG.Mantenimiento.Web.Models;

// T-770 · Tablero del operador (GET api/tablero/turno): espejo de los DTO de la API. Los números los calcula la API.

public class TableroTurnoDto
{
    public long TurnoProduccionId { get; set; }
    public int LineaId { get; set; }
    public string LineaNombre { get; set; } = string.Empty;
    public string TurnoCodigo { get; set; } = string.Empty;
    public string TurnoNombre { get; set; } = string.Empty;
    public DateOnly FechaProduccion { get; set; }
    public string Estado { get; set; } = string.Empty;
    public bool Abierto { get; set; }
    public DateTimeOffset InicioProgramado { get; set; }
    public DateTimeOffset FinProgramado { get; set; }
    public string? ProductoNombre { get; set; }
    public DateTimeOffset? ProductoDesde { get; set; }
    public string? OperadorUsuarioId { get; set; }
    public string? OperadorNombre { get; set; }
    public bool SoloLectura { get; set; }
    public bool PuedeDeclarar { get; set; }

    /// <summary>Turno automático: abierto sin operador / producto supuesto / avisos para el supervisor.</summary>
    public bool SinOperador { get; set; }
    public bool ProductoSinConfirmar { get; set; }
    public List<string> Alertas { get; set; } = [];
    public DateTimeOffset GeneradoEn { get; set; }
    public IndicadoresTurnoDto Indicadores { get; set; } = new();
    public List<MangasHoraDto> MangasPorHora { get; set; } = [];
    public ResumenParadasTableroDto DetencionesReales { get; set; } = new();
    public ResumenParadasTableroDto Microcortes { get; set; } = new();
    public List<DetencionTableroDto> Detenciones { get; set; } = [];
    public List<PendienteDeclaracionDto> PendientesDeclarar { get; set; } = [];
    public CamaraTableroDto Camara { get; set; } = new();
    public EficienciaTableroDto Eficiencia { get; set; } = new();
    public ProduccionTableroDto Produccion { get; set; } = new();
    public VelocidadTableroDto Velocidad { get; set; } = new();
    public DetencionesTipoTableroDto DetencionesPorTipo { get; set; } = new();
    public CifrasDetencionesTableroDto CifrasDetenciones { get; set; } = new();
}

/// <summary>Cantidad y minutos de una cifra del bloque Detenciones.</summary>
public class CifraDetencionesDto
{
    public int Cantidad { get; set; }
    public int Minutos { get; set; }
}

/// <summary>
/// Las 4 cifras del bloque Detenciones: pendientes de declarar, declaradas, totales (= declaradas + pendientes) y
/// microcortes (aparte, no suman en totales); más las programadas que no cuentan (se muestran chico).
/// </summary>
public class CifrasDetencionesTableroDto
{
    public CifraDetencionesDto Pendientes { get; set; } = new();
    public CifraDetencionesDto Declaradas { get; set; } = new();
    public CifraDetencionesDto Totales { get; set; } = new();
    public CifraDetencionesDto Microcortes { get; set; } = new();
    public CifraDetencionesDto Programadas { get; set; } = new();
    public decimal? PorcentajeMicrocortes { get; set; }
}

public class MangasHoraDto
{
    public DateTimeOffset Hora { get; set; }
    public decimal? Objetivo { get; set; }
    public decimal Real { get; set; }
    public int MinutosConDatos { get; set; }
    public bool EnCurso { get; set; }
}

public class ResumenParadasTableroDto
{
    public int Cantidad { get; set; }
    public int Segundos { get; set; }
    public int Minutos { get; set; }
    public List<ParadaCamaraDto> Items { get; set; } = [];
}

public class DetencionTableroDto
{
    public long DetencionId { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public DateTimeOffset? FechaHoraParada { get; set; }
    public DateTimeOffset? FechaHoraArranque { get; set; }
    public int MinutosEfectivos { get; set; }
    public string EstadoActual { get; set; } = string.Empty;
    public string EstadoActualDescripcion { get; set; } = string.Empty;
    public string? EquipoNombre { get; set; }
    public string? TipoFallaNombre { get; set; }
    public string? DetalleFallaNombre { get; set; }
    public string OrigenRegistro { get; set; } = string.Empty;
    public bool Cuenta { get; set; }
    public bool PendienteDeclaracion { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public int? SegundosDetectados { get; set; }
    public bool VieneDelTurnoAnterior { get; set; }
}

public class CamaraTableroDto
{
    public bool TieneCamara { get; set; }
    public DateTimeOffset? UltimoDato { get; set; }
    public int? MinutosDesdeUltimoDato { get; set; }
    public bool SinDatos { get; set; }
    public List<AlertaCamaraDto> Alertas { get; set; } = [];
}

// T-770 iteración 2 · Los 4 indicadores de Ferretti y el selector del modo gerencial.

public class EficienciaTableroDto
{
    public decimal? Porcentaje { get; set; }
    public string Estado { get; set; } = string.Empty;
    public string Nivel { get; set; } = string.Empty;
    public bool Provisorio { get; set; }
    public decimal? Real { get; set; }
    public decimal? ObjetivoALaHora { get; set; }
    public decimal? ObjetivoTurno { get; set; }
    public decimal? PorcentajeTurno { get; set; }
    public decimal UmbralRojo { get; set; }
    public decimal UmbralVerde { get; set; }

    /// <summary>T-1143 (punto 4): la línea no tiene cámara oficial de mangas (eficiencia sin datos).</summary>
    public bool SinCamaraOficial { get; set; }

    /// <summary>T-1143 (P4): turno sin producto declarado (eficiencia sin datos; Real = conteo de la cámara, no oficial).</summary>
    public bool SinProducto { get; set; }
}

public class ProduccionTableroDto
{
    public string? ProductoNombre { get; set; }
    public List<string> Productos { get; set; } = [];

    /// <summary>T-1143 (punto 4 / N5): una barra por magnitud con cámara oficial de la línea, en orden.</summary>
    public List<BarraProduccionDto> Barras { get; set; } = [];
}

public class BarraProduccionDto
{
    public string Magnitud { get; set; } = string.Empty;
    public decimal? Real { get; set; }
    public decimal? ObjetivoTurno { get; set; }
    public decimal? ObjetivoALaHora { get; set; }
    public decimal? PorcentajeTurno { get; set; }
    public decimal? PorcentajeALaHora { get; set; }
    public string Estado { get; set; } = string.Empty;
    public string Nivel { get; set; } = string.Empty;
    public bool Provisorio { get; set; }

    /// <summary>T-1143 (P4): turno sin producto (real = cámara, sin objetivo, no oficial).</summary>
    public bool SinProducto { get; set; }
}

public class VelocidadTableroDto
{
    public DateTimeOffset Desde { get; set; }
    public List<decimal?> MetrosPorMinuto { get; set; } = [];
    public DateTimeOffset EjeDesde { get; set; }
    public DateTimeOffset EjeHasta { get; set; }
    public decimal? Promedio { get; set; }
    public decimal? Actual { get; set; }
    /// <summary>T-1216: velocidad esperada del tramo vigente (m/min); 0 = sin referencia. Ya no es 670 fijo.</summary>
    public decimal Referencia { get; set; }

    /// <summary>T-1216: "11.200 mangas × 30 m ÷ 480 min = 700 m/min"; null sin referencia.</summary>
    public string? ReferenciaCuenta { get; set; }

    /// <summary>T-1216: qué falta para la referencia vigente; null si la hay.</summary>
    public string? ReferenciaFalta { get; set; }

    public bool FaltaMetraje { get; set; }
    public List<TramoVelocidadDto> Tramos { get; set; } = [];

    /// <summary>T-1115 · Rangos de corrida (de 1 minuto desde T-779 hija) y paradas, en orden (un punto por rango; paradas en 0).</summary>
    public List<RangoVelocidadDto> Rangos { get; set; } = [];

    /// <summary>T-1143 (P4): "m/min", o "mangas/min" en un turno sin producto (sin metros por manga; sin referencia).</summary>
    public string Unidad { get; set; } = "m/min";

    public bool SinProducto { get; set; }

    /// <summary>T-1252: mínimo para crear una detención (segundos), el de la cámara oficial de mangas; null sin cámara.</summary>
    public int? UmbralDetencionSegundos { get; set; }

    /// <summary>T-1252: el umbral legible ("5 min").</summary>
    public string? UmbralDetencionTexto { get; set; }

    /// <summary>T-1252: la cámara oficial de mangas crea detenciones.</summary>
    public bool CamaraCreaDetenciones { get; set; }

    /// <summary>
    /// T-1251 ajuste · Velocidad máxima de la línea (m/min; Maestros → Líneas, vacío = 700): ninguna velocidad mostrada (puntos,
    /// "Ahora", promedio) la pasa y el eje no se estira más que <see cref="TopeEscala"/>. Null en un turno sin producto (mangas/min).
    /// </summary>
    public decimal? VelocidadMaxima { get; set; }

    /// <summary>T-1251 ajuste · Máximo del eje Y (máxima × 1,1 redondeado a 50: 700 → 800). Null sin tope.</summary>
    public decimal? TopeEscala { get; set; }

    /// <summary>T-1251 ajuste · Segundos de marcha mínimos para dibujar la velocidad de un minuto (menos: minuto parcial, ver <see cref="RangoVelocidadDto.Parcial"/>).</summary>
    public int SegundosMinimosMinuto { get; set; }

}

/// <summary>T-1115 · Un rango de corrida o una parada de la serie de velocidad.</summary>
public class RangoVelocidadDto
{
    public DateTimeOffset Desde { get; set; }
    public int Minutos { get; set; }
    public bool Parada { get; set; }
    public decimal MetrosPorMinuto { get; set; }
    public decimal Mangas { get; set; }
    public decimal MinutosCorrida { get; set; }

    /// <summary>
    /// T-1251 ajuste · Minuto de corrida con menos de <see cref="VelocidadTableroDto.SegundosMinimosMinuto"/> segundos de marcha: su
    /// velocidad no se dibuja (la línea lo salta; punto gris "minuto parcial"). Las mangas y segundos guardados no cambian.
    /// </summary>
    public bool Parcial { get; set; }

    /// <summary>T-1251 ajuste · Segundos de marcha del rango (minutos de corrida × 60).</summary>
    public int SegundosMarcha { get; set; }

    /// <summary>T-1251 ajuste · La velocidad calculada pasaba la máxima de la línea: <c>MetrosPorMinuto</c> viene topeada.</summary>
    public bool Topeada { get; set; }


    /// <summary>T-1252: sólo en una parada, su duración estimada (segundos, con los minutos parciales vecinos).</summary>
    public int? SegundosParada { get; set; }

    /// <summary>T-1252: la parada llega al umbral de detención de la cámara.</summary>
    public bool SuperaUmbral { get; set; }

    /// <summary>T-1252: detenciones del turno (TableroTurnoDto.Detenciones) que se superponen con la parada.</summary>
    public List<long> DetencionIds { get; set; } = [];

    /// <summary>
    /// T-1253: la parada sólo tapa paradas de cámara con el rodillo girando en una línea que mira sólo el rodillo: no cuenta (no
    /// se marca por duración). La velocidad de esos minutos sigue en 0.
    /// </summary>
    public bool NoCuenta { get; set; }
}

public class TramoVelocidadDto
{
    public DateTimeOffset Desde { get; set; }

    /// <summary>T-1216: null = sigue (tramo vigente).</summary>
    public DateTimeOffset? Hasta { get; set; }

    public string ProductoNombre { get; set; } = string.Empty;
    public decimal? MetrosPorManga { get; set; }
    public int? MangasObjetivoTurno { get; set; }
    public int MinutosTurnoReferencia { get; set; }

    /// <summary>T-1216: velocidad esperada del tramo (escalón de la raya de referencia); null si falta objetivo o metros por manga.</summary>
    public decimal? VelocidadEsperada { get; set; }
    public string? VelocidadEsperadaCuenta { get; set; }
    public string? VelocidadEsperadaFalta { get; set; }
}

public class DetencionesTipoTableroDto
{
    public List<BarraTipoFallaDto> Barras { get; set; } = [];
    public int MinutosTotal { get; set; }
    public int MinutosPendientes { get; set; }
    public int CantidadPendientes { get; set; }
    public int MinutosNoCuentan { get; set; }
}

public class BarraTipoFallaDto
{
    public int? TipoFallaId { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public int Minutos { get; set; }
    public int Cantidad { get; set; }
    public bool Cuenta { get; set; }
    public bool SinDeclarar { get; set; }
}

public class TurnosTableroDto
{
    public DateOnly Fecha { get; set; }
    public List<LineaTableroDto> Lineas { get; set; } = [];
    public List<TurnoTableroItemDto> Turnos { get; set; } = [];
}

public class LineaTableroDto
{
    public int LineaId { get; set; }
    public string Nombre { get; set; } = string.Empty;
}

public class TurnoTableroItemDto
{
    public long TurnoProduccionId { get; set; }
    public int LineaId { get; set; }
    public string TurnoCodigo { get; set; } = string.Empty;
    public string TurnoNombre { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
    public bool Abierto { get; set; }
    public DateTimeOffset InicioProgramado { get; set; }
    public DateTimeOffset FinProgramado { get; set; }
}
