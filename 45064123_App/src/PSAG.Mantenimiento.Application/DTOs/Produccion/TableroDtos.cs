using PSAG.Mantenimiento.Application.DTOs.Analisis;
using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;

namespace PSAG.Mantenimiento.Application.DTOs.Produccion;

// T-770 · Tablero del operador (tablet): todo lo del turno en proceso en una sola llamada (GET api/tablero/turno).
// Horas en hora de planta. "Sin datos" nunca es 0.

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

    /// <summary>Producto del tramo abierto (null = "a completar").</summary>
    public string? ProductoNombre { get; set; }
    public DateTimeOffset? ProductoDesde { get; set; }

    public string? OperadorUsuarioId { get; set; }
    public string? OperadorNombre { get; set; }

    /// <summary>Lo mira alguien que no es el operador del turno (supervisor por línea): sin botones de carga.</summary>
    public bool SoloLectura { get; set; }

    /// <summary>
    /// T-1143 (N2): aunque lo mire en sólo lectura (gerencial o por línea), puede declarar las pendientes desde el modal
    /// (administrador, supervisor, mantenimiento con Alta de detenciones). El operador de su turno: siempre.
    /// </summary>
    public bool PuedeDeclarar { get; set; }

    /// <summary>Turno automático: el turno de máquina está abierto y nadie es el operador.</summary>
    public bool SinOperador { get; set; }

    /// <summary>Turno automático: el producto vigente es heredado del turno anterior y nadie lo confirmó.</summary>
    public bool ProductoSinConfirmar { get; set; }

    /// <summary>Turno automático: avisos para el supervisor (sin producto, producto supuesto, línea sin objetivos).</summary>
    public List<string> Alertas { get; set; } = [];

    /// <summary>Cuándo se armó (hora de planta).</summary>
    public DateTimeOffset GeneradoEn { get; set; }

    /// <summary>Presupuesto vs. real del turno (lo mismo que GET api/indicadores/turno/{id}).</summary>
    public IndicadoresTurnoDto Indicadores { get; set; } = new();

    /// <summary>Mangas por hora del turno hasta ahora (objetivo prorrateado y real de la cámara oficial de mangas).</summary>
    public List<MangasHoraDto> MangasPorHora { get; set; } = [];

    /// <summary>Paradas de cámara del turno que superaron el umbral de detención.</summary>
    public ResumenParadasTableroDto DetencionesReales { get; set; } = new();

    /// <summary>Paradas de cámara del turno que NO llegaron al umbral (microcortes).</summary>
    public ResumenParadasTableroDto Microcortes { get; set; } = new();

    /// <summary>Detenciones cargadas en el turno (manuales y de cámara), con sus minutos efectivos.</summary>
    public List<DetencionTableroDto> Detenciones { get; set; } = [];

    /// <summary>Detenciones del turno pendientes de declaración (las creó la cámara).</summary>
    public List<PendienteDeclaracionDto> PendientesDeclarar { get; set; } = [];

    public CamaraTableroDto Camara { get; set; } = new();

    // ===== Los 4 indicadores de Ferretti (T-770 iteración 2) =====

    /// <summary>1) Eficiencia acumulada del turno (aguja contra el objetivo a la hora; el del turno completo, secundario).</summary>
    public EficienciaTableroDto Eficiencia { get; set; } = new();

    /// <summary>2) Producción acumulada del turno: mangas y bolsones contra el objetivo del turno.</summary>
    public ProduccionTableroDto Produccion { get; set; } = new();

    /// <summary>3) Velocidad m/min minuto a minuto (cámara oficial de mangas × metros por manga del tramo).</summary>
    public VelocidadTableroDto Velocidad { get; set; } = new();

    /// <summary>4) Detenciones del turno por tipo de falla, total y minutos pendientes de declaración.</summary>
    public DetencionesTipoTableroDto DetencionesPorTipo { get; set; } = new();

    /// <summary>
    /// Las 4 cifras del bloque Detenciones (T-770, ajustes 23/11): pendientes de declarar, declaradas, totales
    /// (= declaradas + pendientes) y microcortes (aparte, no suman en totales); más las programadas que no cuentan.
    /// </summary>
    public CifrasDetencionesTableroDto CifrasDetenciones { get; set; } = new();
}

