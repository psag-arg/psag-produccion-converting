using System.Text.Json;
using System.Text.Json.Serialization;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// Calibración del análisis de video de una cámara (CAM_Camaras.CalibracionJson, script 46). Tiene la misma forma que
/// una entrada de <c>ConteoCamara:Camaras</c> del appsettings del servicio PSAG_ConteoCamara (Fuente, Analisis, Mangas,
/// Zonas, Vigilancia), pero sólo con lo que se calibra: nada de credenciales, rutas de archivos, ffmpeg ni API.
/// Todo es opcional: lo que no se carga queda con el valor por defecto del servicio (o el de su appsettings).
/// </summary>
public sealed class CalibracionCamara
{
    public CalibracionFuente? Fuente { get; set; }
    public CalibracionAnalisis? Analisis { get; set; }

    /// <summary>Método PASOS (mangas, bolsones, paquetes): zona por donde pasan y rodillo.</summary>
    public CalibracionPasos? Mangas { get; set; }

    /// <summary>Método CARRILES (rollos a la salida de la cortadora): un punto por carril.</summary>
    public CalibracionCarriles? Zonas { get; set; }

    public CalibracionVigilancia? Vigilancia { get; set; }

    [JsonIgnore]
    public bool EstaVacia => Fuente == null && Analisis == null && Mangas == null && Zonas == null && Vigilancia == null;
}

public sealed class CalibracionFuente
{
    public int? Fps { get; set; }
    public int? AnchoDecodificado { get; set; }
    public int? AltoDecodificado { get; set; }
}

public sealed class CalibracionAnalisis
{
    public int? SegundosVentana { get; set; }
    public double? FrecuenciaNominalHz { get; set; }
    public double? FraccionMinimaNominal { get; set; }
    public double? AmplitudMinima { get; set; }
    public int? VentanasParaConfirmar { get; set; }
    public int? VentanasParaConfirmarArranque { get; set; }
    public int? SegundosMinimosParada { get; set; }
}

/// <summary>Rectángulo en px de la imagen original de la cámara.</summary>
public sealed class CalibracionRectangulo
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Ancho { get; set; }
    public int Alto { get; set; }
}

public sealed class CalibracionPasos
{
    public int? AnchoImagen { get; set; }
    public int? AltoImagen { get; set; }
    public CalibracionRectangulo? Mesa { get; set; }
    public CalibracionRectangulo? Rodillo { get; set; }
    public bool? UsarRodillo { get; set; }
    public double? UmbralPasoAlto { get; set; }
    public double? UmbralPasoBajo { get; set; }
    public double? SegundosMinimosEntrePasos { get; set; }
    public double? UmbralRodilloGira { get; set; }
    public double? FraccionRodilloQuieto { get; set; }
    public double? FraccionRodilloGiraParaMarcha { get; set; }
    public bool? DescontarMangasEnParada { get; set; }
    public string? DetectorParadas { get; set; }
    public double? SegundosSinMangasParaParada { get; set; }
    public int? MangasParaReanudar { get; set; }
    public double? SegundosRodilloQuietoParaParada { get; set; }
}

public sealed class CalibracionCarriles
{
    public int? AnchoImagen { get; set; }
    public int? AltoImagen { get; set; }
    public List<CalibracionCarril>? Carriles { get; set; }
}

public sealed class CalibracionCarril
{
    public int Carril { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Lado { get; set; } = 32;
}

public sealed class CalibracionVigilancia
{
    public double? SegundosCongelado { get; set; }
    public int? SegundosSinVideoParaAlerta { get; set; }
}

/// <summary>
/// Reglas de la calibración (funciones puras): lectura estricta del JSON (una clave desconocida es un error, así no
/// entra nada que el servicio no espera) y rangos. Las mismas reglas las aplica el servicio antes de usarla.
/// </summary>
public static class CalibracionCamaraReglas
{
    /// <summary>Detectores de paradas de la cámara de pasos (Mangas:DetectorParadas del servicio, T-804).</summary>
    public static readonly IReadOnlyList<string> DetectoresParadas = ["VENTANAS", "MANGAS"];

    public static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        MaxDepth = 8
    };

    /// <summary>JSON compacto, sin nulos (null si la calibración está vacía).</summary>
    public static string? Serializar(CalibracionCamara? c) =>
        c == null || c.EstaVacia ? null : JsonSerializer.Serialize(c, Json);

