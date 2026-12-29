namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// T-1251 ajuste (29/12/2026) · Qué velocidad por minuto se MUESTRA en el gráfico del tablero: no se dibujan velocidades que la
/// máquina no puede dar. Sólo cálculo/visualización: mangas, segundos de marcha y minutos guardados no se tocan, y la media del
/// turno de los indicadores (Presupuesto vs. real) no cambia. Todas las líneas.
/// <list type="bullet">
/// <item><b>Minuto parcial</b>: un minuto de corrida con menos de <see cref="SegundosMinimosMinutoPorDefecto"/> (30) segundos de marcha
/// no se dibuja como velocidad (pocas mangas divididas por pocos segundos: caso Tango 2 29/12 09:29, 12 s y 6,8 mangas = 1.044 m/min
/// justo antes de una parada). La línea lo salta y se marca con un punto gris "minuto parcial". Configurable en la API
/// (appsettings <c>Tablero:SegundosMinimosMinutoVelocidad</c>).</item>
/// <item><b>Tope</b>: ninguna velocidad mostrada pasa la velocidad máxima de la línea (<c>ABM_Lineas.VelocidadMaximaMetrosMinuto</c>;
/// vacío = <see cref="VelocidadMaximaPorDefecto"/>, 700 m/min). El eje no se estira más que <see cref="TopeEscala"/>.</item>
/// </list>
/// La Web compila este archivo enlazado (como interno), así la regla del eje es una sola.
/// </summary>
#if PSAG_WEB
internal
#else
public
#endif
static class VelocidadVisibleReglas
{
    /// <summary>Segundos de marcha mínimos para dibujar la velocidad de un minuto (menos: minuto parcial).</summary>
    public const int SegundosMinimosMinutoPorDefecto = 30;

    /// <summary>Velocidad máxima de las máquinas (m/min) cuando la línea no tiene una cargada en Maestros → Líneas.</summary>
    public const decimal VelocidadMaximaPorDefecto = 700m;

    /// <summary>Rango admitido para la velocidad máxima cargada en Maestros → Líneas (m/min).</summary>
    public const decimal VelocidadMaximaMinima = 100m;
    public const decimal VelocidadMaximaMaxima = 2000m;

    /// <summary>Velocidad máxima efectiva de la línea: la cargada si está en rango; si no, 700 m/min.</summary>
    public static decimal Maxima(decimal? deLaLinea) =>
        deLaLinea is { } m && m >= VelocidadMaximaMinima && m <= VelocidadMaximaMaxima ? m : VelocidadMaximaPorDefecto;

    /// <summary>Motivo por el que la velocidad máxima cargada no vale, o null (vacío = 700 por defecto).</summary>
    public static string? MotivoMaximaInvalida(decimal? deLaLinea) =>
        deLaLinea is null or (>= VelocidadMaximaMinima and <= VelocidadMaximaMaxima)
            ? null
            : $"La velocidad máxima tiene que estar entre {VelocidadMaximaMinima:0} y {VelocidadMaximaMaxima:0} m/min (vacío = {VelocidadMaximaPorDefecto:0}).";

    /// <summary>Segundos mínimos válidos (1 a 60); fuera de rango, el por defecto.</summary>
    public static int SegundosMinimos(int segundos) => segundos is >= 1 and <= 60 ? segundos : SegundosMinimosMinutoPorDefecto;

    /// <summary>Segundos de marcha de un rango a partir de sus minutos de corrida (Σ SegundosMarcha ÷ 60).</summary>
    public static int SegundosMarcha(decimal minutosCorrida) => (int)Math.Round(minutosCorrida * 60m, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Minuto parcial: un rango de UN minuto con menos de <paramref name="segundosMinimos"/> segundos de marcha (un minuto de
    /// 30 s sí se dibuja). Los rangos más largos (T-1115) no son parciales.
    /// </summary>
    public static bool EsParcial(int minutos, decimal minutosCorrida, int segundosMinimos = SegundosMinimosMinutoPorDefecto) =>
        minutos == 1 && SegundosMarcha(minutosCorrida) < SegundosMinimos(segundosMinimos);

    /// <summary>La velocidad que se muestra: topeada a <paramref name="maxima"/> (null = sin tope, p. ej. en mangas por minuto).</summary>
    public static decimal Topear(decimal velocidad, decimal? maxima) => maxima is { } m && velocidad > m ? m : velocidad;

    public static decimal? Topear(decimal? velocidad, decimal? maxima) => velocidad is { } v ? Topear(v, maxima) : null;

    /// <summary>
    /// Máximo del eje Y con la velocidad máxima de la línea: máximo × 1,1 redondeado hacia arriba a múltiplo de 50 (700 → 800, rayas
    /// cada 200). El eje nunca pasa de esto.
    /// </summary>
    public static decimal TopeEscala(decimal maxima) => Math.Ceiling(maxima * 1.1m / 50m) * 50m;
}
