using System.Text.Json;
using PSAG.Mantenimiento.Web.Models;

namespace PSAG.Mantenimiento.Web.Shared;

/// <summary>
/// Ayudas de la calibración de Maestros → Cámaras (script 46): copiar, limpiar lo vacío antes de guardar, valores para
/// arrancar y el dibujo de las zonas. La validación de verdad la hace la API (CalibracionCamaraReglas).
/// </summary>
public static class CalibracionUi
{
    public const string Carriles = "CARRILES";
    public const string Pasos = "PASOS";

    /// <summary>Tamaño de imagen por defecto del servicio (cámaras Hikvision de la planta).</summary>
    public const int AnchoImagenPasos = 2560;
    public const int AltoImagenPasos = 1440;
    public const int AnchoImagenCarriles = 2560;
    public const int AltoImagenCarriles = 1920;

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Copia profunda (para editar sin tocar la lista).</summary>
    public static CalibracionCamaraDto? Copiar(CalibracionCamaraDto? c) =>
        c == null ? null : JsonSerializer.Deserialize<CalibracionCamaraDto>(JsonSerializer.Serialize(c, Json), Json);

    /// <summary>
    /// Calibración para arrancar a calibrar una cámara: la zona y los umbrales con los que anda la 10 (pasos) o 4 carriles
    /// a lo ancho (carriles). Después se ajusta mirando la foto de la cámara.
    /// </summary>
    public static CalibracionCamaraDto Inicial(string? metodo, int? cantidadCarriles) => metodo == Carriles
        ? new CalibracionCamaraDto
        {
            Zonas = new CalibracionCarrilesDto
            {
                AnchoImagen = AnchoImagenCarriles,
                AltoImagen = AltoImagenCarriles,
                Carriles = Enumerable.Range(1, Math.Clamp(cantidadCarriles ?? 4, 1, 16))
                    .Select(n => new CalibracionCarrilDto
                    {
                        Carril = n,
                        X = AnchoImagenCarriles * (2 * n - 1) / (2 * Math.Clamp(cantidadCarriles ?? 4, 1, 16)),
                        Y = AltoImagenCarriles / 2,
                        Lado = 32
                    })
                    .ToList()
            }
        }
        : new CalibracionCamaraDto
        {
            Mangas = new CalibracionPasosDto
            {
                AnchoImagen = AnchoImagenPasos,
                AltoImagen = AltoImagenPasos,
                Mesa = new CalibracionRectanguloDto { X = 1120, Y = 160, Ancho = 960, Alto = 560 },
                UsarRodillo = false,
                UmbralPasoAlto = 15,
                UmbralPasoBajo = 4,
                SegundosMinimosEntrePasos = 2.0
            }
        };

    /// <summary>
    /// Lo que se manda a la API: sin secciones vacías ni la sección del otro método. Null si no queda nada (= usa la
    /// calibración del appsettings del servicio).
    /// </summary>
    public static CalibracionCamaraDto? Limpiar(CalibracionCamaraDto? c, string? metodo)
    {
        if (c == null) return null;
        var r = Copiar(c)!;
        if (metodo != Pasos) r.Mangas = null;
        if (metodo != Carriles) r.Zonas = null;
        if (r.Fuente is { Fps: null, AnchoDecodificado: null, AltoDecodificado: null }) r.Fuente = null;
        if (r.Analisis != null && JsonSerializer.Serialize(r.Analisis, Json) == "{}") r.Analisis = null;
        if (r.Vigilancia is { SegundosCongelado: null, SegundosSinVideoParaAlerta: null }) r.Vigilancia = null;
        if (r.Mangas != null)
        {
            if (r.Mangas.UsarRodillo == false) r.Mangas.Rodillo = null;
            if (string.IsNullOrWhiteSpace(r.Mangas.DetectorParadas)) r.Mangas.DetectorParadas = null;
            if (JsonSerializer.Serialize(r.Mangas, Json) == "{}") r.Mangas = null;
        }
        if (r.Zonas is { Carriles.Count: 0 }) r.Zonas.Carriles = null;
        if (r.Zonas is { AnchoImagen: null, AltoImagen: null, Carriles: null }) r.Zonas = null;
        return r.Fuente == null && r.Analisis == null && r.Mangas == null && r.Zonas == null && r.Vigilancia == null ? null : r;
    }

    /// <summary>
    /// Aplica una zona movida en el editor visual (script 47): "mesa" o "rodillo" (rectángulo), o "carril:N" (cuadrado:
    /// se guarda el centro y el lado). False si la zona no existe en la calibración.
    /// </summary>
    public static bool AplicarZona(CalibracionCamaraDto? c, string zona, int x, int y, int ancho, int alto)
    {
        if (c == null || ancho < 1 || alto < 1) return false;
        var rect = new CalibracionRectanguloDto { X = Math.Max(0, x), Y = Math.Max(0, y), Ancho = ancho, Alto = alto };
        switch (zona)
        {
            case "mesa" when c.Mangas != null:
                c.Mangas.Mesa = rect;
                return true;
            case "rodillo" when c.Mangas != null:
                c.Mangas.Rodillo = rect;
                return true;
        }
        if (zona.StartsWith("carril:", StringComparison.Ordinal)
            && int.TryParse(zona["carril:".Length..], out var numero)
            && c.Zonas?.Carriles?.FirstOrDefault(k => k.Carril == numero) is { } carril)
        {
            carril.Lado = ancho;
            carril.X = Math.Max(0, x) + ancho / 2;
            carril.Y = Math.Max(0, y) + ancho / 2;
            return true;
        }
        return false;
    }

    /// <summary>Ruta RTSP que va a usar el servicio (la propia, o la del canal y stream con la ruta Hikvision).</summary>
    public static string? RutaEfectiva(CamaraDto c) => RutaEfectiva(c, null);

    /// <summary>
    /// Ruta RTSP que va a usar el servicio: la propia, o la del canal y stream con la plantilla del grabador (DVR, script
    /// 48) o la de Hikvision. Mismo armado que CamaraReglas.RutaCanal de la API.
    /// </summary>
    public static string? RutaEfectiva(CamaraDto c, GrabadorDto? g)
    {
        if (!string.IsNullOrWhiteSpace(c.RutaRtsp))
            return c.RutaRtsp.Trim();
        if (c.NumeroCanalGrabador is not { } canal)
            return null;
        var plantilla = g is { EsDvr: true, PlantillaRutaRtsp: { Length: > 0 } p } ? p.Trim() : GrabadorDto.PlantillaHikvision;
        var secundario = c.StreamGrabador == "SECUNDARIO";
        return plantilla
            .Replace("{canal}", canal.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            .Replace("{stream}", secundario ? "02" : "01", StringComparison.OrdinalIgnoreCase)
            .Replace("{subtipo}", secundario ? "1" : "0", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Texto corto de la conexión para la tabla.</summary>
    public static string TextoConexion(CamaraDto c)
    {
        var donde = c.GrabadorNombre ?? "grabador del servicio";
        if (!string.IsNullOrWhiteSpace(c.RutaRtsp)) return $"{donde} · {c.RutaRtsp}";
        if (c.NumeroCanalGrabador is { } canal)
            return $"{donde} · canal {canal:00}{(c.StreamGrabador == "SECUNDARIO" ? " (secundario)" : "")}";
        return donde;
    }
}
