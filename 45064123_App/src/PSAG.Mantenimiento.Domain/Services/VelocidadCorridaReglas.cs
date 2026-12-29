namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>Qué es un segmento de la serie de velocidad: un rango de corrida o una parada (los huecos sin datos no son segmento).</summary>
public enum TipoSegmentoVelocidad
{
    /// <summary>Rango de corrida: un minuto de corrida (T-779 hija, 29/12/2026; con T-1115 eran 3 min, el último de 3 a 5).</summary>
    RANGO = 1,
    /// <summary>Minutos con datos de la cámara y sin segundos de marcha: la línea parada (se dibuja en 0).</summary>
    PARADA = 2
}

/// <summary>
/// Un segmento de la serie de velocidad: un rango de corrida o una parada. Los minutos sin datos (sin fila de la cámara,
/// sin señal, sin producto o sin metros por manga) no forman segmento: dejan un hueco entre dos segmentos.
/// </summary>
/// <param name="Desde">Primer minuto del segmento.</param>
/// <param name="Minutos">Minutos de reloj que abarca (Hasta = Desde + Minutos).</param>
/// <param name="Mangas">Mangas del rango (0 en una parada).</param>
/// <param name="MinutosCorrida">Minutos de corrida del rango: Σ SegundosMarcha ÷ 60 (un minuto parcial cuenta sus segundos).</param>
/// <param name="MetrosPorManga">Metros por manga del tramo de producto del rango (snapshot); null en una parada.</param>
/// <param name="Tramo">Índice del tramo de producto (en la lista que se pasó) del rango; -1 en una parada.</param>
public sealed record SegmentoVelocidad(
    TipoSegmentoVelocidad Tipo, DateTimeOffset Desde, int Minutos, decimal Mangas, decimal MinutosCorrida, decimal? MetrosPorManga, int Tramo)
{
    public DateTimeOffset Hasta => Desde.AddMinutes(Minutos);

    public bool EsParada => Tipo == TipoSegmentoVelocidad.PARADA;

    /// <summary>Metros del rango: mangas × metros por manga (0 en una parada).</summary>
    public decimal Metros => MetrosPorManga is { } m ? Mangas * m : 0m;

    /// <summary>m/min del rango (mangas × metros por manga ÷ minutos de corrida), con un decimal; 0 en una parada.</summary>
    public decimal MetrosPorMinuto => EsParada || MinutosCorrida <= 0 ? 0m : VelocidadCorridaReglas.Redondear(Metros / MinutosCorrida);
}

/// <summary>
/// Resultado del cálculo de velocidad de un período (un turno o los tramos de un turno): los segmentos en orden y los
/// totales de corrida. La media es la ponderada por tiempo: Σ metros de corrida ÷ Σ minutos de corrida (= Σ de los rangos).
/// </summary>
public sealed record VelocidadCorrida(IReadOnlyList<SegmentoVelocidad> Segmentos)
{
    public static readonly VelocidadCorrida Vacia = new([]);

    public IEnumerable<SegmentoVelocidad> Rangos => Segmentos.Where(s => !s.EsParada);

    /// <summary>Mangas de corrida (sólo los minutos con marcha de los tramos con metros por manga).</summary>
    public decimal Mangas => Rangos.Sum(r => r.Mangas);

    public decimal MinutosCorrida => Rangos.Sum(r => r.MinutosCorrida);

    public decimal Metros => Rangos.Sum(r => r.Metros);

    /// <summary>Velocidad media del período (m/min, un decimal): Σ metros ÷ Σ minutos de corrida. Null sin corrida.</summary>
    public decimal? Promedio => MinutosCorrida > 0 ? VelocidadCorridaReglas.Redondear(Metros / MinutosCorrida) : null;

    /// <summary>
    /// "Ahora": la del último segmento con datos. Si es un rango, su velocidad (el último minuto de corrida de la corrida
    /// abierta); si es una parada, 0. Null sin segmentos.
    /// </summary>
    public decimal? Actual => Segmentos.Count == 0 ? null : Segmentos[^1].MetrosPorMinuto;

