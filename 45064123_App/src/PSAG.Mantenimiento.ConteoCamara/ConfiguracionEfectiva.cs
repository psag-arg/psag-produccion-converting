using System.Globalization;
using PSAG.Mantenimiento.ConteoCamara.Analisis;

namespace PSAG.Mantenimiento.ConteoCamara;

/// <summary>
/// T-1143: la configuración EFECTIVA de una cámara (ya mezclados appsettings y Maestros), como texto para el log al
/// arrancarla, y las advertencias de una calibración que no va a andar como se espera. Antes el log sólo decía método,
/// detector, ruta, fps y tamaño: no se veía si la cámara miraba el rodillo ni dónde caían las zonas.
/// </summary>
public static class ConfiguracionEfectiva
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// Una línea con todo lo que decide el conteo y las paradas (sin credenciales ni host). T-1217: con
    /// <paramref name="minimo"/>, agrega el mínimo entre mangas que se usa (el del producto, si lo pisa, o el de la cámara).
    /// </summary>
    public static string Texto(OpcionesConteo o, MinimoEntreMangasVivo? minimo = null)
    {
        var f = o.Fuente;
        var comun = $"stream {f.RutaEfectiva}, {f.Fps} fps a {f.AnchoDecodificado}x{f.AltoDecodificado}";
        if (!o.EsMangas && !o.EsBolsones)
            return $"método {o.Metodo}, {comun}, {o.Zonas.Carriles.Count} carriles en {o.Zonas.AnchoImagen}x{o.Zonas.AltoImagen}, " +
                   $"ventana {o.Analisis.SegundosVentana} s, confirmar {o.Analisis.VentanasParaConfirmar}, A {o.Analisis.VentanasParaConfirmarArranque}";

        var m = o.Mangas;
        var a = o.Analisis;
        var paradas = DetectaParadas(o) ? m.DetectorParadas.Trim().ToUpperInvariant() : "no detecta";
        var rodillo = UsaRodillo(o)
            ? $"rodillo {Zona(m.Rodillo!, o)}, gira >= {N(m.UmbralRodilloGira)}, quieto >= {N(m.FraccionRodilloQuieto)}"
            : "SIN rodillo";
        return $"método {o.Metodo}, paradas {paradas}, {comun}, imagen {m.AnchoImagen}x{m.AltoImagen}, " +
               $"mesa {Zona(m.Mesa, o)}, {rodillo}, pasos {N(m.UmbralPasoAlto)}/{N(m.UmbralPasoBajo)}/{N(m.SegundosMinimosEntrePasos)} s, " +
               $"A {a.VentanasParaConfirmarArranque}, E {N(m.FraccionRodilloGiraParaMarcha)}, F {(m.DescontarMangasEnParada ? "sí" : "no")}, " +
               $"ventana {a.SegundosVentana} s, confirmar {a.VentanasParaConfirmar}" +
               (minimo?.Descripcion is { } d ? $", mínimo entre mangas {d}" : "");
    }

    /// <summary>Lo que hay que mirar: paradas por pasos sin rodillo (todas SIN_MANGAS) o zonas fuera de la imagen.</summary>
    public static List<string> Advertencias(OpcionesConteo o)
    {
        var avisos = new List<string>();
        if (!o.EsMangas && !o.EsBolsones)
            return avisos;
        var m = o.Mangas;
        if (DetectaParadas(o) && !UsaRodillo(o))
            avisos.Add("detecta paradas sin rodillo (Mangas:UsarRodillo = false o sin zona Rodillo): no hay paradas tipo PARADA " +
                       "ni regla E, todas salen SIN_MANGAS. Revisar la calibración de Maestros → Cámaras (\"Mirar además un rodillo\").");
        if (FueraDeLaImagen(m.Mesa, m))
            avisos.Add($"la zona de la mesa {R(m.Mesa)} queda fuera de la imagen {m.AnchoImagen}x{m.AltoImagen}: ¿zonas en px de otro tamaño de imagen?");
        if (UsaRodillo(o) && FueraDeLaImagen(m.Rodillo!, m))
            avisos.Add($"la zona del rodillo {R(m.Rodillo!)} queda fuera de la imagen {m.AnchoImagen}x{m.AltoImagen}: ¿zonas en px de otro tamaño de imagen?");
        return avisos;
    }

    private static bool DetectaParadas(OpcionesConteo o) => o.EsMangas && o.DetectaParadas != false;

    private static bool UsaRodillo(OpcionesConteo o) => o.Mangas.UsarRodillo && o.Mangas.Rodillo != null;

    private static bool FueraDeLaImagen(Rectangulo r, OpcionesMangas m) =>
        r.Ancho <= 0 || r.Alto <= 0 || r.X < 0 || r.Y < 0 || r.X + r.Ancho > m.AnchoImagen || r.Y + r.Alto > m.AltoImagen;

    /// <summary>Zona en px de la imagen original y, entre corchetes, en px del cuadro que se analiza.</summary>
    private static string Zona(Rectangulo r, OpcionesConteo o)
    {
        var e = ProcesadorMangas.Escalar(r, o.Mangas, o.Fuente.AnchoDecodificado, o.Fuente.AltoDecodificado);
        return $"{R(r)} [{(e is { } z ? $"{z.X0},{z.Y0}-{z.X1},{z.Y1}" : "vacía")}]";
    }

    private static string R(Rectangulo r) => $"{r.X},{r.Y} {r.Ancho}x{r.Alto}";

    private static string N(double v) => v.ToString("0.##", Inv);
}
