using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>T-1252 · Intervalo de una detención registrada del turno, para cruzarla con las paradas del gráfico de velocidad.</summary>
/// <param name="DetencionId">La detención (DET_Detenciones).</param>
/// <param name="Desde">Hora de parada.</param>
/// <param name="Hasta">Arranque (declarado, o el que vio la cámara; si sigue parada, hasta ahora / el fin del turno).</param>
/// <param name="DeCamara">La creó la cámara (OrigenRegistro CAMARA): la cámara ya decidió, al segundo, que llegó al umbral.</param>
public sealed record DetencionEnGrafico(long DetencionId, DateTimeOffset Desde, DateTimeOffset Hasta, bool DeCamara);

/// <summary>T-1253 · Una parada registrada de la cámara (CAM_Paradas) y si cuenta (<see cref="DetencionSoloRodilloReglas.Cuenta"/>).</summary>
public sealed record ParadaCamaraEnGrafico(DateTimeOffset Desde, DateTimeOffset Hasta, bool Cuenta);

/// <summary>
/// T-1252 · Una parada del gráfico de velocidad (un segmento PARADA de <see cref="VelocidadCorrida"/>) con su duración y las
/// detenciones registradas que se superponen.
/// </summary>
/// <param name="Desde">Inicio estimado de la parada (el segmento más los segundos sin marcha del minuto parcial anterior).</param>
/// <param name="Hasta">Fin estimado (el segmento más los segundos sin marcha del minuto parcial siguiente).</param>
/// <param name="Segundos">Duración estimada de la parada: minutos del segmento × 60 + segundos sin marcha de los minutos parciales vecinos.</param>
/// <param name="SuperaUmbral"><paramref name="Segundos"/> llega al umbral de detención de la cámara (inclusive).</param>
/// <param name="DetencionIds">Detenciones del turno que se superponen con la parada (ver <see cref="ParadasVelocidadReglas.Paradas"/>).</param>
/// <param name="NoCuenta">T-1253: todas las paradas de cámara que tapa son de rodillo girando en una línea que mira sólo el rodillo:
/// no se marca por duración (sólo si tiene una detención de cámara).</param>
public sealed record ParadaEnGrafico(DateTimeOffset Desde, DateTimeOffset Hasta, int Segundos, bool SuperaUmbral, IReadOnlyList<long> DetencionIds, bool NoCuenta = false)
{
    /// <summary>Se marca en el gráfico (minutos al pasar el mouse, clic a sus detenciones): llega al umbral o tiene una detención de cámara.</summary>
    public bool Marcada => SuperaUmbral || DetencionIds.Count > 0;
}

/// <summary>
/// T-1252 · Las paradas del gráfico de velocidad que llegan al mínimo para crear una detención (el umbral de la cámara
/// oficial de mangas, <see cref="DetencionCamaraReglas.UmbralSegundos(Camara)"/>; NO fijo en el código) y las detenciones
/// registradas de ese tramo. Funciones puras.
/// <list type="bullet">
/// <item><b>Duración</b>: el gráfico va por minuto; una parada son los minutos SIN marcha. El minuto en que para y el minuto
/// en que arranca son minutos de corrida parciales: sus segundos sin marcha (60 − segundos de marcha) también son parada, así
/// que se suman (una parada de cámara de 5:10 queda como 4 minutos enteros + 40 s + 30 s, no como 4 min).</item>
/// <item><b>Marcada</b> si esa duración llega al umbral (inclusive, como <see cref="DetencionCamaraReglas.SuperaUmbral(DateTimeOffset, DateTimeOffset, int)"/>),
/// o si se superpone con una detención creada por la cámara (la cámara mide al segundo: si la creó, llegó al umbral aunque
/// el redondeo por minuto del gráfico quede un poco abajo).</item>
/// <item><b>Detenciones</b>: las del turno cuyo intervalo (parada → arranque) se superpone con la parada. Una parada que no
/// llega al umbral sólo se cruza con detenciones de cámara (una manual larga no marca cada microcorte que tape).</item>
/// </list>
/// </summary>
public static class ParadasVelocidadReglas
{
    /// <summary>
    /// Intervalo de la detención para el cruce, o null sin hora de parada (una cargada sólo con minutos no se ubica en el
    /// gráfico). Fin: el arranque declarado; si no, el que detectó la cámara; si no, la pendiente que sigue parada cuenta hasta
    /// <paramref name="hastaSiSigueParada"/> (<see cref="DetencionCamaraReglas.HastaSiSigueParada"/>, la misma regla que sus
    /// segundos detectados) y la declarada sin horas, sus minutos efectivos desde la parada.
    /// </summary>
    public static DetencionEnGrafico? Intervalo(Detencion detencion, DateTimeOffset hastaSiSigueParada)
    {
        if (detencion.FechaHoraParada is not { } parada)
            return null;
        var hasta = detencion.FechaHoraArranque
                    ?? detencion.FechaHoraArranqueDetectada
                    ?? (detencion.EsPendienteDeclaracion ? hastaSiSigueParada : parada.AddMinutes(Math.Max(1, detencion.MinutosEfectivos)));
        return new DetencionEnGrafico(detencion.DetencionId, parada, hasta, detencion.OrigenRegistro == OrigenRegistroDetencion.CAMARA);
    }

