using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.ConteoCamara.Analisis;
using PSAG.Mantenimiento.ConteoCamara.Salida;

namespace PSAG.Mantenimiento.ConteoCamara;

/// <summary>
/// Una cámara habilitada según la API (GET api/camaras/configuracion, T-798 etapa 4; script 46). Espejo de
/// CamaraConfiguracionDto.
/// </summary>
public sealed class CamaraRemota
{
    /// <summary>T-1218: id de la cámara en Maestros (null = API anterior). Identifica la cámara aunque la renombren.</summary>
    public int? CamaraId { get; set; }

    public string Codigo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public int LineaId { get; set; }
    public string LineaNombre { get; set; } = string.Empty;
    public int? Canal { get; set; }

    /// <summary>CONTEO si la analiza este servicio (cuenta o detecta paradas).</summary>
    public string Funcion { get; set; } = string.Empty;

    public bool Cuenta { get; set; }
    public string? Magnitud { get; set; }

    /// <summary>CARRILES o PASOS.</summary>
    public string? MetodoDeteccion { get; set; }

    public int? CantidadCarriles { get; set; }
    public bool DetectaParadas { get; set; }
    public bool CreaDetenciones { get; set; }
    public int UmbralDetencionSegundos { get; set; }

    /// <summary>Script 46: grabador cargado en Maestros (null = el del archivo de credenciales del appsettings).</summary>
    public GrabadorRemoto? Grabador { get; set; }

    /// <summary>Script 46: ruta RTSP efectiva según Maestros (la propia o la del canal y stream).</summary>
    public string? RutaRtsp { get; set; }

    /// <summary>Script 46: calibración de Maestros (forma de ConteoCamara:Camaras) o null = la local.</summary>
    public string? CalibracionJson { get; set; }

    /// <summary>
    /// T-1217: mínimo entre mangas del producto que corre en la línea (null = el de la cámara). NO es parte de la
    /// configuración de la cámara (no entra en la huella): se aplica en caliente (<see cref="MinimosEntreMangas"/>).
    /// </summary>
    public double? SegundosMinimosEntreMangasProducto { get; set; }

    /// <summary>T-1217: PRODUCTO o CAMARA; null = la cámara no toma el del producto (no es de pasos de MANGAS, o API anterior).</summary>
    public string? OrigenMinimoEntreMangas { get; set; }

    /// <summary>T-1217: producto que corre (para el log).</summary>
    public string? ProductoMinimoEntreMangas { get; set; }

    /// <summary>Por qué no se puede correr (se alerta como SIN_CONFIGURACION). Lo completa <see cref="PlanCamaras"/>.</summary>
    [JsonIgnore]
    public string? Motivo { get; set; }