/// <summary>Cantidad y minutos de una cifra del bloque Detenciones.</summary>
public class CifraDetencionesDto
{
    public int Cantidad { get; set; }
    public int Minutos { get; set; }
}

/// <summary>Ver <c>TableroIndicadoresReglas.Cifras</c>.</summary>
public class CifrasDetencionesTableroDto
{
    public CifraDetencionesDto Pendientes { get; set; } = new();
    public CifraDetencionesDto Declaradas { get; set; } = new();
    public CifraDetencionesDto Totales { get; set; } = new();
    public CifraDetencionesDto Microcortes { get; set; } = new();
    public CifraDetencionesDto Programadas { get; set; } = new();

    /// <summary>
    /// T-1143 (N3): % de microcortes = minutos de microcortes ÷ minutos programados del turno (la base de la
    /// indisponibilidad). Null si la línea no tiene cámara de conteo o el turno no tiene minutos programados.
    /// </summary>
    public decimal? PorcentajeMicrocortes { get; set; }
}

/// <summary>
/// Eficiencia = mangas producidas ÷ mangas objetivo. La aguja usa el objetivo "a la hora" (prorrateado hasta ahora: es la
/// eficiencia acumulada del turno, comparable desde el primer minuto); <see cref="ObjetivoTurno"/> es el del turno
/// completo (11.200 del SH 30) y <see cref="PorcentajeTurno"/> el avance contra él.
/// </summary>
public class EficienciaTableroDto
{
    /// <summary>Real ÷ objetivo a la hora × 100 (el de IndicadoresService). Null si no es OK.</summary>
    public decimal? Porcentaje { get; set; }

    /// <summary>OK, SIN_OBJETIVO o SIN_DATOS.</summary>
    public string Estado { get; set; } = string.Empty;

    /// <summary>ROJO (&lt; 65), AMARILLO (65–85), VERDE (&gt; 85) o SIN_DATO.</summary>
    public string Nivel { get; set; } = string.Empty;

    public bool Provisorio { get; set; }
    public decimal? Real { get; set; }
    public decimal? ObjetivoALaHora { get; set; }
    public decimal? ObjetivoTurno { get; set; }
    public decimal? PorcentajeTurno { get; set; }
    public decimal UmbralRojo { get; set; }
    public decimal UmbralVerde { get; set; }

    /// <summary>T-1143 (punto 4): la línea no tiene cámara oficial de mangas; la eficiencia queda sin datos y se dice por qué.</summary>
    public bool SinCamaraOficial { get; set; }

    /// <summary>
    /// T-1143 (P4): el turno no tiene producto declarado: sin objetivo no hay eficiencia (SIN_DATOS, "sin producto
    /// declarado"); <see cref="Real"/> es lo que contó la cámara (no oficial).
    /// </summary>
    public bool SinProducto { get; set; }
}

public class ProduccionTableroDto
{
    /// <summary>Producto del tramo abierto (o del último, si el turno cerró). Null = "a completar".</summary>
    public string? ProductoNombre { get; set; }

    /// <summary>Todos los productos del turno, en orden (más de uno = hubo cambio de producto).</summary>
    public List<string> Productos { get; set; } = [];

    /// <summary>
    /// T-1143 (punto 4 / N5) · Una barra por magnitud con cámara oficial de la línea (Activo + Habilitada + Cuenta +
    /// CuentaProduccionOficial), en el orden de MagnitudProduccion.Todas. Las que no son MANGAS ni BOLSONES, sin objetivo.
    /// </summary>
    public List<BarraProduccionDto> Barras { get; set; } = [];

    /// <summary>OBSOLETO (T-1143, una versión): usar <see cref="Barras"/>.</summary>
    [Obsolete("T-1143: usar Barras (lista por magnitud). Se quita en la versión siguiente.")]
    public BarraProduccionDto Mangas { get; set; } = new();