    /// <summary>
    /// T-1251 ajuste · "Ahora" del gráfico: como <see cref="Actual"/>, pero saltando los minutos parciales del final
    /// (<see cref="VelocidadVisibleReglas.EsParcial"/>): toma el último minuto válido (una parada, 0). Null si no hay ninguno.
    /// </summary>
    public decimal? ActualVisible(int segundosMinimos = VelocidadVisibleReglas.SegundosMinimosMinutoPorDefecto)
    {
        for (var i = Segmentos.Count - 1; i >= 0; i--)
        {
            var s = Segmentos[i];
            if (s.EsParada || !VelocidadVisibleReglas.EsParcial(s.Minutos, s.MinutosCorrida, segundosMinimos))
                return s.MetrosPorMinuto;
        }
        return null;
    }

    /// <summary>Mangas y minutos de corrida de un tramo de producto (por su índice), para los indicadores por tramo.</summary>
    public (decimal Mangas, decimal MinutosCorrida) DelTramo(int tramo)
    {
        var rangos = Rangos.Where(r => r.Tramo == tramo).ToList();
        return (rangos.Sum(r => r.Mangas), rangos.Sum(r => r.MinutosCorrida));
    }

    /// <summary>
    /// Serie minuto a minuto para compatibilidad (índice i = minuto <paramref name="desde"/> + i): cada minuto de un rango
    /// lleva la velocidad de SU RANGO (con rangos de 1 minuto, la de ese minuto de corrida), una parada 0 y un minuto sin datos null.
    /// </summary>
    public IReadOnlyList<decimal?> PorMinuto(DateTimeOffset desde, int cantidad)
    {
        var inicio = TableroIndicadoresReglas.Minuto(desde);
        var serie = new decimal?[Math.Max(0, cantidad)];
        foreach (var s in Segmentos)
        {
            var i0 = (int)Math.Round((s.Desde - inicio).TotalMinutes);
            for (var i = Math.Max(0, i0); i < Math.Min(serie.Length, i0 + s.Minutos); i++)
                serie[i] = s.MetrosPorMinuto;
        }
        return serie;
    }
}

/// <summary>
/// T-1115 · LA velocidad de la línea (m/min), <b>por minuto de corrida</b> (T-779 hija, 29/12/2026: rango de 1 minuto; con
/// T-1115 eran rangos de 3 minutos). Un solo cálculo, puro, que usan el
/// tablero (operador y gerencial: gráfico, "Ahora" y la media), los indicadores del turno, Presupuesto vs. real y los modales.
/// <para>Antes (T-770/T-798) el gráfico era un punto por minuto (mangas del minuto × metros) y la media, Σ mangas ÷ minutos con
/// algo de marcha: el gráfico oscilaba con la cuantización de mangas enteras por minuto (22/23 mangas → 660/690 m/min en
/// SH 30) y los minutos parciales contaban como 60 s.</para>
/// <list type="bullet">
/// <item><b>Minuto de corrida</b>: el que tiene SegundosMarcha &gt; 0 en la cámara oficial de mangas (el mayor entre sus
/// carriles). Cuenta con SUS segundos de marcha (un minuto parcial, al entrar o salir de una parada, aporta lo que corrió):
/// la cámara marca MARCHA sólo las ventanas de 10 s con rodillo girando y alguna manga, y con la parada abierta no cuenta las
/// mangas (regla F), así que las mangas del minuto son las de sus segundos de marcha.</item>
/// <item><b>Corrida</b>: minutos de corrida consecutivos del mismo tramo de producto. La cortan un minuto sin marcha
/// (PARADA/SIN_MANGAS de la cámara: paradas y microcortes), un minuto sin datos (sin fila o sin señal), el cambio de
/// producto (no se mezclan metros por manga) y un tramo sin metros por manga.</item>
/// <item><b>Rangos</b>: dentro de cada corrida, de a <see cref="MinutosRango"/> minutos desde su primer minuto (hoy 1: un
/// rango por minuto de corrida). Con un largo mayor (T-1115 usaba 3), el resto se une al último rango de la corrida y una
/// corrida más corta que el largo es un rango solo: ningún minuto se pierde.</item>
/// <item><b>Velocidad del rango</b> = mangas del rango × metros por manga ÷ minutos de corrida del rango (un minuto parcial
/// divide por sus segundos de marcha ÷ 60).</item>
/// <item><b>Media</b> (<see cref="VelocidadCorrida.Promedio"/>) = Σ mangas de corrida × metros ÷ Σ minutos de corrida
/// (ponderada por tiempo; da lo mismo sumar por rangos o por minutos: no depende del largo del rango).</item>
/// <item><b>"Ahora"</b> (<see cref="VelocidadCorrida.Actual"/>) = la del último rango (el de la corrida en curso) o 0 si lo
/// último es una parada.</item>
/// </list>
/// Se calcula al vuelo desde <c>CAM_ConteosMinuto</c> (no se guarda en ninguna tabla): lo histórico se ve con este cálculo.
/// </summary>
public static class VelocidadCorridaReglas
{
    /// <summary>Largo de un rango de corrida (minutos). T-779 hija (29/12/2026): 1 (por minuto de corrida); T-1115 usaba 3.</summary>
    public const int MinutosRango = 1;