    public bool EsConteo => string.Equals(Funcion, "CONTEO", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Grabador de Maestros → Cámaras (espejo de GrabadorConexionDto): host, puerto, tipo y credenciales. Desde el script 48
/// (T-1150) trae usuario y clave si están cargados en Maestros; si no, el nombre del archivo .env del servidor (respaldo).
/// La clave sólo vive en memoria: <see cref="ClienteConfiguracionCamaras"/> no la guarda en el cache.
/// </summary>
public sealed class GrabadorRemoto
{
    public string Codigo { get; set; } = string.Empty;
    public string Tipo { get; set; } = "NVR";
    public string Host { get; set; } = string.Empty;
    public int PuertoRtsp { get; set; } = 554;

    /// <summary>Archivo de credenciales del servidor (sin extensión), o null.</summary>
    public string? Credencial { get; set; }

    public string? Usuario { get; set; }

    /// <summary>Clave del grabador (sólo en memoria; nunca se loguea ni se guarda en el cache).</summary>
    public string? Clave { get; set; }

    /// <summary>La API no pudo descifrar la clave: la cámara no se conecta (y no cae al .env) y se alerta con esto.</summary>
    public string? ErrorCredenciales { get; set; }

    public override string ToString() => $"{Codigo} ({Host}:{PuertoRtsp})";
}

/// <summary>
/// Pide a la API qué cámaras están habilitadas (Maestros → Cámaras: única fuente de verdad). Cada respuesta buena se
/// guarda en <see cref="ArchivoCache"/> (carpeta de pendientes común): si la API no responde, el servicio sigue con la
/// última lista conocida para no dejar de contar.
/// </summary>
public sealed class ClienteConfiguracionCamaras
{
    public const string Ruta = "api/camaras/configuracion";
    public const string ArchivoCache = "camaras-configuracion.json";

    private readonly OpcionesApi _api;
    private readonly HttpClient _http;
    private readonly ILogger _logger;
    private readonly string _rutaCache;

    public ClienteConfiguracionCamaras(OpcionesApi api, HttpClient http, ILogger logger)
    {
        _api = api;
        _http = http;
        _logger = logger;
        var carpeta = Path.IsPathRooted(api.CarpetaPendientes)
            ? api.CarpetaPendientes
            : Path.Combine(AppContext.BaseDirectory, api.CarpetaPendientes);
        Directory.CreateDirectory(carpeta);
        _rutaCache = Path.Combine(carpeta, ArchivoCache);
    }

    /// <summary>
    /// La lista de la API (y la guarda en el cache) o, si la API no responde o rechaza, la del cache
    /// (<c>DeCache</c> = true). Null si no hay ninguna de las dos (primer arranque con la API caída).
    /// </summary>
    /// <summary>T-1217: endpoint liviano con sólo el mínimo entre mangas por cámara.</summary>
    public const string RutaMinimos = "api/camaras/configuracion/minimos-mangas";

    private bool _avisoSinMinimos;

    /// <summary>
    /// T-1217: sólo el mínimo entre mangas por cámara de pasos de MANGAS. Null si la API no responde (se queda con el
    /// último valor conocido) o no tiene el endpoint (API anterior: el valor llega con el refresco completo, si lo trae).
    /// </summary>
    public async Task<List<MinimoEntreMangasRemoto>?> ObtenerMinimosAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_api.ClaveIngesta))
            return null;
        try
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Get, RutaMinimos);
            pedido.Headers.Add(PublicadorApi.HeaderClave, _api.ClaveIngesta);
            using var respuesta = await _http.SendAsync(pedido, ct);
            if (respuesta.IsSuccessStatusCode)
                return await respuesta.Content.ReadFromJsonAsync<List<MinimoEntreMangasRemoto>>(LoteConteo.Json, ct) ?? [];
            if (respuesta.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                if (!_avisoSinMinimos)
                    _logger.LogWarning("La API no tiene {Ruta} (versión anterior a T-1217): el mínimo entre mangas del producto sólo se toma con el refresco completo", RutaMinimos);
                _avisoSinMinimos = true;
                return null;
            }
            _logger.LogDebug("La API respondió {Status} al pedir el mínimo entre mangas: se queda el último conocido", (int)respuesta.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            _logger.LogDebug("No se pudo pedir el mínimo entre mangas ({Mensaje}): se queda el último conocido", ex.Message);
        }
        return null;
    }

    public async Task<(List<CamaraRemota>? Lista, bool DeCache)> ObtenerAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_api.ClaveIngesta))
        {
            _logger.LogWarning("Sin ConteoCamara:Api:ClaveIngesta no se puede pedir la configuración de cámaras: se usa la última conocida");
            return (LeerCache(), true);
        }
        try
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Get, Ruta);
            pedido.Headers.Add(PublicadorApi.HeaderClave, _api.ClaveIngesta);
            using var respuesta = await _http.SendAsync(pedido, ct);
            if (respuesta.IsSuccessStatusCode)
            {
                var lista = await respuesta.Content.ReadFromJsonAsync<List<CamaraRemota>>(LoteConteo.Json, ct) ?? [];
                GuardarCache(lista);
                return (lista, false);
            }
            _logger.LogWarning("La API respondió {Status} al pedir la configuración de cámaras: se usa la última conocida", (int)respuesta.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            _logger.LogWarning("No se pudo pedir la configuración de cámaras ({Mensaje}): se usa la última conocida", ex.Message);
        }
        return (LeerCache(), true);
    }

    /// <summary>
    /// La lista como se guarda en disco: SIN las claves de los grabadores (script 48). Si el servicio arranca con la API
    /// caída, las cámaras con usuario y clave de Maestros esperan a que la API responda (no se guarda la clave en claro).
    /// </summary>
    public static string SerializarParaCache(List<CamaraRemota> lista)
    {
        var copia = JsonSerializer.Deserialize<List<CamaraRemota>>(JsonSerializer.Serialize(lista, LoteConteo.Json), LoteConteo.Json)!;
        foreach (var g in copia.Select(c => c.Grabador).OfType<GrabadorRemoto>())
            g.Clave = null;
        return JsonSerializer.Serialize(copia, LoteConteo.Json);
    }

    private void GuardarCache(List<CamaraRemota> lista)
    {
        try
        {
            File.WriteAllText(_rutaCache + ".tmp", SerializarParaCache(lista));
            File.Move(_rutaCache + ".tmp", _rutaCache, overwrite: true);
        }
        catch (IOException ex)
        {
            _logger.LogWarning("No se pudo guardar {Archivo}: {Mensaje}", ArchivoCache, ex.Message);
        }
    }

    private List<CamaraRemota>? LeerCache()
    {
        if (!File.Exists(_rutaCache))
            return null;
        try
        {
            return JsonSerializer.Deserialize<List<CamaraRemota>>(File.ReadAllText(_rutaCache), LoteConteo.Json);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning("No se pudo leer {Archivo} ({Mensaje})", ArchivoCache, ex.Message);
            return null;
        }
    }
}