    /// <summary>OBSOLETO (T-1143, una versión): usar <see cref="Barras"/>.</summary>
    [Obsolete("T-1143: usar Barras (lista por magnitud). Se quita en la versión siguiente.")]
    public BarraProduccionDto Bolsones { get; set; } = new();
}

/// <summary>Una barra de producción: real acumulado contra el objetivo del turno completo.</summary>
public class BarraProduccionDto
{
    public string Magnitud { get; set; } = string.Empty;
    public decimal? Real { get; set; }
    public decimal? ObjetivoTurno { get; set; }
    public decimal? ObjetivoALaHora { get; set; }

    /// <summary>Real ÷ objetivo del turno × 100 (avance). Null sin alguno de los dos.</summary>
    public decimal? PorcentajeTurno { get; set; }

    /// <summary>Real ÷ objetivo a la hora × 100 (para el color).</summary>
    public decimal? PorcentajeALaHora { get; set; }

    /// <summary>OK, SIN_DATOS (no hay real: nunca 0 %) o SIN_OBJETIVO.</summary>
    public string Estado { get; set; } = string.Empty;

    /// <summary>Semáforo del real contra el objetivo a la hora (mismos cortes que la eficiencia).</summary>
    public string Nivel { get; set; } = string.Empty;

    public bool Provisorio { get; set; }

    /// <summary>T-1143 (P4): turno sin producto: el real es el conteo de la cámara, sin objetivo y no oficial.</summary>
    public bool SinProducto { get; set; }
}

public class VelocidadTableroDto
{
    /// <summary>Minuto del primer valor de la serie (hora de planta).</summary>
    public DateTimeOffset Desde { get; set; }

    /// <summary>
    /// m/min de cada minuto desde <see cref="Desde"/> (índice i = Desde + i min). T-1115: cada minuto lleva la velocidad de
    /// SU rango de corrida; desde T-779 hija (29/12/2026) el rango es de 1 minuto: la del propio minuto (con sus segundos de
    /// marcha). Null = sin datos; 0 = parada.
    /// </summary>
    public List<decimal?> MetrosPorMinuto { get; set; } = [];

    /// <summary>
    /// T-1115 · Rangos de corrida (de 1 minuto desde T-779 hija) y paradas, en orden (lo que dibuja el gráfico: un punto por rango, las paradas en
    /// 0). Entre dos segmentos que no se tocan hubo minutos sin datos (la línea se corta).
    /// </summary>
    public List<RangoVelocidadDto> Rangos { get; set; } = [];

    /// <summary>Eje X: el turno completo (inicio y fin programados, o reales si se pasaron).</summary>
    public DateTimeOffset EjeDesde { get; set; }
    public DateTimeOffset EjeHasta { get; set; }

    /// <summary>Velocidad media del turno (la de IndicadoresService): Σ mangas de corrida × metros ÷ Σ minutos de corrida.</summary>
    public decimal? Promedio { get; set; }

    /// <summary>"Ahora" (T-1115): la del último rango de corrida (hoy, el último minuto de corrida) o 0 si lo último es una parada.</summary>
    public decimal? Actual { get; set; }

    /// <summary>
    /// T-1216 · Velocidad esperada (m/min) del tramo de producto VIGENTE (el abierto o el último): mangas objetivo por turno
    /// × metros por manga ÷ minutos del turno de referencia, del snapshot del tramo (<c>VelocidadEsperadaReglas</c>).
    /// 0 = sin referencia (sin producto, sin objetivo o sin metros por manga): no se dibuja raya. Ya no es 670 fijo.
    /// La referencia de cada tramo (escalón en el gráfico) va en <see cref="TramoVelocidadDto.VelocidadEsperada"/>.
    /// </summary>
    public decimal Referencia { get; set; }

    /// <summary>T-1216 · La cuenta de la referencia vigente ("11.200 mangas × 30 m ÷ 480 min = 700 m/min"); null sin referencia.</summary>
    public string? ReferenciaCuenta { get; set; }

    /// <summary>T-1216 · Sin referencia vigente: qué falta ("sin producto", "objetivo de mangas", "metros por manga"...); null si la hay.</summary>
    public string? ReferenciaFalta { get; set; }

