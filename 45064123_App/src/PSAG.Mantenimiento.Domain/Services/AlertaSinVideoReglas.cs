using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// T-1253 alertas · Cierre de la alerta SIN_VIDEO ("pérdida de conexión de cámara") desde la API y qué se muestra en el tablero.
/// <para>
/// Causa del cartel que no se iba (Tango 1, T1-CAM28, abierta el 24/12 12:30:57): la alerta la abre y la cierra el servicio
/// PSAG_ConteoCamara con su estado en memoria (<c>AlertaSinVideo</c>). Si el servicio (o esa cámara) se reinicia con la alerta
/// abierta, el estado nuevo no la conoce: cuando vuelve el video no manda el cierre (y si arranca sin video abre OTRA con otro
/// inicio) y la abierta queda huérfana para siempre. Lo mismo si el lote del cierre se aparta como rechazado o si la cámara
/// cambia de código (la API identifica la alerta por código + tipo + inicio). La API sólo cerraba sola SIN_DATOS y
/// SIN_CONFIGURACION (al llegar minutos).
/// </para>
/// <list type="bullet">
/// <item><b>Cierre robusto</b>: una SIN_VIDEO abierta se cierra cuando llegan <see cref="MinutosConVideoPorDefecto"/> (2) minutos
/// SEGUIDOS con video (todos sus carriles con <c>SegundosSinSenal</c> &lt;= <see cref="SegundosSinSenalMaximosPorDefecto"/>) que
/// empiezan en o después de su inicio. Fin = el inicio del primero de esos minutos (cuando volvió el video), no "ahora". Un
/// minuto suelto con video (video inestable) no la cierra. No se reabre ni se duplica: una cerrada queda cerrada.</item>
/// <item><b>Tablero sin parpadeo</b>: el cartel se ve con la alerta abierta y, después del cierre, <see cref="MinutosConVideoPorDefecto"/>
/// minutos más (histéresis: si el servicio la cierra con el primer cuadro y la vuelve a abrir enseguida, el cartel no se apaga y
/// prende). Alertas seguidas del mismo tipo en la misma cámara, con menos de ese tiempo entre una y otra, son un solo cartel con el
/// "desde" de la primera.</item>
/// </list>
/// </summary>
public static class AlertaSinVideoReglas
{
    /// <summary>Minutos seguidos con video para cerrar una SIN_VIDEO (y histéresis del cartel).</summary>
    public const int MinutosConVideoPorDefecto = 2;

    /// <summary>Un minuto "tiene video" si ningún carril tuvo más de estos segundos sin señal.</summary>
    public const int SegundosSinSenalMaximosPorDefecto = 30;

    /// <summary>Días máximos hacia atrás que se miran los minutos guardados para cerrar una alerta vieja.</summary>
    public const int DiasMaximosHaciaAtrasPorDefecto = 31;

    /// <summary>El minuto tiene video: todos sus carriles con a lo sumo <paramref name="segundosSinSenalMaximos"/> segundos sin señal.</summary>
    public static bool ConVideo(IEnumerable<MinutoConteo> carriles, int segundosSinSenalMaximos = SegundosSinSenalMaximosPorDefecto) =>
        carriles.All(m => m.SegundosSinSenal <= segundosSinSenalMaximos);

    /// <summary>
    /// Fin de la SIN_VIDEO que empezó en <paramref name="inicio"/>: el inicio del primer minuto de una racha de
    /// <paramref name="minutosSeguidos"/> minutos seguidos con video, que empiezan en o después de <paramref name="inicio"/>. Null si
    /// todavía no hay racha (sigue abierta).
    /// </summary>
    public static DateTimeOffset? FinPorVideo(IEnumerable<MinutoConteo> minutos, DateTimeOffset inicio,
        int minutosSeguidos = MinutosConVideoPorDefecto, int segundosSinSenalMaximos = SegundosSinSenalMaximosPorDefecto)
    {
        var n = Math.Max(1, minutosSeguidos);
        DateTimeOffset? racha = null;
        DateTimeOffset? anterior = null;
        var largo = 0;
        foreach (var g in minutos.Where(m => m.Minuto >= inicio).GroupBy(m => m.Minuto.UtcTicks).OrderBy(g => g.Key))
        {
            var minuto = g.First().Minuto;
            if (!ConVideo(g, segundosSinSenalMaximos))
            {
                racha = null;
                largo = 0;
                anterior = minuto;
                continue;
            }
            if (racha == null || anterior is not { } a || minuto - a != TimeSpan.FromMinutes(1))
            {
                racha = minuto;
                largo = 0;
            }
            largo++;
            anterior = minuto;
            if (largo >= n)
                return racha;
        }
        return null;
    }

    /// <summary>Un cartel de alerta del tablero: la alerta que se muestra y desde cuándo (la primera de su cadena).</summary>
    public sealed record AlertaVisible(AlertaCamara Alerta, DateTimeOffset Desde);

    /// <summary>
    /// Carteles del tablero. Los otros tipos (CONGELADA, SIN_DATOS, SIN_CONFIGURACION): las abiertas, como siempre. SIN_VIDEO: por
    /// cámara, las alertas seguidas con menos de <paramref name="minutosHisteresis"/> entre el fin de una y el inicio de la siguiente
    /// son una cadena; se muestra la última cadena si tiene una abierta o si terminó hace menos de <paramref name="minutosHisteresis"/>,
    /// con el "desde" de su primera alerta.
    /// </summary>
    public static IReadOnlyList<AlertaVisible> Visibles(IEnumerable<AlertaCamara> alertas, DateTimeOffset ahora, int minutosHisteresis = MinutosConVideoPorDefecto)
    {
        var histeresis = TimeSpan.FromMinutes(Math.Max(0, minutosHisteresis));
        var lista = alertas.ToList();
        var resultado = lista
            .Where(a => a.Tipo != TipoAlertaCamara.SIN_VIDEO && a.FechaHoraFin == null)
            .Select(a => new AlertaVisible(a, a.FechaHoraInicio))
            .ToList();
        foreach (var grupo in lista.Where(a => a.Tipo == TipoAlertaCamara.SIN_VIDEO).GroupBy(a => a.CamaraId))
        {
            var cadena = new List<AlertaCamara>();
            DateTimeOffset? finCadena = null;   // null con una abierta en la cadena
            foreach (var a in grupo.OrderBy(a => a.FechaHoraInicio))
            {
                var sigue = cadena.Count > 0 && (finCadena == null || a.FechaHoraInicio - finCadena.Value < histeresis);
                if (!sigue)
                    cadena.Clear();
                var abierta = cadena.Any(x => x.FechaHoraFin == null) || a.FechaHoraFin == null;
                cadena.Add(a);
                finCadena = abierta ? null : cadena.Max(x => x.FechaHoraFin!.Value);
            }
            if (cadena.Count == 0)
                continue;
            if (finCadena == null || ahora - finCadena.Value < histeresis)
                resultado.Add(new AlertaVisible(cadena.FirstOrDefault(x => x.FechaHoraFin == null) ?? cadena[^1], cadena[0].FechaHoraInicio));
        }
        return resultado.OrderByDescending(v => v.Desde).ToList();
    }
}
