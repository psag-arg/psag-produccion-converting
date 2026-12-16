using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// T-1143 (2c) · Solapa "Declaraciones de la línea de otros turnos" de /detenciones/pendientes (sólo lectura): detenciones
/// DECLARADAS (cualquier estado distinto de PENDIENTE_JUSTIFICACION) de las líneas asignadas del usuario, de turnos que no son
/// el actual suyo, por fecha de producción. Por defecto los últimos <see cref="DiasPorDefecto"/> días.
/// </summary>
public static class DeclaracionesLineaReglas
{
    public const int DiasPorDefecto = 30;

    /// <summary>Rango máximo de una consulta (un año).</summary>
    public const int DiasMaximos = 366;

    /// <summary>Tope de filas por consulta (las más nuevas); si hay más, la pantalla lo avisa.</summary>
    public const int FilasMaximas = 500;

    /// <summary>Rango pedido o, lo que falte, el por defecto: hasta = hoy (planta), desde = hasta − 30 días.</summary>
    public static (DateOnly Desde, DateOnly Hasta) Rango(DateOnly? desde, DateOnly? hasta, DateOnly hoy)
    {
        var fin = hasta ?? hoy;
        return (desde ?? fin.AddDays(-DiasPorDefecto), fin);
    }

    /// <summary>Motivo por el que el rango no sirve; null si está bien.</summary>
    public static string? MotivoRangoInvalido(DateOnly desde, DateOnly hasta) =>
        desde > hasta ? "La fecha \"desde\" no puede ser posterior a \"hasta\"."
        : hasta.DayNumber - desde.DayNumber > DiasMaximos ? $"Elegí un rango de hasta {DiasMaximos} días."
        : null;

    /// <summary>Entra en la solapa: declarada, de una línea suya y de un turno que no es el actual del usuario.</summary>
    public static bool Entra(EstadoDetencion estado, int lineaId, long turnoProduccionId, IReadOnlyCollection<int> lineasAsignadas, long? turnoActualId) =>
        estado != EstadoDetencion.PENDIENTE_JUSTIFICACION && lineasAsignadas.Contains(lineaId) && turnoProduccionId != turnoActualId;
}