    /// <summary>Algún tramo del turno no tiene metros por manga en el parámetro (esos minutos quedan sin dato).</summary>
    public bool FaltaMetraje { get; set; }

    /// <summary>Tramos de producto (para marcar el cambio de producto en el gráfico).</summary>
    public List<TramoVelocidadDto> Tramos { get; set; } = [];

    /// <summary>
    /// T-1143 (P4) · Unidad de la serie, de Promedio y de Actual: "m/min"; en un turno SIN producto (no hay metros por
    /// manga), "mangas/min" (mangas por minuto de corrida, la misma regla de rangos con factor 1) y sin referencia.
    /// </summary>
    public string Unidad { get; set; } = UnidadMetros;

    /// <summary>T-1143 (P4): turno sin producto (la serie va en mangas/min, ver <see cref="Unidad"/>).</summary>
    public bool SinProducto { get; set; }

    /// <summary>
    /// T-1252 · Mínimo para crear una detención (segundos): el umbral efectivo de la cámara oficial de mangas de la línea
    /// (<c>CAM_Camaras.UmbralDetencionSegundos</c> vía <c>DetencionCamaraReglas.UmbralSegundos</c>; vacío o fuera de rango,
    /// 5 min). Con él se marcan las paradas del gráfico (<see cref="RangoVelocidadDto.SuperaUmbral"/>). Null sin cámara.
    /// </summary>
    public int? UmbralDetencionSegundos { get; set; }

    /// <summary>T-1252 · El umbral legible ("5 min", "45 s"); null sin cámara.</summary>
    public string? UmbralDetencionTexto { get; set; }

    /// <summary>T-1252 · La cámara oficial de mangas crea detenciones (si no, una parada larga queda "sin detención registrada").</summary>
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


    public const string UnidadMetros = "m/min";
    public const string UnidadMangas = "mangas/min";
}

/// <summary>T-1115 · Un rango de corrida (1 minuto desde T-779 hija; con T-1115 eran 3 a 5) o una parada de la serie de velocidad.</summary>
public class RangoVelocidadDto
{
    /// <summary>Primer minuto (hora de planta).</summary>
    public DateTimeOffset Desde { get; set; }

    /// <summary>Minutos de reloj que abarca.</summary>
    public int Minutos { get; set; }

    /// <summary>true: parada (minutos con datos y sin marcha), se dibuja en 0.</summary>
    public bool Parada { get; set; }

    /// <summary>m/min del rango: mangas × metros por manga ÷ minutos de corrida (0 en una parada).</summary>
    public decimal MetrosPorMinuto { get; set; }

    public decimal Mangas { get; set; }

    /// <summary>Minutos de corrida (Σ segundos de marcha ÷ 60).</summary>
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


    /// <summary>
    /// T-1252 · Sólo en una parada: su duración estimada en segundos (minutos del segmento × 60 + los segundos sin marcha de
    /// los minutos parciales vecinos, <c>ParadasVelocidadReglas</c>). Null en un rango de corrida.
    /// </summary>
    public int? SegundosParada { get; set; }

    /// <summary>T-1252 · Parada que llega al umbral de detención de la cámara (<see cref="VelocidadTableroDto.UmbralDetencionSegundos"/>).</summary>
    public bool SuperaUmbral { get; set; }

    /// <summary>
    /// T-1252 · Detenciones del turno (<see cref="TableroTurnoDto.Detenciones"/>) que se superponen con esta parada; vacío si no
    /// hay (o si es un rango de corrida). Los minutos que se muestran son los de esas detenciones.
    /// </summary>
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

    /// <summary>T-1216: fin del tramo (hora de planta); null = sigue (tramo vigente).</summary>
    public DateTimeOffset? Hasta { get; set; }

    public string ProductoNombre { get; set; } = string.Empty;
    public decimal? MetrosPorManga { get; set; }

    /// <summary>T-1216: snapshot del objetivo de mangas por turno y de los minutos de referencia del tramo.</summary>
    public int? MangasObjetivoTurno { get; set; }
    public int MinutosTurnoReferencia { get; set; }

