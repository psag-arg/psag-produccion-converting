using PSAG.Mantenimiento.ConteoCamara.Analisis;
using PSAG.Mantenimiento.ConteoCamara.Salida;

namespace PSAG.Mantenimiento.ConteoCamara.Tests;

/// <summary>
/// T-1226 (hija de T-772): de dónde sale el <c>FinIncierto</c> de una parada cerrada con el detector VENTANAS (el productivo)
/// y si la parada cerrada puede llegar con otro identificador que la parada en curso (hipótesis H2).
/// <para>
/// El servicio corta la señal (<c>CortarSenal(final: false)</c>) no sólo cuando se corta el video: también cuando
/// <see cref="RelojCuadros"/> se desfasa más de 3 s del reloj real y re-ancla ("salto en la hora de los cuadros",
/// ServicioConteo.cs) y cuando la imagen se congela 6 s (VigilanteVideo). Si eso pasa con la parada abierta y la línea
/// arranca antes de juntar 2 ventanas detenidas, la parada se cierra con <c>FinIncierto</c> (DetectorParadas.Procesar,
/// rama de la suspendida). Un re-anclado HACIA ATRÁS (el grabador mandó cuadros de golpe) no deja segundos sin señal en
/// los minutos: por eso sólo una parte de los casos de producción tenía segundos sin señal en el minuto del arranque.
/// </para>
/// </summary>
public class ArranqueInciertoTests
{
    private static DetectorParadas Nuevo() =>
        new(new OpcionesAnalisis { VentanasParaConfirmar = 2, VentanasParaConfirmarArranque = 6, SegundosMinimosParada = 20 },
            TipoParada.SIN_MANGAS);

    private static ResultadoVentana V(int i, bool marcha) =>
        Senales.Ventana(i, marcha ? EstadoCarril.MARCHA : EstadoCarril.PARADA);

    private static DateTimeOffset T(int ventana) => Senales.T0.AddSeconds(10 * ventana);

    /// <summary>
    /// Corre la secuencia ('M' marcha, 'P' parada, '|' corte de señal sin perder tiempo: un re-anclado del reloj de los
    /// cuadros). Devuelve las cerradas y los identificadores de las paradas en curso que se mandaron.
    /// </summary>
    private static (List<ParadaDetectada> Cerradas, HashSet<string> IdsEnCurso) Correr(string secuencia)
    {
        var d = Nuevo();
        var cerradas = new List<ParadaDetectada>();
        var ids = new HashSet<string>();
        var i = 0;
        foreach (var c in secuencia)
        {
            if (c == '|')
            {
                if (d.CortarSenal(final: false) is { } p0) cerradas.Add(p0);
                continue;
            }
            if (d.Procesar(V(i++, c == 'M')) is { } p) cerradas.Add(p);
            if (d.Abierta is { } a) ids.Add(ParadaEnCursoLote.Desde("T2-CAM10", a).IdentificadorExterno);
        }
        return (cerradas, ids);
    }

    [Fact]
    public void ReAncladoDuranteLaConfirmacionDelArranque_CierraConFinIncierto_EnLaHoraRealDelArranque_YConElMismoId()
    {
        // marcha | parada 2 min | arranca: a los 30 s de marcha el reloj re-ancla | sigue en marcha
        var (cerradas, ids) = Correr("MMM" + new string('P', 12) + "MMM" + "|" + "MMMMMMMM");

        var p = Assert.Single(cerradas);
        Assert.Equal(T(3), p.Inicio);
        Assert.Equal(T(15), p.Fin);                 // la hora real del arranque (inicio de la marcha)
        Assert.True(p.FinIncierto);                 // ... pero marcada incierta: antes la API dejaba la detención abierta (H1)
        // H2 no: la cerrada tiene el mismo identificador que la que se mandó en curso.
        Assert.Equal(ParadaLote.Desde("T2-CAM10", p).IdentificadorExterno, Assert.Single(ids));
    }

    [Fact]
    public void ReAncladoJustoAntesDelArranque_CierraConFinIncierto_EnElCorte()
    {
        var (cerradas, _) = Correr("MMM" + new string('P', 12) + "|" + "MMMMMMMM");
        var p = Assert.Single(cerradas);
        Assert.Equal((T(3), T(15)), (p.Inicio, p.Fin));
        Assert.True(p.FinIncierto);
    }

    [Fact]
    public void ReAncladoEnMedioDeLaParada_ConLaLineaParada_EsLaMismaParada_SinFinIncierto()
    {
        var (cerradas, ids) = Correr("MMM" + "PPPPPP" + "|" + "PPPPPP" + "MMMMMMM");
        var p = Assert.Single(cerradas);
        Assert.Equal((T(3), T(15)), (p.Inicio, p.Fin));
        Assert.False(p.FinIncierto);
        Assert.Equal(ParadaLote.Desde("T2-CAM10", p).IdentificadorExterno, Assert.Single(ids));
    }

    [Fact]
    public void RelojCuadros_SiLosCuadrosLleganDeGolpe_ReAnclaHaciaAtras_SinHuecoEnElTiempo()
    {
        // Atraso del grabador: los cuadros llegan más rápido que 10 fps (se vacía un buffer). La hora calculada se adelanta
        // al reloj real; a los 3 s re-ancla HACIA ATRÁS: corta la señal pero no queda tiempo sin cubrir (sin SIN_SENAL).
        var ahora = Senales.T0;
        var reloj = new RelojCuadros(10, TimeZoneInfo.CreateCustomTimeZone("P", TimeSpan.FromHours(-3), "P", "P"), () => ahora);
        var horas = new List<(DateTimeOffset Hora, bool Reanclado)>();
        for (var n = 0; n < 60; n++)
        {
            horas.Add(reloj.Siguiente());
            ahora = ahora.AddMilliseconds(40);     // 25 cuadros por segundo reales
        }
        var (hora, _) = horas.First(h => h.Reanclado);
        var anterior = horas[horas.FindIndex(h => h.Reanclado) - 1].Hora;
        Assert.True(hora < anterior);              // vuelve atrás: el minuto queda cubierto (no hay segundos sin señal)
    }
}