    /// <summary>Lee el JSON guardado. Null si está vacío; error con el motivo si no es una calibración válida.</summary>
    public static (CalibracionCamara? Calibracion, string? Error) Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return (null, null);
        if (json.Length > Entities.Camara.LargoCalibracion)
            return (null, $"La calibración admite hasta {Entities.Camara.LargoCalibracion} caracteres.");
        try
        {
            var c = JsonSerializer.Deserialize<CalibracionCamara>(json, Json);
            return c == null || c.EstaVacia ? (null, null) : (c, null);
        }
        catch (JsonException ex)
        {
            return (null, "La calibración no es válida: " + (ex.Message.Split(". ").FirstOrDefault() ?? ex.Message) + ".");
        }
    }

    /// <summary>
    /// Motivo por el que la calibración no se puede guardar (o null). <paramref name="metodo"/> es el método de
    /// detección de la cámara (CARRILES o PASOS): la calibración tiene que ser del mismo método.
    /// </summary>
    public static string? MotivoInvalida(CalibracionCamara? c, string? metodo, int? cantidadCarriles)
    {
        if (c == null || c.EstaVacia)
            return null;
        if (metodo == null)
            return "Para calibrar, la cámara tiene que contar o detectar paradas (con método CARRILES o PASOS).";
        if (metodo == MetodoDeteccionCamara.Carriles && c.Mangas != null)
            return "La cámara es de CARRILES: la calibración no lleva zona de pasos (Mangas).";
        if (metodo == MetodoDeteccionCamara.Pasos && c.Zonas != null)
            return "La cámara es de PASOS: la calibración no lleva carriles (Zonas).";

        if (c.Fuente is { } f)
        {
            if (Fuera(f.Fps, 1, 30)) return "Cuadros por segundo: de 1 a 30.";
            if (Fuera(f.AnchoDecodificado, 64, 3840)) return "Ancho de análisis: de 64 a 3840 px.";
            if (Fuera(f.AltoDecodificado, 64, 2160)) return "Alto de análisis: de 64 a 2160 px.";
        }
        if (c.Analisis is { } a)
        {
            if (Fuera(a.SegundosVentana, 2, 60)) return "Ventana de análisis: de 2 a 60 s.";
            if (Fuera(a.FrecuenciaNominalHz, 0.1, 10)) return "Frecuencia nominal: de 0,1 a 10 por segundo.";
            if (Fuera(a.FraccionMinimaNominal, 0, 1)) return "Fracción mínima de la nominal: de 0 a 1.";
            if (Fuera(a.AmplitudMinima, 0, 255)) return "Amplitud mínima: de 0 a 255.";
            if (Fuera(a.VentanasParaConfirmar, 1, 30)) return "Ventanas para confirmar: de 1 a 30.";
            if (Fuera(a.VentanasParaConfirmarArranque, 0, 60)) return "Ventanas para confirmar el arranque: de 0 a 60.";
            if (Fuera(a.SegundosMinimosParada, 0, 3600)) return "Parada mínima: de 0 a 3600 s.";
        }
        if (c.Mangas is { } p)
        {
            if (Fuera(p.AnchoImagen, 64, 8000) || Fuera(p.AltoImagen, 64, 8000)) return "Tamaño de la imagen: de 64 a 8000 px.";
            var ancho = p.AnchoImagen ?? 2560;
            var alto = p.AltoImagen ?? 1440;
            if (MotivoRectangulo(p.Mesa, "La zona de pasos", ancho, alto) is { } m1) return m1;
            if (MotivoRectangulo(p.Rodillo, "La zona del rodillo", ancho, alto) is { } m2) return m2;
            if (Fuera(p.UmbralPasoAlto, 0.5, 255) || Fuera(p.UmbralPasoBajo, 0, 255)) return "Umbrales de paso: de 0 a 255.";
            if (p.UmbralPasoAlto is { } alto2 && p.UmbralPasoBajo is { } bajo && bajo >= alto2)
                return "El umbral bajo de paso tiene que ser menor que el alto.";
            if (Fuera(p.SegundosMinimosEntrePasos, 0.1, 60)) return "Mínimo entre pasos: de 0,1 a 60 s.";
            if (Fuera(p.UmbralRodilloGira, 0, 255)) return "Umbral del rodillo: de 0 a 255.";
            if (Fuera(p.FraccionRodilloQuieto, 0, 1) || Fuera(p.FraccionRodilloGiraParaMarcha, 0, 1))
                return "Las fracciones del rodillo van de 0 a 1.";
            if (p.DetectorParadas != null && !DetectoresParadas.Contains(p.DetectorParadas.Trim().ToUpperInvariant()))
                return "Detector de paradas: VENTANAS o MANGAS.";
            if (Fuera(p.SegundosSinMangasParaParada, 1, 600)) return "Segundos sin pasos para parada: de 1 a 600.";
            if (Fuera(p.MangasParaReanudar, 1, 20)) return "Pasos para reanudar: de 1 a 20.";
            if (Fuera(p.SegundosRodilloQuietoParaParada, 1, 600)) return "Segundos con el rodillo quieto: de 1 a 600.";
        }
        if (c.Zonas is { } z)
        {
            if (Fuera(z.AnchoImagen, 64, 8000) || Fuera(z.AltoImagen, 64, 8000)) return "Tamaño de la imagen: de 64 a 8000 px.";
            var ancho = z.AnchoImagen ?? 2560;
            var alto = z.AltoImagen ?? 1920;
            if (z.Carriles is { } carriles)
            {
                if (carriles.Count is < 1 or > CamaraReglas.CarrilesMaximo)
                    return $"Hace falta de 1 a {CamaraReglas.CarrilesMaximo} carriles.";
                if (carriles.Select(k => k.Carril).Distinct().Count() != carriles.Count)
                    return "Hay dos carriles con el mismo número.";
                foreach (var k in carriles)
                {
                    if (k.Carril is < 1 or > CamaraReglas.CarrilesMaximo) return $"Los carriles se numeran de 1 a {CamaraReglas.CarrilesMaximo}.";
                    if (k.Lado is < 4 or > 512) return $"Carril {k.Carril}: el lado va de 4 a 512 px.";
                    if (k.X - k.Lado / 2 < 0 || k.Y - k.Lado / 2 < 0 || k.X + k.Lado / 2 > ancho || k.Y + k.Lado / 2 > alto)
                        return $"Carril {k.Carril}: el punto queda fuera de la imagen ({ancho}x{alto}).";
                }
                if (cantidadCarriles is { } n && n != carriles.Count)
                    return $"La cámara dice {n} carriles y la calibración tiene {carriles.Count}.";
            }
        }
        if (c.Vigilancia is { } v)
        {
            if (Fuera(v.SegundosCongelado, 1, 600)) return "Segundos de imagen congelada: de 1 a 600.";
            if (Fuera(v.SegundosSinVideoParaAlerta, 10, 3600)) return "Segundos sin video para la alerta: de 10 a 3600.";
        }
        return null;
    }

    /// <summary>
    /// Aviso (no bloquea el guardado) de una cámara que detecta paradas por pasos con la calibración de Maestros sin
    /// rodillo (T-1143): no hay paradas tipo PARADA ni regla E; todas salen SIN_MANGAS. Null si no corresponde.
    /// </summary>
    public static string? AvisoSinRodillo(CalibracionCamara? c, string? metodo, bool detectaParadas) =>
        detectaParadas && metodo == MetodoDeteccionCamara.Pasos && c?.Mangas?.UsarRodillo == false
            ? "La calibración no mira el rodillo: sin rodillo la cámara no distingue una parada de la máquina de una falta de pasos " +
              "(todas las paradas salen SIN_MANGAS y no aplica la regla E). Si la máquina tiene rodillo, tildá \"Mirar además un rodillo\"."
            : null;

    private static string? MotivoRectangulo(CalibracionRectangulo? r, string nombre, int ancho, int alto)
    {
        if (r == null) return null;
        if (r.Ancho < 8 || r.Alto < 8)
            return $"{nombre} tiene que medir al menos 8x8 px.";
        if (r.X < 0 || r.Y < 0 || r.X + r.Ancho > ancho || r.Y + r.Alto > alto)
            return $"{nombre} queda fuera de la imagen ({ancho}x{alto}).";
        return null;
    }

    private static bool Fuera(double? v, double min, double max) => v is { } x && (double.IsNaN(x) || x < min || x > max);
    private static bool Fuera(int? v, int min, int max) => v is { } x && (x < min || x > max);
}
