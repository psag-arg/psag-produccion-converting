namespace PSAG.Mantenimiento.Application.DTOs.ConteoCamara;

/// <summary>
/// T-1226 · Control de detenciones de cámara que quedaron abiertas (appsettings de la API, sección
/// <c>ControlDetencionesCamara</c>; lo corre el job de turnos cada minuto). Cierra las que tienen su parada ya cerrada en
/// CAM_Paradas (con ese fin; dudosa si el fin es incierto) y sólo AVISA en el log de las que siguen en curso sin novedades.
/// Alcance hacia atrás con default seguro: no toca lo que había antes de instalar (las detenciones de producción del 21/12
/// en adelante se tratan aparte, ver deploy/T-1226_INSTALAR.md).
/// </summary>
public class ControlDetencionesCamaraOpciones
{
    public const string Seccion = "ControlDetencionesCamara";

    /// <summary>Si corre el control (por defecto sí).</summary>
    public bool Habilitado { get; set; } = true;

    /// <summary>Sólo detenciones con hora de parada en las últimas N horas (por defecto 24; mínimo 1).</summary>
    public int HorasAtras { get; set; } = 24;

    /// <summary>
    /// Sólo cierra detenciones cuya parada cerrada LLEGÓ (CAM_Paradas.FechaHoraCreacion) desde esta hora. Null (por defecto)
    /// = desde que arrancó la API: al instalar no se toca nada de antes. Para tratar las viejas lo decide Emiliano
    /// (por ejemplo "2026-12-21T00:00:00-03:00"), y siempre dentro de <see cref="HorasAtras"/>.
    /// </summary>
    public DateTimeOffset? Desde { get; set; }

    /// <summary>
    /// Una detención en curso (sin parada cerrada) se avisa si lleva más de estos minutos y la cámara no manda datos hace
    /// más de estos minutos, o la cámara vio marcha esa cantidad de minutos después de la parada (por defecto 15). Sólo
    /// log: no se inventa un fin.
    /// </summary>
    public int MinutosSinActualizar { get; set; } = 15;
}

/// <summary>Una detención de cámara en curso que no se actualiza (T-1226): sólo para el log.</summary>
public sealed record AvisoDetencionCamara(long DetencionId, string Codigo, string Motivo);

/// <summary>Resultado de una vuelta del control (T-1226).</summary>
public sealed record ResultadoControlDetencionesCamara(int Cerradas, int Dudosas, IReadOnlyList<AvisoDetencionCamara> SinActualizar)
{
    public static readonly ResultadoControlDetencionesCamara Vacio = new(0, 0, []);
}