    /// <summary>
    /// Calcula la velocidad entre <paramref name="desde"/> y <paramref name="hasta"/> (tope <see cref="TableroIndicadoresReglas.MinutosMaximosSerie"/>)
    /// con los minutos de la cámara <paramref name="camaraId"/> y los tramos de producto (metros por manga snapshot). El
    /// tramo de un minuto es el que lo cubre al empezar (si ninguno, el que empieza dentro del minuto).
    /// <paramref name="minutosRango"/>: largo del rango (por defecto <see cref="MinutosRango"/>; otro valor sólo para comparar).
    /// </summary>
    public static VelocidadCorrida Calcular(
        IEnumerable<MinutoConteo> minutos, int? camaraId, IReadOnlyList<TramoMetraje> tramos, DateTimeOffset desde, DateTimeOffset hasta,
        int minutosRango = MinutosRango)
    {
        if (camaraId is not { } id)
            return VelocidadCorrida.Vacia;
        var inicio = TableroIndicadoresReglas.Minuto(desde);
        if (hasta <= inicio)
            return VelocidadCorrida.Vacia;
        var cantidad = (int)Math.Min(TableroIndicadoresReglas.MinutosMaximosSerie, Math.Ceiling((hasta - inicio).TotalMinutes));
        var fin = inicio.AddMinutes(cantidad);

        var porMinuto = minutos
            .Where(m => m.CamaraId == id && m.Minuto >= inicio && m.Minuto < fin)
            .GroupBy(m => m.Minuto.UtcTicks)
            .ToDictionary(g => g.Key, g => (
                Mangas: g.Sum(m => m.Cantidad),
                Marcha: Math.Clamp((int)g.Max(m => m.SegundosMarcha), 0, 60),
                SinSenal: (int)g.Min(m => m.SegundosSinSenal)));

        var segmentos = new List<SegmentoVelocidad>();
        var corrida = new List<(DateTimeOffset Minuto, decimal Mangas, int Segundos)>();
        var tramoCorrida = -1;
        DateTimeOffset? paradaDesde = null;
        var paradaMinutos = 0;

        for (var i = 0; i < cantidad; i++)
        {
            var m = inicio.AddMinutes(i);
            var tramo = TramoDelMinuto(tramos, m);
            var metros = tramo >= 0 ? tramos[tramo].MetrosPorManga : null;
            if (!porMinuto.TryGetValue(m.UtcTicks, out var dato) || metros == null)
            {
                CerrarCorrida();
                CerrarParada();
                continue;
            }
            if (dato.Marcha == 0)
            {
                CerrarCorrida();
                // Sin marcha y mayormente sin señal (corte de video, servicio caído): sin datos, no parada.
                if (dato.SinSenal > 30)
                {
                    CerrarParada();
                    continue;
                }
                paradaDesde ??= m;
                paradaMinutos++;
                continue;
            }
            CerrarParada();
            if (corrida.Count > 0 && tramo != tramoCorrida)
                CerrarCorrida();
            tramoCorrida = tramo;
            corrida.Add((m, dato.Mangas, dato.Marcha));
        }
        CerrarCorrida();
        CerrarParada();
        return new VelocidadCorrida(segmentos);

        void CerrarParada()
        {
            if (paradaDesde is { } p)
                segmentos.Add(new SegmentoVelocidad(TipoSegmentoVelocidad.PARADA, p, paradaMinutos, 0m, 0m, null, -1));
            paradaDesde = null;
            paradaMinutos = 0;
        }

        void CerrarCorrida()
        {
            if (corrida.Count == 0)
                return;
            var metros = tramos[tramoCorrida].MetrosPorManga;
            foreach (var (desdeRango, largo) in Rangos(corrida.Count, minutosRango))
            {
                var parte = corrida.Skip(desdeRango).Take(largo).ToList();
                segmentos.Add(new SegmentoVelocidad(TipoSegmentoVelocidad.RANGO, parte[0].Minuto, largo,
                    parte.Sum(x => x.Mangas), parte.Sum(x => x.Segundos) / 60m, metros, tramoCorrida));
            }
            corrida.Clear();
        }
    }

