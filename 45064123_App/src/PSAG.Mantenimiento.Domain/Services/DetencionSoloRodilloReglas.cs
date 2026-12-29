using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// T-1253 · "Detenciones: mirar solo el rodillo" (tilde por LÍNEA en Maestros → Líneas, <see cref="Linea.DetencionSoloRodilloDesde"/>).
/// <list type="bullet">
/// <item><b>Tilde en SÍ</b>: con el rodillo girando no hay detención ni microcorte, dure lo que dure y aunque no pasen mangas: una
/// parada de cámara <see cref="TipoParadaCamara.SIN_MANGAS"/> no cuenta. Con el rodillo parado (<see cref="TipoParadaCamara.PARADA"/>)
/// sí, y el umbral de la cámara (<see cref="DetencionCamaraReglas.UmbralSegundos(Camara)"/>) decide si es detención o microcorte.</item>
/// <item><b>Tilde en NO</b> (null): como siempre, PARADA y SIN_MANGAS cuentan igual.</item>
/// <item><b>Desde cuándo</b>: la regla vale sólo para las paradas que EMPEZARON en o después del instante en que se tildó; lo anterior
/// se ve igual que antes.</item>
/// <item><b>Snapshot</b>: la ingesta guarda en cada parada si cuenta (<see cref="ParadaCamara.NoCuentaSoloRodillo"/>), como la marca de
/// umbral (T-784). Destildar o volver a tildar después no cambia cómo se ven las paradas ya registradas; las detenciones creadas
/// tampoco se tocan (insert-only).</item>
/// </list>
/// La cámara sigue mandando y registrando TODAS las paradas (CAM_Paradas): la regla sólo decide qué cuenta. Funciones puras.
/// </summary>
public static class DetencionSoloRodilloReglas
{
    public const string TextoTilde = "Detenciones: mirar solo el rodillo";

    public const string TextoAyuda =
        "Con el rodillo girando no hay detención ni microcorte aunque no pasen mangas. Usar solo si la cámara de la línea mira el rodillo.";

    /// <summary>
    /// La parada NO cuenta (ni detención ni microcorte): la línea mira sólo el rodillo desde <paramref name="soloRodilloDesde"/>, la
    /// parada empezó en o después de ese instante y fue con el rodillo girando (SIN_MANGAS).
    /// </summary>
    public static bool NoCuenta(DateTimeOffset? soloRodilloDesde, TipoParadaCamara tipo, DateTimeOffset inicio) =>
        soloRodilloDesde is { } desde && inicio >= desde && tipo == TipoParadaCamara.SIN_MANGAS;

    /// <summary>
    /// Marca que guarda la ingesta en <see cref="ParadaCamara.NoCuentaSoloRodillo"/>: null si la línea no mira sólo el rodillo (o la
    /// parada es anterior al tilde: como siempre), true si no cuenta, false si la línea mira sólo el rodillo y la parada cuenta.
    /// </summary>
    public static bool? MarcaAlIngresar(DateTimeOffset? soloRodilloDesde, TipoParadaCamara tipo, DateTimeOffset inicio) =>
        soloRodilloDesde is { } desde && inicio >= desde ? NoCuenta(soloRodilloDesde, tipo, inicio) : null;

    /// <summary>La parada registrada cuenta (detención o microcorte). Las anteriores a T-1253 (marca null) cuentan siempre.</summary>
    public static bool Cuenta(ParadaCamara parada) => parada.NoCuentaSoloRodillo != true;

    /// <summary>Microcorte: parada que cuenta y no llegó al umbral (<see cref="DetencionCamaraReglas.SuperaUmbral(ParadaCamara)"/>).</summary>
    public static bool EsMicrocorte(ParadaCamara parada) => Cuenta(parada) && !DetencionCamaraReglas.SuperaUmbral(parada);

    /// <summary>Parada "real" (llegó al umbral) que cuenta.</summary>
    public static bool EsDetencion(ParadaCamara parada) => Cuenta(parada) && DetencionCamaraReglas.SuperaUmbral(parada);

    /// <summary>
    /// Valor a guardar al editar la línea en Maestros: tildado conserva la fecha que ya tenía (o pone <paramref name="ahora"/> si
    /// recién se tilda); destildado, null. <paramref name="tildado"/> null = el pedido no lo trae: no cambia.
    /// </summary>
    public static DateTimeOffset? DesdeAlGuardar(bool? tildado, DateTimeOffset? actual, DateTimeOffset ahora) => tildado switch
    {
        null => actual,
        true => actual ?? ahora,
        false => null
    };

    /// <summary>
    /// Aviso (no bloquea) de Maestros → Líneas para una línea con el tilde: la regla depende de que la cámara que detecta las paradas
    /// distinga PARADA (rodillo quieto) de SIN_MANGAS. Si ninguna cámara activa y habilitada de la línea detecta paradas, o alguna lo
    /// hace por pasos con la calibración de Maestros sin rodillo (<see cref="CalibracionPasos.UsarRodillo"/> en false), todas sus
    /// paradas salen SIN_MANGAS y con el tilde no habría ninguna detención. Null si no hay nada que avisar.
    /// </summary>
    public static string? AvisoSinRodillo(IEnumerable<Camara> camarasDeLaLinea)
    {
        var detectan = camarasDeLaLinea.Where(c => c.Activo && c.Habilitada && c.DetectaParadas).ToList();
        if (detectan.Count == 0)
            return "La línea no tiene una cámara habilitada que detecte paradas: el tilde no tiene efecto hasta que la tenga.";
        var sinRodillo = detectan
            .Where(c => c.MetodoDeteccion == MetodoDeteccionCamara.Pasos
                        && CalibracionCamaraReglas.Leer(c.CalibracionJson).Calibracion?.Mangas?.UsarRodillo == false)
            .Select(c => c.Codigo)
            .ToList();
        return sinRodillo.Count == 0
            ? null
            : $"La cámara {string.Join(", ", sinRodillo)} no mira el rodillo (Maestros → Cámaras, calibración): no se podrá detectar " +
              "si el rodillo para y, con este tilde, sus paradas (todas \"sin mangas\") no van a contar.";
    }
}