/// <summary>
/// Qué cámaras corre el servicio y con qué configuración. Por cada cámara habilitada que analiza este servicio (cuenta o
/// detecta paradas):
/// <list type="number">
/// <item>Base: su calibración local (ConteoCamara:Camaras) o, si no tiene, la sección común del appsettings.</item>
/// <item>Método y paradas: los de la API (CARRILES → carriles; PASOS → pasos por una zona, con o sin paradas).</item>
/// <item>Calibración de Maestros (script 46), si hay: pisa sólo lo que trae, con las claves permitidas.</item>
/// <item>Conexión: si tiene grabador en Maestros, host, puerto, credenciales (usuario y clave de Maestros o, de respaldo,
/// su archivo .env) y ruta salen de ahí; si no, como antes (el archivo de credenciales del appsettings y el canal de la
/// API si la entrada local no trae ruta ni canal).</item>
/// </list>
/// Sin calibración local ni de Maestros, o con algo inválido, no corre: vuelve en SinCalibracion con el motivo.
/// </summary>
public static partial class PlanCamaras
{
    public static (List<OpcionesConteo> Correr, List<CamaraRemota> SinCalibracion) Elegir(
        IReadOnlyList<OpcionesConteo> locales, IReadOnlyList<CamaraRemota> habilitadas, OpcionesConteo? baseComun = null)
    {
        var correr = new List<OpcionesConteo>();
        var sinCalibracion = new List<CamaraRemota>();
        foreach (var remota in habilitadas.Where(r => r.EsConteo))
        {
            var local = locales.FirstOrDefault(l => string.Equals(l.Camara, remota.Codigo, StringComparison.OrdinalIgnoreCase));
            var conMaestros = !string.IsNullOrWhiteSpace(remota.CalibracionJson);
            if (local == null && (!conMaestros || baseComun == null))
            {
                remota.Motivo = "Habilitada en Maestros → Cámaras pero sin calibración: cargala en Maestros (zonas) o en ConteoCamara:Camaras del appsettings.";
                sinCalibracion.Add(remota);
                continue;
            }

            var o = (local ?? baseComun!).Copiar();
            if (local == null)
            {
                o.Camara = remota.Codigo;
                o.Api.CarpetaPendientes = Path.Combine(o.Api.CarpetaPendientes, remota.Codigo);
                // Los carriles de la sección común son los de otra cámara (la 09): una cámara sólo de Maestros trae los suyos.
                o.Zonas.Carriles = [];
            }
            try
            {
                AplicarMetodo(o, remota, local);
                if (conMaestros)
                    CalibracionRemota.Aplicar(o, remota.CalibracionJson!);
                if (local == null && string.Equals(o.Metodo, MetodosConteo.Carriles, StringComparison.OrdinalIgnoreCase) && o.Zonas.Carriles.Count == 0)
                    throw new InvalidOperationException("Método CARRILES sin carriles: cargalos en la calibración de Maestros → Cámaras.");
                AplicarConexion(o, remota);
                o.CamaraId = remota.CamaraId;
            }
            catch (InvalidOperationException ex)
            {
                remota.Motivo = ex.Message;
                sinCalibracion.Add(remota);
                continue;
            }
            correr.Add(o);
        }
        return (correr, sinCalibracion);
    }