    /// <summary>
    /// Cómo se parte una corrida de <paramref name="minutos"/> minutos en rangos de <paramref name="largoRango"/> (por defecto
    /// <see cref="MinutosRango"/> = 1: un rango por minuto, sin resto). Con un largo mayor: rangos desde el principio y el resto
    /// unido al último; una corrida más corta que el largo es un rango solo. Devuelve (índice del primer minuto, largo) de cada rango.
    /// </summary>
    public static IReadOnlyList<(int Desde, int Largo)> Rangos(int minutos, int largoRango = MinutosRango)
    {
        if (minutos <= 0)
            return [];
        var largo = Math.Max(1, largoRango);
        if (minutos < largo)
            return [(0, minutos)];
        var completos = minutos / largo;
        var rangos = new List<(int, int)>(completos);
        for (var k = 0; k < completos; k++)
            rangos.Add((k * largo, largo));
        var resto = minutos % largo;
        if (resto > 0)
            rangos[^1] = ((completos - 1) * largo, largo + resto);
        return rangos;
    }

    /// <summary>Índice del tramo vigente en el minuto (el que lo cubre al empezar; si ninguno, el que empieza dentro); -1 si ninguno.</summary>
    public static int TramoDelMinuto(IReadOnlyList<TramoMetraje> tramos, DateTimeOffset minuto)
    {
        var vigente = -1;
        for (var i = 0; i < tramos.Count; i++)
        {
            if (tramos[i].Desde <= minuto && tramos[i].Hasta > minuto && (vigente < 0 || tramos[i].Desde >= tramos[vigente].Desde))
                vigente = i;
        }
        if (vigente >= 0)
            return vigente;
        var finMinuto = minuto.AddMinutes(1);
        var dentro = -1;
        for (var i = 0; i < tramos.Count; i++)
        {
            if (tramos[i].Desde > minuto && tramos[i].Desde < finMinuto && (dentro < 0 || tramos[i].Desde < tramos[dentro].Desde))
                dentro = i;
        }
        return dentro;
    }

    internal static decimal Redondear(decimal valor) => Math.Round(valor, 1, MidpointRounding.AwayFromZero);
}
