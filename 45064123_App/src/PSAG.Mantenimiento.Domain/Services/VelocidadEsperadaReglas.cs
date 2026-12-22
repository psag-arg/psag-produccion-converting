using System.Globalization;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>Resultado de <see cref="VelocidadEsperadaReglas.Evaluar"/>.</summary>
/// <param name="MetrosPorMinuto">Velocidad esperada en m/min (1 decimal); null si falta algún dato.</param>
/// <param name="Falta">Qué dato falta ("objetivo de mangas", "metros por manga", "minutos del turno"); null si están todos.</param>
/// <param name="Cuenta">La cuenta visible: "11.200 mangas × 30 m ÷ 480 min = 700 m/min"; null si falta algún dato.</param>
#if PSAG_WEB
internal
#else
public
#endif
sealed record VelocidadEsperada(decimal? MetrosPorMinuto, string? Falta, string? Cuenta)
{
    public bool TieneValor => MetrosPorMinuto != null;
}

/// <summary>
/// T-1216 · Velocidad de marcha ESPERADA de una línea con un producto (reemplaza los 670 m/min fijos del tablero):
/// <code>velocidad esperada (m/min) = mangas objetivo por turno × metros por manga ÷ minutos del turno de referencia</code>
/// Sale de la parametrización línea + producto (PRD_ParametrosLineaProducto: MangasObjetivoTurno y MinutosTurnoReferencia)
/// y del maestro de productos (ABM_ProductosMaestro.MetrosPorManga). En el tablero se usa el SNAPSHOT del tramo de producto
/// (PRD_TurnosProduccionProductos), coherente con el resto de los indicadores. Es calculado: no hay columna.
/// <para><b>Redondeo</b>: a 1 decimal, punto medio hacia arriba (<see cref="MidpointRounding.AwayFromZero"/>); al mostrarse,
/// sin decimales si es entero ("700 m/min") y con uno si no ("638,3 m/min"). Control: TANGO 2 + SH 30 →
/// 11.200 × 30 ÷ 480 = 700 m/min.</para>
/// <para><b>Faltantes</b>: sin objetivo de mangas (null o 0), sin metros por manga (null o 0) o sin minutos de referencia
/// (≤ 0) no hay velocidad esperada (null): nunca se inventa un valor fijo.</para>
/// <para>Es la ÚNICA fórmula: la usan la API (tablero, listado de parámetros) y la Web (preview del formulario de
/// parámetros; el archivo se compila también en la Web, enlazado desde el .csproj, con <c>PSAG_WEB</c> y visibilidad interna).
/// Sólo depende de <c>System</c>.</para>
/// </summary>
#if PSAG_WEB
internal
#else
public
#endif
static class VelocidadEsperadaReglas
{
    /// <summary>Decimales del redondeo de la velocidad esperada.</summary>
    public const int Decimales = 1;

    public const string FaltaObjetivo = "objetivo de mangas";
    public const string FaltaMetros = "metros por manga";
    public const string FaltaMinutos = "minutos del turno";

    /// <summary>Texto del tablero cuando no hay raya de referencia (sin producto, sin objetivo o sin metros por manga).</summary>
    public const string TextoSinReferencia = "sin referencia: falta objetivo o metros por manga";

    /// <summary>Números como en planta (es-AR): punto de miles, coma decimal; fijo, para no depender de la cultura del servidor.</summary>
    private static readonly NumberFormatInfo Formato = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = ",", NegativeSign = "-" };

    /// <summary>mangas × metros ÷ minutos, redondeado a 1 decimal; null si falta algún dato (o no es positivo).</summary>
    public static decimal? MetrosPorMinuto(int? mangasObjetivoTurno, decimal? metrosPorManga, int? minutosTurnoReferencia) =>
        Faltantes(mangasObjetivoTurno, metrosPorManga, minutosTurnoReferencia).Count > 0
            ? null
            : Math.Round(mangasObjetivoTurno!.Value * metrosPorManga!.Value / minutosTurnoReferencia!.Value, Decimales, MidpointRounding.AwayFromZero);

    /// <summary>Valor, qué falta (si falta) y la cuenta visible.</summary>
    public static VelocidadEsperada Evaluar(int? mangasObjetivoTurno, decimal? metrosPorManga, int? minutosTurnoReferencia)
    {
        var faltan = Faltantes(mangasObjetivoTurno, metrosPorManga, minutosTurnoReferencia);
        if (faltan.Count > 0)
            return new VelocidadEsperada(null, string.Join(" y ", faltan), null);
        var valor = MetrosPorMinuto(mangasObjetivoTurno, metrosPorManga, minutosTurnoReferencia)!.Value;
        var cuenta = $"{Numero(mangasObjetivoTurno!.Value)} mangas × {Numero(metrosPorManga!.Value)} m ÷ {Numero(minutosTurnoReferencia!.Value)} min = {Texto(valor)}";
        return new VelocidadEsperada(valor, null, cuenta);
    }

    /// <summary>"700 m/min" o "638,3 m/min".</summary>
    public static string Texto(decimal metrosPorMinuto) => $"{Numero(metrosPorMinuto)} m/min";

    /// <summary>Número con punto de miles y, si no es entero, hasta 2 decimales con coma (30 → "30"; 11200 → "11.200"; 27,5 → "27,5").</summary>
    public static string Numero(decimal valor) =>
        valor == Math.Round(valor) ? valor.ToString("#,0", Formato) : valor.ToString("#,0.##", Formato);

    private static List<string> Faltantes(int? mangas, decimal? metros, int? minutos)
    {
        var faltan = new List<string>(3);
        if (mangas is not > 0) faltan.Add(FaltaObjetivo);
        if (metros is not > 0) faltan.Add(FaltaMetros);
        if (minutos is not > 0) faltan.Add(FaltaMinutos);
        return faltan;
    }
}
