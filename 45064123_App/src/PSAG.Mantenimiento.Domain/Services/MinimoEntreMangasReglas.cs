using System.Globalization;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>Mínimo entre mangas que usa la cámara y de dónde sale (ver <see cref="MinimoEntreMangasReglas.Efectivo(double, double?)"/>).</summary>
/// <param name="Segundos">Segundos mínimos entre dos mangas: dos pulsos más juntos son la misma manga.</param>
/// <param name="Origen"><see cref="MinimoEntreMangasReglas.OrigenProducto"/> o <see cref="MinimoEntreMangasReglas.OrigenCamara"/>.</param>
#if PSAG_WEB || PSAG_CONTEO
internal
#else
public
#endif
sealed record MinimoEntreMangas(double Segundos, string Origen)
{
    public bool DelProducto => Origen == MinimoEntreMangasReglas.OrigenProducto;
}

/// <summary>
/// T-1217 · Mínimo entre mangas por línea + producto (PRD_ParametrosLineaProducto.SegundosMinimosEntreMangas, script 49).
/// <para>El mínimo de la cámara (calibración de Maestros → Cámaras o appsettings del servicio,
/// <c>Mangas:SegundosMinimosEntrePasos</c>, default 2,0 s) es el estructural y queda como está. Si la línea + producto que
/// está corriendo tiene un mínimo cargado (no vacío y distinto de 0), la cámara usa ése; si está vacío o en 0, el suyo.</para>
/// <para><b>Avisos (sólo avisos, no bloquean)</b>: con el ritmo esperado del producto (segundos por manga = minutos del turno ×
/// 60 ÷ mangas objetivo por turno, la misma base que la velocidad esperada de T-1216):
/// <list type="bullet">
/// <item>mínimo &gt; 80 % del intervalo → "con este mínimo se pueden saltear mangas";</item>
/// <item>mínimo &lt; 25 % del intervalo → "puede contar dos veces la misma manga".</item>
/// </list></para>
/// <para>Es la ÚNICA regla: la usan la API (validación, configuración del servicio), la Web (ayuda y aviso en vivo) y el
/// servicio PSAG_ConteoCamara (valor efectivo en caliente). El archivo se compila enlazado en la Web (<c>PSAG_WEB</c>) y en el
/// servicio (<c>PSAG_CONTEO</c>) con visibilidad interna. Sólo depende de <c>System</c>.</para>
/// </summary>
#if PSAG_WEB || PSAG_CONTEO
internal
#else
public
#endif
static class MinimoEntreMangasReglas
{
    public const string OrigenProducto = "PRODUCTO";
    public const string OrigenCamara = "CAMARA";

    /// <summary>Rango permitido (el mismo que la calibración de la cámara). 0 o vacío = usa el de la cámara.</summary>
    public const double SegundosMinimo = 0.1;
    public const double SegundosMaximo = 60;

    /// <summary>Decimales que guarda la columna (DECIMAL(4,2)).</summary>
    public const int Decimales = 2;

    /// <summary>El de la cámara si ni Maestros ni el appsettings del servicio lo cambian (OpcionesMangas.SegundosMinimosEntrePasos).</summary>
    public const double SegundosCamaraPorDefecto = 2.0;

    /// <summary>Por encima de esta fracción del intervalo esperado entre mangas se pueden saltear mangas.</summary>
    public const double FraccionSaltear = 0.8;

    /// <summary>Por debajo de esta fracción del intervalo esperado una manga puede contar dos veces.</summary>
    public const double FraccionDoble = 0.25;

    public const string TextoSaltear = "con este mínimo se pueden saltear mangas";
    public const string TextoDoble = "puede contar dos veces la misma manga";

    private static readonly NumberFormatInfo Formato = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = ",", NegativeSign = "-" };

    /// <summary>¿El valor del producto pisa al de la cámara? (cargado y distinto de 0).</summary>
    public static bool PisaAlDeLaCamara(double? minimoProducto) => minimoProducto is > 0;

    /// <summary>El mínimo que usa la cámara: el del producto si está cargado (no vacío y ≠ 0); si no, el de la cámara.</summary>
    public static MinimoEntreMangas Efectivo(double minimoCamara, double? minimoProducto) =>
        PisaAlDeLaCamara(minimoProducto)
            ? new MinimoEntreMangas(minimoProducto!.Value, OrigenProducto)
            : new MinimoEntreMangas(minimoCamara, OrigenCamara);

    /// <summary>Igual, con el valor del producto como se guarda (DECIMAL).</summary>
    public static MinimoEntreMangas Efectivo(double minimoCamara, decimal? minimoProducto) =>
        Efectivo(minimoCamara, minimoProducto is { } m ? (double)m : null);

    /// <summary>Por qué el valor del parámetro no es válido; null si está bien (vacío, 0, o de 0,1 a 60 con hasta 2 decimales).</summary>
    public static string? MotivoInvalido(decimal? segundos)
    {
        if (segundos is null or 0) return null;
        if (segundos < (decimal)SegundosMinimo || segundos > (decimal)SegundosMaximo)
            return "Mínimo entre mangas: vacío o 0 (usa el de la cámara), o de 0,1 a 60 s.";
        if (decimal.Round(segundos.Value, Decimales) != segundos.Value)
            return "Mínimo entre mangas: hasta 2 decimales.";
        return null;
    }

    /// <summary>Segundos esperados entre dos mangas = minutos del turno × 60 ÷ mangas objetivo por turno; null si falta un dato.</summary>
    public static double? SegundosPorManga(int? mangasObjetivoTurno, int? minutosTurnoReferencia) =>
        mangasObjetivoTurno is > 0 && minutosTurnoReferencia is > 0
            ? minutosTurnoReferencia.Value * 60.0 / mangasObjetivoTurno.Value
            : null;

    /// <summary>
    /// Aviso por el ritmo del producto (null si está bien o si falta el ritmo): el mínimo pasa del 80 % del intervalo
    /// esperado (se pueden saltear mangas) o es menos del 25 % (puede contar dos veces la misma manga).
    /// </summary>
    public static string? Aviso(double minimoEfectivo, int? mangasObjetivoTurno, int? minutosTurnoReferencia)
    {
        if (minimoEfectivo <= 0 || SegundosPorManga(mangasObjetivoTurno, minutosTurnoReferencia) is not { } intervalo)
            return null;
        var ritmo = $"el producto saca una manga cada {Numero(intervalo)} s ({Numero(60 / intervalo)} mangas/min)";
        if (minimoEfectivo > FraccionSaltear * intervalo)
            return $"Mínimo de {Numero(minimoEfectivo)} s: {TextoSaltear} ({ritmo}; el mínimo pasa del 80 % de eso).";
        if (minimoEfectivo < FraccionDoble * intervalo)
            return $"Mínimo de {Numero(minimoEfectivo)} s: la cámara {TextoDoble} ({ritmo}; el mínimo es menos del 25 % de eso).";
        return null;
    }

    /// <summary>"3,0 s", "1,1 s", "2,25 s".</summary>
    public static string Texto(double segundos) => $"{Numero(segundos)} s";

    /// <summary>Con coma decimal, al menos 1 decimal y hasta 2 (3 → "3,0"; 1.09 → "1,09"; 2.5 → "2,5").</summary>
    public static string Numero(double valor) => Math.Round(valor, 2, MidpointRounding.AwayFromZero).ToString("0.0#", Formato);
}