    /// <summary>Segundos sin marcha de un rango de corrida de 1 minuto (60 − segundos de marcha); 0 si el rango es más largo.</summary>
    public static int SegundosSinMarcha(SegmentoVelocidad rango) =>
        rango.EsParada || rango.Minutos != 1 ? 0 : Math.Clamp(60 - (int)Math.Round(rango.MinutosCorrida * 60m, MidpointRounding.AwayFromZero), 0, 60);

    /// <summary>
    /// Una entrada por cada segmento PARADA de <paramref name="segmentos"/> (en el mismo orden), con su duración estimada, si
    /// llega a <paramref name="umbralSegundos"/> (fuera de rango, el por defecto: <see cref="DetencionCamaraReglas.UmbralSegundosValido"/>)
    /// y las detenciones que se superponen.
    /// T-1253: con <paramref name="paradasCamara"/>, una parada del gráfico que sólo se superpone con paradas de cámara que no cuentan
    /// (rodillo girando en una línea que mira sólo el rodillo) no llega al umbral (no es detención ni se marca por duración). Sin
    /// paradas de cámara que la tapen (p. ej. una en curso), se mira sólo la duración, como antes.
    /// </summary>
    public static IReadOnlyList<ParadaEnGrafico> Paradas(
        IReadOnlyList<SegmentoVelocidad> segmentos, int umbralSegundos, IEnumerable<DetencionEnGrafico> detenciones,
        IEnumerable<ParadaCamaraEnGrafico>? paradasCamara = null)
    {
        var umbral = DetencionCamaraReglas.UmbralSegundosValido(umbralSegundos);
        var dets = detenciones.Where(d => d.Hasta > d.Desde).OrderBy(d => d.Desde).ToList();
        var camara = (paradasCamara ?? []).Where(p => p.Hasta > p.Desde).ToList();
        var paradas = new List<ParadaEnGrafico>();
        for (var i = 0; i < segmentos.Count; i++)
        {
            var s = segmentos[i];
            if (!s.EsParada)
                continue;
            var antes = i > 0 && segmentos[i - 1] is { EsParada: false } a && a.Hasta == s.Desde ? SegundosSinMarcha(a) : 0;
            var despues = i + 1 < segmentos.Count && segmentos[i + 1] is { EsParada: false } b && b.Desde == s.Hasta ? SegundosSinMarcha(b) : 0;
            var desde = s.Desde.AddSeconds(-antes);
            var hasta = s.Hasta.AddSeconds(despues);
            var segundos = s.Minutos * 60 + antes + despues;
            var tapadas = camara.Where(p => p.Desde < hasta && p.Hasta > desde).ToList();
            var noCuenta = tapadas.Count > 0 && tapadas.All(p => !p.Cuenta);
            var supera = !noCuenta && segundos >= umbral;
            var ids = dets
                .Where(d => d.Desde < hasta && d.Hasta > desde && (supera || d.DeCamara))
                .Select(d => d.DetencionId)
                .Distinct()
                .ToList();
            paradas.Add(new ParadaEnGrafico(desde, hasta, segundos, supera, ids, noCuenta));
        }
        return paradas;
    }
}
