using System.Globalization;
using System.Text;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// T-1118: código de catálogo generado desde el nombre. Convención: MAYÚSCULAS, sin acentos ni diacríticos, espacios
/// colapsados y recortado ("  Línea   Ñandú " → "LINEA NANDU"; en catálogos sin espacios, "LINEA-NANDU"), truncado al largo
/// de la columna. Si ya existe (sin distinguir mayúsculas, como Latin1_General_CI_AS), sufijo "-2", "-3"… recortando la
/// base para que el sufijo entre en el largo.
/// </summary>
public static class GeneradorCodigoCatalogo
{
    public const int MaximoSufijo = 9999;

    /// <summary>Base del código desde el nombre; vacía si el nombre no tiene nada utilizable.</summary>
    public static string Base(string? nombre, int largo, bool sinEspacios = false)
    {
        if (string.IsNullOrWhiteSpace(nombre) || largo <= 0)
            return string.Empty;

        var separador = sinEspacios ? '-' : ' ';
        var sb = new StringBuilder(nombre.Length);
        var pendienteSeparador = false;
        foreach (var c in nombre.Normalize(NormalizationForm.FormD))
        {
            var categoria = CharUnicodeInfo.GetUnicodeCategory(c);
            if (categoria is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
                or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)
                continue;   // acentos, caracteres invisibles (espacio de ancho cero) y emojis: no van al código
            // En los catálogos sin espacios el código viaja a otros sistemas (servicio de cámaras): sólo letras y números,
            // lo demás ("T2 / Salida") pasa a ser un separador ("T2-SALIDA").
            if (char.IsWhiteSpace(c) || char.IsControl(c) || (sinEspacios && !char.IsLetterOrDigit(c)))
            {
                pendienteSeparador = sb.Length > 0;
                continue;
            }
            if (pendienteSeparador)
            {
                sb.Append(separador);
                pendienteSeparador = false;
            }
            sb.Append(char.ToUpperInvariant(c));
        }

        return Recortar(sb.ToString().Normalize(NormalizationForm.FormC), largo);
    }

    /// <summary>El candidato número <paramref name="n"/>: la base sola (n = 1) o con "-n", siempre dentro del largo.</summary>
    public static string Candidato(string baseCodigo, int n, int largo)
    {
        if (n <= 1)
            return Recortar(baseCodigo, largo);
        var sufijo = "-" + n.ToString(CultureInfo.InvariantCulture);
        if (sufijo.Length >= largo)
            throw new InvalidOperationException($"El código no admite sufijo: el largo es {largo}.");
        return Recortar(baseCodigo, largo - sufijo.Length) + sufijo;
    }

    /// <summary>Primer candidato libre (base, base-2, base-3…) que no esté en <paramref name="ocupados"/> (sin distinguir mayúsculas).</summary>
    public static string Elegir(string baseCodigo, int largo, IEnumerable<string?> ocupados)
    {
        if (string.IsNullOrEmpty(baseCodigo))
            throw new ArgumentException("Sin base no se genera el código.", nameof(baseCodigo));

        var usados = new HashSet<string>(ocupados.Where(o => o != null).Select(o => o!.Trim()), StringComparer.OrdinalIgnoreCase);
        for (var n = 1; n <= MaximoSufijo; n++)
        {
            var candidato = Candidato(baseCodigo, n, largo);
            if (!usados.Contains(candidato))
                return candidato;
        }
        throw new InvalidOperationException($"No hay código libre para {baseCodigo}.");
    }

    /// <summary>Trunca al largo y saca los separadores que quedan al final (no deja "FUTURA -2").</summary>
    private static string Recortar(string texto, int largo)
    {
        var recortado = texto.Length > largo ? texto[..largo] : texto;
        if (recortado.Length > 0 && char.IsHighSurrogate(recortado[^1]))
            recortado = recortado[..^1];   // no dejar medio carácter
        return recortado.TrimEnd(' ', '-');
    }
}
