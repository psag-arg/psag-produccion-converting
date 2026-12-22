using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>Mínimo entre mangas del producto que está corriendo en una línea (T-1217).</summary>
/// <param name="Segundos">El del parámetro línea + producto vigente; null si no pisa al de la cámara (sin turno abierto,
/// sin producto, sin parámetro vigente, o el parámetro vacío o en 0).</param>
/// <param name="ProductoMaestroId">Producto del tramo vigente (null sin turno abierto o sin producto).</param>
/// <param name="ProductoNombre">Nombre del producto del tramo vigente (para el log del servicio).</param>
public sealed record MinimoProductoCorriendo(decimal? Segundos, int? ProductoMaestroId, string? ProductoNombre)
{
    public static readonly MinimoProductoCorriendo Ninguno = new(null, null, null);
}

/// <summary>
/// T-1217 · Qué cámaras toman el mínimo entre mangas del producto y cuál es ese mínimo. Funciones puras.
/// <list type="bullet">
/// <item><b>Cámaras</b>: las de pasos (PASOS) que cuentan MANGAS. Las de bolsones u otras magnitudes siguen siempre con el
/// suyo (el ritmo de la línea + producto es de mangas; decisión T-1217).</item>
/// <item><b>Producto corriendo</b>: el tramo de producto VIGENTE (no anulado y sin Hasta, <see cref="TurnoProduccionReglas.ProductoVigente"/>)
/// del turno ABIERTO de la línea; su parámetro línea + producto VIGENTE HOY (<see cref="ParametroLineaProductoVigencia"/>),
/// no el snapshot del tramo: una corrección del mínimo rige enseguida.</item>
/// </list>
/// </summary>
public static class MinimoEntreMangasCamara
{
    /// <summary>¿La cámara toma el mínimo del producto? (pasos que cuentan mangas).</summary>
    public static bool Aplica(Camara c) =>
        string.Equals(c.MetodoDeteccion, MetodoDeteccionCamara.Pasos, StringComparison.OrdinalIgnoreCase)
        && string.Equals(c.Magnitud, MagnitudProduccion.Mangas, StringComparison.OrdinalIgnoreCase);

    /// <summary>Mínimo de la calibración de Maestros → Cámaras (Mangas:SegundosMinimosEntrePasos); null si no lo trae (manda el appsettings del servicio).</summary>
    public static double? SegundosCalibracion(Camara c) =>
        CalibracionCamaraReglas.Leer(c.CalibracionJson).Calibracion?.Mangas?.SegundosMinimosEntrePasos;

    /// <summary>
    /// El mínimo del producto que corre en el turno abierto (o <see cref="MinimoProductoCorriendo.Ninguno"/> sin turno).
    /// <paramref name="parametros"/>: los de la línea (o todos); se filtra por línea y producto.
    /// </summary>
    public static MinimoProductoCorriendo DelProductoCorriendo(
        TurnoProduccion? turnoAbierto, IEnumerable<ParametroLineaProducto> parametros, DateOnly hoy)
    {
        if (turnoAbierto is not { EstaAbierto: true })
            return MinimoProductoCorriendo.Ninguno;
        if (TurnoProduccionReglas.ProductoVigente(turnoAbierto.Productos) is not { } tramo)
            return MinimoProductoCorriendo.Ninguno;
        var parametro = ParametroLineaProductoVigencia.Vigente(parametros, turnoAbierto.LineaId, tramo.ProductoMaestroId, hoy);
        var nombre = parametro?.ProductoMaestro?.Nombre ?? tramo.ProductoMaestro?.Nombre;
        var segundos = parametro?.SegundosMinimosEntreMangas is > 0 ? parametro.SegundosMinimosEntreMangas : null;
        return new MinimoProductoCorriendo(segundos, tramo.ProductoMaestroId, nombre);
    }
}