    /// <summary>T-1216: velocidad esperada del tramo (m/min, 1 decimal); null si falta objetivo o metros por manga.</summary>
    public decimal? VelocidadEsperada { get; set; }

    /// <summary>T-1216: la cuenta ("11.200 mangas × 30 m ÷ 480 min = 700 m/min"); null si falta un dato.</summary>
    public string? VelocidadEsperadaCuenta { get; set; }

    /// <summary>T-1216: qué falta para la velocidad esperada ("metros por manga"...); null si está completa.</summary>
    public string? VelocidadEsperadaFalta { get; set; }
}

public class DetencionesTipoTableroDto
{
    public List<BarraTipoFallaDto> Barras { get; set; } = [];

    /// <summary>Minutos de detención del turno que cuentan (declaradas que cuentan + pendientes estimadas).</summary>
    public int MinutosTotal { get; set; }

    /// <summary>Minutos pendientes de declaración (desde la parada de cámara hasta el arranque detectado o ahora).</summary>
    public int MinutosPendientes { get; set; }
    public int CantidadPendientes { get; set; }

    /// <summary>Minutos de tipos que no cuentan para indicadores (paradas programadas): aparte del total.</summary>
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

/// <summary>GET api/tablero/turnos (modo gerencial): líneas al alcance y sus turnos de producción del día.</summary>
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

    /// <summary>T-1143 (N1): detalle de falla que declaró el operador.</summary>
    public string? DetalleFallaNombre { get; set; }
    public string OrigenRegistro { get; set; } = string.Empty;

    /// <summary>Suma en indisponibilidad (tipo de falla que cuenta, o sin tipo todavía).</summary>
    public bool Cuenta { get; set; }
    public bool PendienteDeclaracion { get; set; }
    public string Descripcion { get; set; } = string.Empty;

    /// <summary>Pendiente: segundos detectados por la cámara (la misma regla que los minutos pendientes).</summary>
    public int? SegundosDetectados { get; set; }

    /// <summary>Turno automático (D.12): es la continuación de una parada que empezó en el turno anterior.</summary>
    public bool VieneDelTurnoAnterior { get; set; }
}

public class CamaraTableroDto
{
    /// <summary>La línea tiene alguna cámara de conteo habilitada.</summary>
    public bool TieneCamara { get; set; }

    /// <summary>Último dato recibido de las cámaras de conteo de la línea (hora de planta).</summary>
    public DateTimeOffset? UltimoDato { get; set; }

    public int? MinutosDesdeUltimoDato { get; set; }

    /// <summary>Turno abierto y más de 5 min sin datos (como la alerta SIN_DATOS).</summary>
    public bool SinDatos { get; set; }

    /// <summary>Alertas de cámara abiertas de la línea (congelada, sin video, sin datos…).</summary>
    public List<AlertaCamaraDto> Alertas { get; set; } = [];
}

/// <summary>Configuración del tablero (appsettings → sección Tablero).</summary>
public class TableroOpciones
{
    public const string Seccion = "Tablero";

    /// <summary>
    /// T-1251 ajuste · Segundos de marcha mínimos para dibujar la velocidad de un minuto en el gráfico (1 a 60; por defecto 30,
    /// <c>VelocidadVisibleReglas.SegundosMinimosMinutoPorDefecto</c>).
    /// </summary>
    public int SegundosMinimosMinutoVelocidad { get; set; } = Domain.Services.VelocidadVisibleReglas.SegundosMinimosMinutoPorDefecto;

    /// <summary>
    /// T-1253 alertas · Minutos que el cartel de "pérdida de conexión" sigue después de cerrada la SIN_VIDEO (y que junta cortes seguidos
    /// en un solo cartel): así no parpadea con video inestable. Por defecto 2 (<c>AlertaSinVideoReglas.MinutosConVideoPorDefecto</c>).
    /// </summary>
    public int MinutosHisteresisAlertaSinVideo { get; set; } = Domain.Services.AlertaSinVideoReglas.MinutosConVideoPorDefecto;
}
