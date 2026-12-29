using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Entities;

/// <summary>
/// Parada detectada por la cámara (T-610), ya cerrada: el servicio la manda cuando la línea vuelve a marcha
/// (o cuando se corta el video, con FinIncierto). Insert-only. No reemplaza a la Detencion: sirve para ver
/// qué paradas no tienen detención cargada.
/// </summary>
public class ParadaCamara
{
    public long ParadaCamaraId { get; set; }

    /// <summary>Cámara que la detectó (la línea sale de ella; T-798 etapa 4).</summary>
    public int CamaraId { get; set; }

    /// <summary>Turno de producción de la hora de inicio (AsegurarTurno). Null si ningún turno de planta cubre la hora.</summary>
    public long? TurnoProduccionId { get; set; }

    public DateTimeOffset FechaHoraInicio { get; set; }
    public DateTimeOffset FechaHoraFin { get; set; }
    public int DuracionSegundos { get; set; }

    public TipoParadaCamara Tipo { get; set; }

    /// <summary>Carriles que no estuvieron en marcha durante la parada, separados por coma (ej.: "1,2,3,4").</summary>
    public string Carriles { get; set; } = string.Empty;

    /// <summary>El servicio arrancó con la línea ya parada: la parada pudo empezar antes.</summary>
    public bool InicioIncierto { get; set; }

    /// <summary>Se cortó el video antes de que la línea arrancara: la parada pudo seguir después.</summary>
    public bool FinIncierto { get; set; }

    /// <summary>Id del servicio (cámara + inicio). Único: un reenvío no duplica.</summary>
    public string IdentificadorExterno { get; set; } = string.Empty;

    /// <summary>
    /// Umbral de detención efectivo de la cámara AL INGRESAR la parada, en segundos (T-784). Snapshot: si después
    /// cambia el umbral (ej.: de 30 s de prueba a 5 min) la parada sigue marcada contra el de ese día. Null en las
    /// paradas anteriores al script 32 (se usa el umbral actual).
    /// </summary>
    public int? UmbralSegundos { get; set; }

    /// <summary>La parada llegó al umbral guardado (las demás son microparadas: no se le piden declarar al operador).</summary>
    public bool? SuperaUmbral { get; set; }

    /// <summary>
    /// T-1253 · Snapshot al ingresarla: true = NO cuenta (ni detención ni microcorte) porque la línea miraba sólo el rodillo y la
    /// parada fue con el rodillo girando (SIN_MANGAS); false = la línea miraba sólo el rodillo y cuenta; null = la línea no lo
    /// tenía tildado (o es anterior al script 50): cuenta, como siempre. Ver <see cref="Services.DetencionSoloRodilloReglas"/>.
    /// </summary>
    public bool? NoCuentaSoloRodillo { get; set; }

    public DateTimeOffset FechaHoraCreacion { get; set; }

    // Navegación
    public virtual Camara Camara { get; set; } = null!;
    public virtual TurnoProduccion? TurnoProduccion { get; set; }
}
