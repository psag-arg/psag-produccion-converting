namespace PSAG.Mantenimiento.Web.Shared;

/// <summary>
/// T-1253 · Textos del tilde "Detenciones: mirar solo el rodillo" de Maestros → Líneas. Son los mismos de la regla del Domain
/// (<c>DetencionSoloRodilloReglas</c>; la Web no referencia el Domain): un test de la Web los compara.
/// </summary>
public static class SoloRodilloUi
{
    public const string TextoTilde = "Detenciones: mirar solo el rodillo";

    public const string TextoAyuda =
        "Con el rodillo girando no hay detención ni microcorte aunque no pasen mangas. Usar solo si la cámara de la línea mira el rodillo.";
}