    private static void AplicarMetodo(OpcionesConteo o, CamaraRemota remota, OpcionesConteo? local)
    {
        o.DetectaParadas = remota.DetectaParadas;
        var metodo = remota.MetodoDeteccion?.Trim().ToUpperInvariant();
        if (metodo == "CARRILES")
            o.Metodo = MetodosConteo.Carriles;
        else if (metodo == "PASOS")
            // La calibración local de la 8 dice BOLSONES (pasos sin paradas): se respeta; si no, MANGAS (pasos con o sin paradas).
            o.Metodo = local?.EsBolsones == true && !remota.DetectaParadas ? MetodosConteo.Bolsones : MetodosConteo.Mangas;
        else if (local == null)
            throw new InvalidOperationException("Sin método de detección (CARRILES o PASOS) en Maestros → Cámaras.");
    }

    private static void AplicarConexion(OpcionesConteo o, CamaraRemota remota)
    {
        if (remota.Grabador is not { } g)
        {
            // Como antes del script 46: el canal de la API si la entrada local no trae ruta ni canal.
            if (!o.RutaPropia && remota.Canal is > 0)
                o.Fuente.Canal = remota.Canal;
            return;
        }

        if (!RutaValida(remota.RutaRtsp))
            throw new InvalidOperationException("Con grabador, la cámara necesita canal o ruta RTSP válida en Maestros → Cámaras.");
        AplicarGrabador(o.Fuente, g);
        o.Fuente.Canal = null;
        o.Fuente.RutaRtsp = remota.RutaRtsp!;
        o.RutaPropia = true;
    }

    /// <summary>
    /// Grabador de Maestros sobre la fuente (lo usan las cámaras, los clips y la vista en vivo). Script 48 (T-1150):
    /// <list type="bullet">
    /// <item>Manda el host del grabador (normalizado, validado) y su puerto RTSP.</item>
    /// <item>Con usuario y clave de Maestros: ésas (en memoria). Sin ellas: el archivo &lt;carpeta&gt;\&lt;credencial&gt;.env
    /// (sólo el nombre, validado), que sólo se usa si su NVR= es el host del grabador (CredencialesNvr.De).</item>
    /// <item>Si la API no pudo descifrar la clave, o tiene usuario pero no llegó la clave (cache sin API), la cámara no
    /// se conecta (no cae al .env): error con el motivo, sin la clave.</item>
    /// </list>
    /// </summary>
    public static void AplicarGrabador(OpcionesFuente fuente, GrabadorRemoto g)
    {
        var host = Video.CredencialesNvr.NormalizarHost(g.Host);
        if (!RegexHost().IsMatch(host))
            throw new InvalidOperationException($"Grabador {g.Codigo}: el host \"{g.Host}\" no es válido.");
        if (g.PuertoRtsp is < 1 or > 65535)
            throw new InvalidOperationException($"Grabador {g.Codigo}: puerto RTSP inválido.");
        if (!string.IsNullOrWhiteSpace(g.ErrorCredenciales))
            throw new InvalidOperationException(g.ErrorCredenciales);

        fuente.HostGrabador = host;
        fuente.PuertoRtsp = g.PuertoRtsp;
        if (!string.IsNullOrWhiteSpace(g.Usuario))
        {
            if (string.IsNullOrEmpty(g.Clave))
                throw new InvalidOperationException($"Grabador {g.Codigo}: falta la clave (no se guarda en disco; llega cuando la API responde).");
            var credenciales = Video.CredencialesNvr.Crear(host, g.Usuario, g.Clave);
            fuente.CredencialesMaestros = credenciales;
            fuente.VersionCredenciales = credenciales.Version();
            return;
        }

        var credencial = (g.Credencial ?? string.Empty).Trim().ToLowerInvariant();
        if (credencial.Length == 0)
            throw new InvalidOperationException($"Grabador {g.Codigo}: sin usuario y clave en Maestros ni archivo de credenciales.");
        if (!RegexCredencial().IsMatch(credencial))
            throw new InvalidOperationException($"Grabador {g.Codigo}: la credencial \"{g.Credencial}\" no es un nombre de archivo válido (letras, números, - y _).");
        var carpeta = !string.IsNullOrWhiteSpace(fuente.CarpetaCredenciales)
            ? fuente.CarpetaCredenciales!
            : Path.GetDirectoryName(fuente.ArchivoCredenciales) ?? string.Empty;
        fuente.ArchivoCredenciales = Path.Combine(carpeta, credencial + ".env");
        fuente.CredencialesMaestros = null;
        fuente.VersionCredenciales = null;
    }

    /// <summary>Sólo una ruta RTSP (empieza con "/"; sin "rtsp://", usuario, "@", ".." ni "//").</summary>
    public static bool RutaValida(string? ruta) =>
        !string.IsNullOrWhiteSpace(ruta) && RegexRuta().IsMatch(ruta) && !ruta.Contains("..") && !ruta.Contains("//");

    [GeneratedRegex(@"^[a-z0-9_\-]{1,40}$")]
    private static partial Regex RegexCredencial();

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9\-]{0,62})(\.[a-z0-9]([a-z0-9\-]{0,62}))*$")]
    private static partial Regex RegexHost();

    [GeneratedRegex(@"^/[A-Za-z0-9/_\-\.\?=&]*$")]
    private static partial Regex RegexRuta();
}

/// <summary>
/// Calibración de Maestros → Cámaras (CAM_Camaras.CalibracionJson, script 46) aplicada sobre las opciones de una cámara.
/// Sólo entran las claves de calibración (lista blanca, igual que CalibracionCamaraReglas de la API): una clave de más
/// (credenciales, rutas, ffmpeg, API) es un error y la cámara no corre.
/// </summary>
public static class CalibracionRemota
{
    private static readonly string[] Rect = ["X", "Y", "Ancho", "Alto"];

    /// <summary>Claves permitidas por sección. Un valor null es un objeto (Mesa, Rodillo) o la lista de carriles.</summary>
    private static readonly Dictionary<string, Dictionary<string, string[]?>> Permitidas = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Fuente"] = Claves("Fps", "AnchoDecodificado", "AltoDecodificado"),
        ["Analisis"] = Claves("SegundosVentana", "FrecuenciaNominalHz", "FraccionMinimaNominal", "AmplitudMinima",
            "VentanasParaConfirmar", "VentanasParaConfirmarArranque", "SegundosMinimosParada"),
        ["Mangas"] = Claves("AnchoImagen", "AltoImagen", "UsarRodillo", "UmbralPasoAlto", "UmbralPasoBajo", "SegundosMinimosEntrePasos",
            "UmbralRodilloGira", "FraccionRodilloQuieto", "FraccionRodilloGiraParaMarcha", "DescontarMangasEnParada", "DetectorParadas",
            "SegundosSinMangasParaParada", "MangasParaReanudar", "SegundosRodilloQuietoParaParada"),
        ["Zonas"] = Claves("AnchoImagen", "AltoImagen"),
        ["Vigilancia"] = Claves("SegundosCongelado", "SegundosSinVideoParaAlerta"),
    };

    static CalibracionRemota()
    {
        Permitidas["Mangas"]["Mesa"] = Rect;
        Permitidas["Mangas"]["Rodillo"] = Rect;
        Permitidas["Zonas"]["Carriles"] = ["Carril", "X", "Y", "Lado"];
    }

    private static Dictionary<string, string[]?> Claves(params string[] claves) =>
        claves.ToDictionary(c => c, _ => (string[]?)null, StringComparer.OrdinalIgnoreCase);

    public static void Aplicar(OpcionesConteo o, string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 }); }
        catch (JsonException ex) { throw new InvalidOperationException("La calibración de Maestros no es JSON válido: " + ex.Message); }
        using (doc)
        {
            Validar(doc.RootElement);
            var conCarriles = doc.RootElement.TryGetProperty("Zonas", out var z) && z.ValueKind == JsonValueKind.Object
                              && z.EnumerateObject().Any(p => p.NameEquals("Carriles") || string.Equals(p.Name, "Carriles", StringComparison.OrdinalIgnoreCase));
            var configuracion = new ConfigurationBuilder().AddJsonStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))).Build();
            if (conCarriles)
                o.Zonas.Carriles = [];   // el binder agrega a la lista: los carriles de Maestros reemplazan a los locales
            configuracion.GetSection(nameof(OpcionesConteo.Fuente)).Bind(o.Fuente);
            configuracion.GetSection(nameof(OpcionesConteo.Analisis)).Bind(o.Analisis);
            configuracion.GetSection(nameof(OpcionesConteo.Mangas)).Bind(o.Mangas);
            configuracion.GetSection(nameof(OpcionesConteo.Zonas)).Bind(o.Zonas);
            configuracion.GetSection(nameof(OpcionesConteo.Vigilancia)).Bind(o.Vigilancia);
        }
        if (o.Mangas.DetectorParadas is { } d && !DetectoresParadas.EsValido(d))
            throw new InvalidOperationException($"Detector de paradas desconocido en la calibración de Maestros: {d}.");
    }

    private static void Validar(JsonElement raiz)
    {
        if (raiz.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("La calibración de Maestros tiene que ser un objeto JSON.");
        foreach (var seccion in raiz.EnumerateObject())
        {
            if (!Permitidas.TryGetValue(seccion.Name, out var claves) || seccion.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"Calibración de Maestros: \"{seccion.Name}\" no se puede cargar desde Maestros.");
            foreach (var p in seccion.Value.EnumerateObject())
            {
                if (!claves.TryGetValue(p.Name, out var hijas))
                    throw new InvalidOperationException($"Calibración de Maestros: \"{seccion.Name}:{p.Name}\" no se puede cargar desde Maestros.");
                if (hijas == null)
                {
                    if (p.Value.ValueKind is not (JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.String))
                        throw new InvalidOperationException($"Calibración de Maestros: \"{seccion.Name}:{p.Name}\" tiene que ser un valor simple.");
                    continue;
                }
                var elementos = p.Value.ValueKind == JsonValueKind.Array ? p.Value.EnumerateArray().ToList()
                    : p.Value.ValueKind == JsonValueKind.Object ? [p.Value]
                    : throw new InvalidOperationException($"Calibración de Maestros: \"{seccion.Name}:{p.Name}\" no tiene la forma esperada.");
                foreach (var e in elementos)
                {
                    if (e.ValueKind != JsonValueKind.Object)
                        throw new InvalidOperationException($"Calibración de Maestros: \"{seccion.Name}:{p.Name}\" no tiene la forma esperada.");
                    foreach (var h in e.EnumerateObject())
                        if (!hijas.Contains(h.Name, StringComparer.OrdinalIgnoreCase) || h.Value.ValueKind != JsonValueKind.Number)
                            throw new InvalidOperationException($"Calibración de Maestros: \"{seccion.Name}:{p.Name}:{h.Name}\" no se puede cargar desde Maestros.");
                }
            }
        }
    }
}
/// <summary>Base (sección común del appsettings) para las cámaras que se configuran sólo desde Maestros (script 46).</summary>
public sealed record BaseCamaras(OpcionesConteo Opciones);
