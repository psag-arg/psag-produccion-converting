using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.ConteoCamara.Analisis;
using PSAG.Mantenimiento.ConteoCamara.Salida;
using PSAG.Mantenimiento.ConteoCamara.Video;

namespace PSAG.Mantenimiento.ConteoCamara;

/// <summary>
/// Hora de cada cuadro en vivo: reloj al primer cuadro + n/fps (parejo, sin el jitter de llegada). Si se desfasa
/// más de 3 s del reloj real (el NVR mandó a los saltos o se colgó un rato) se vuelve a anclar.
/// </summary>
public sealed class RelojCuadros
{
    private readonly double _fps;
    private readonly TimeZoneInfo _zona;
    private readonly Func<DateTimeOffset> _ahora;
    private DateTimeOffset? _ancla;
    private long _n;

    public RelojCuadros(double fps, TimeZoneInfo zona, Func<DateTimeOffset>? ahora = null)
    {
        _fps = fps;
        _zona = zona;
        _ahora = ahora ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Devuelve la hora del cuadro y si hubo que re-anclar (hueco: la ventana en curso no sirve).</summary>
    public (DateTimeOffset Hora, bool Reanclado) Siguiente()
    {
        var ahora = TimeZoneInfo.ConvertTime(_ahora(), _zona);
        var reanclado = false;
        if (_ancla is { } ancla)
        {
            var esperado = ancla.AddSeconds(_n / _fps);
            if (Math.Abs((ahora - esperado).TotalSeconds) > 3)
            {
                _ancla = ahora;
                _n = 0;
                reanclado = true;
            }
        }
        else
        {
            _ancla = ahora;
            _n = 0;
        }
        var hora = _ancla!.Value.AddSeconds(_n / _fps);
        _n++;
        return (hora, reanclado);
    }

    public void Reiniciar() => _ancla = null;
}

/// <summary>Arma la cadena de análisis de una cámara según su método: vigilante de video → analizador.</summary>
public static class Analizadores
{
    /// <param name="minimo">T-1217: mínimo entre mangas en caliente (sólo método de pasos); null = el de la calibración.</param>
    public static VigilanteVideo Crear(OpcionesConteo opciones, ISalidaConteo salida, MinimoEntreMangasVivo? minimo = null)
    {
        // La 8 (bolsones) nunca detecta paradas; las demás, salvo que Maestros → Cámaras diga que no.
        IAnalizadorCuadros analizador = opciones.EsMangas || opciones.EsBolsones
            ? new ProcesadorMangas(opciones, salida, detectarParadas: !opciones.EsBolsones && opciones.DetectaParadas != false, minimo)
            : new ProcesadorConteo(opciones, salida);
        return new VigilanteVideo(analizador, salida, opciones.Vigilancia,
            opciones.Fuente.AnchoDecodificado * opciones.Fuente.AltoDecodificado);
    }
}

/// <summary>
/// Servicio de Windows (NSSM): lee en vivo cada cámara (09 por carriles, 10 por mangas, 8 por bolsones), cuenta,
/// detecta paradas y manda los lotes a la API. Cada cámara corre por separado: si una se corta, las otras siguen.
/// Si se corta el video reintenta con espera creciente (5 s → 60 s); el hueco queda como SIN_SENAL y, pasados
/// SegundosSinVideoParaAlerta, se abre una alerta SIN_VIDEO (pérdida de conexión) que se cierra al volver.
/// <para>
/// T-798 etapa 4: al arrancar y cada <c>Api:MinutosRefrescoConfiguracion</c> (5) pide a la API las cámaras
/// habilitadas (Maestros → Cámaras) y corre sólo las que además tienen calibración local (ConteoCamara:Camaras).
/// Una habilitada sin calibración se loguea y se alerta (SIN_CONFIGURACION). Si la API no responde, sigue con la
/// última lista conocida (cache en la carpeta de pendientes).
/// </para>
/// <para>
/// T-1217: el mínimo entre mangas del producto que corre (Parámetros línea + producto) llega con esa lista y, más seguido,
/// cada <c>Api:SegundosRefrescoMinimoEntreMangas</c> (60) por un endpoint liviano. Se aplica EN CALIENTE
/// (<see cref="MinimosEntreMangas"/>): no entra en la huella, así que no reinicia la cámara ni pierde conteo. Cada cambio se
/// loguea; si la API no responde queda el último valor conocido.
/// </para>
/// </summary>
public sealed class ServicioConteo : BackgroundService
{
    private readonly IReadOnlyList<OpcionesConteo> _camaras;
    private readonly OpcionesApi _api;
    private readonly ILogger<ServicioConteo> _logger;
    private readonly IHttpClientFactory _httpFactory;
    private readonly TimeZoneInfo _zona;
    private readonly OpcionesConteo? _base;

    /// <summary>T-1217: mínimo entre mangas en caliente por cámara (sobrevive a los reinicios de cada cámara).</summary>
    private readonly MinimosEntreMangas _minimos = new();

    public ServicioConteo(IReadOnlyList<OpcionesConteo> camaras, OpcionesApi api, ILogger<ServicioConteo> logger,
        IHttpClientFactory httpFactory, TimeZoneInfo zona, BaseCamaras? baseCamaras = null)
    {
        _camaras = camaras;
        _api = api;
        _logger = logger;
        _httpFactory = httpFactory;
        _zona = zona;
        _base = baseCamaras?.Opciones;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        foreach (var c in _camaras.Where(c => c.ActivaIgnorada))
            _logger.LogWarning("Cámara {Camara}: \"Activa\" del appsettings ya no se usa y se ignora. Habilitala o deshabilitala en Maestros → Cámaras.", c.Camara);

        var cliente = new ClienteConfiguracionCamaras(_api, _httpFactory.CreateClient("api"), _logger);
        var corriendo = new Dictionary<string, (CancellationTokenSource Cts, Task Tarea, string Huella, OpcionesConteo Opciones)>(StringComparer.OrdinalIgnoreCase);
        var alertadas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<CamaraRemota>? ultima = null;
        // Script 47: los clips para calibrar desde Maestros los baja este servicio (tiene las credenciales del grabador).
        using var ctsClips = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var clips = _base == null
            ? Task.CompletedTask
            : Task.Run(() => new Clips.CapturadorClips(_camaras, _base, _api, _httpFactory.CreateClient("api"), _logger).CorrerAsync(ctsClips.Token), CancellationToken.None);
        // Y la vista casi en vivo (una foto por segundo sólo mientras alguien mira).
        var enVivo = _base == null
            ? Task.CompletedTask
            : Task.Run(() => new Clips.TransmisorEnVivo(_camaras, _base, _api, _httpFactory.CreateClient("api"), _logger).CorrerAsync(ctsClips.Token), CancellationToken.None);
        // T-1217: el mínimo entre mangas del producto, más seguido que la configuración completa.
        var minimosLiviano = _api.SegundosRefrescoMinimoEntreMangas > 0
            ? Task.Run(() => BucleMinimosAsync(cliente, ctsClips.Token), CancellationToken.None)
            : Task.CompletedTask;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var (lista, deCache) = await cliente.ObtenerAsync(stoppingToken);
                // La lista en memoria es tan nueva como el cache o más: el cache sólo sirve al arrancar sin API.
                if (lista != null && (!deCache || ultima == null))
                {
                    ultima = lista;
                    LoguearCambiosMinimo(_minimos.Aplicar(lista));
                }

                var espera = TimeSpan.FromMinutes(Math.Max(1, _api.MinutosRefrescoConfiguracion));
                if (ultima == null)
                {
                    _logger.LogWarning("Sin respuesta de la API y sin lista de cámaras guardada: no se corre ninguna cámara; se reintenta en 30 s");
                    espera = TimeSpan.FromSeconds(30);
                }
                else
                {
                    var (correr, sinCalibracion) = PlanCamaras.Elegir(_camaras, ultima, _base);
                    var huellas = correr.ToDictionary(c => c.Camara, c => c.Huella(), StringComparer.OrdinalIgnoreCase);

                    // Se detienen las deshabilitadas y las que cambiaron de configuración en Maestros (conexión,
                    // calibración, paradas): éstas vuelven a arrancar abajo con la configuración nueva.
                    foreach (var codigo in corriendo.Keys.ToList())
                    {
                        var sigue = huellas.TryGetValue(codigo, out var huella);
                        var mismaConfiguracion = sigue && huella == corriendo[codigo].Huella;
                        // Una cámara que no pudo arrancar (sin archivo de claves) terminó
                        // sola: se reintenta en cada refresco (la alerta no se repite, ver _alertasArranque).
                        if (mismaConfiguracion && !corriendo[codigo].Tarea.IsCompleted)
                            continue;
                        if (mismaConfiguracion)
                            _logger.LogInformation("Cámara {Camara}: no estaba corriendo; se reintenta", codigo);
                        else if (sigue)
                        {
                            _logger.LogInformation("Cámara {Camara}: cambió su configuración en Maestros → Cámaras; se reinicia", codigo);
                            OlvidarAlertasArranque(codigo);
                        }
                        else if (Renombrada(corriendo[codigo].Opciones, correr) is { } nueva)
                        {
                            _logger.LogInformation("Cámara {Camara}: la renombraron a {Nueva} en Maestros → Cámaras; se reinicia con el código nuevo", codigo, nueva.Camara);
                            OlvidarAlertasArranque(codigo);
                        }
                        else
                        {
                            _logger.LogInformation("Cámara {Camara} deshabilitada en Maestros → Cámaras: se detiene", codigo);
                            OlvidarAlertasArranque(codigo);
                        }
                        var (cts, tarea, _, vieja) = corriendo[codigo];
                        cts.Cancel();
                        await EsperarAsync(tarea);
                        cts.Dispose();
                        corriendo.Remove(codigo);
                        // T-1218: los lotes que quedaron con el código viejo (rechazados por la API) pasan al nuevo.
                        if (!sigue && Renombrada(vieja, correr) is { } renombrada)
                            MoverPendientesRenombrada(vieja, renombrada);
                    }
                    foreach (var o in correr.Where(c => !corriendo.ContainsKey(c.Camara)))
                    {
                        var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                        corriendo[o.Camara] = (cts, Task.Run(() => CorrerCamaraAsync(o, cts.Token), CancellationToken.None), huellas[o.Camara], o);
                        alertadas.RemoveWhere(a => a.StartsWith(o.Camara + "|", StringComparison.OrdinalIgnoreCase));
                    }
                    foreach (var r in sinCalibracion.Where(r => alertadas.Add(r.Codigo + "|" + r.Motivo)))
                    {
                        _logger.LogError("Cámara {Camara} habilitada en Maestros → Cámaras pero no se puede leer: {Motivo}", r.Codigo, r.Motivo);
                        await AlertarSinConfiguracionAsync(r.Codigo, r.Motivo ?? "Sin calibración.", stoppingToken);
                    }
                    if (corriendo.Count == 0)
                        _logger.LogWarning("Ninguna cámara para correr: habilitalas en Maestros → Cámaras (con su calibración)");
                }

                try { await Task.Delay(espera, stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }
        finally
        {
            ctsClips.Cancel();
            await EsperarAsync(clips);
            await EsperarAsync(enVivo);
            await EsperarAsync(minimosLiviano);
            foreach (var (cts, _, _, _) in corriendo.Values) cts.Cancel();
            foreach (var (cts, tarea, _, _) in corriendo.Values)
            {
                await EsperarAsync(tarea);
                cts.Dispose();
            }
        }
    }

    /// <summary>
    /// T-1218: la misma cámara (CamaraId de la API) con otro código en la lista nueva, o null. Sin CamaraId (API anterior)
    /// no se puede saber: se trata como hasta ahora (una se detiene y la otra arranca).
    /// </summary>
    internal static OpcionesConteo? Renombrada(OpcionesConteo vieja, IEnumerable<OpcionesConteo> correr) =>
        vieja.CamaraId is not { } id ? null
        : correr.FirstOrDefault(c => c.CamaraId == id && !string.Equals(c.Camara, vieja.Camara, StringComparison.OrdinalIgnoreCase));

    private void MoverPendientesRenombrada(OpcionesConteo vieja, OpcionesConteo nueva)
    {
        try
        {
            var movidos = PendientesRenombrados.Mover(PublicadorApi.CarpetaDe(vieja.Api), PublicadorApi.CarpetaDe(nueva.Api), vieja.Camara, nueva.Camara);
            if (movidos > 0)
                _logger.LogWarning("Cámara {Camara}: {Lotes} lotes que la API rechazó con el código viejo {Viejo} pasan a {Camara} y se reenvían (la API no duplica)",
                    nueva.Camara, movidos, vieja.Camara, nueva.Camara);
        }
        catch (IOException ex)
        {
            _logger.LogError("Cámara {Camara}: no se pudieron mover los lotes pendientes de {Viejo} ({Mensaje}); quedan en su carpeta",
                nueva.Camara, vieja.Camara, ex.Message);
        }
    }

    /// <summary>T-1217: cada Api:SegundosRefrescoMinimoEntreMangas pide sólo el mínimo entre mangas y lo aplica en caliente.</summary>
    private async Task BucleMinimosAsync(ClienteConfiguracionCamaras cliente, CancellationToken ct)
    {
        var intervalo = TimeSpan.FromSeconds(Math.Max(15, _api.SegundosRefrescoMinimoEntreMangas));
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(intervalo, ct); } catch (OperationCanceledException) { return; }
            try
            {
                if (await cliente.ObtenerMinimosAsync(ct) is { } minimos)
                    LoguearCambiosMinimo(_minimos.Aplicar(minimos));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { _logger.LogWarning("No se pudo actualizar el mínimo entre mangas ({Mensaje}): queda el último", ex.Message); }
        }
    }

    private void LoguearCambiosMinimo(IEnumerable<string> cambios)
    {
        foreach (var cambio in cambios)
            _logger.LogInformation("{Cambio}", cambio);
    }

    private async Task EsperarAsync(Task tarea)
    {
        try { await tarea; }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _logger.LogError(ex, "Error al detener una cámara"); }
    }

    /// <summary>Alertas de arranque ya mandadas (cámara|motivo): una cámara que se reintenta cada refresco no las repite.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _alertasArranque = new(StringComparer.OrdinalIgnoreCase);

    private async Task AlertarArranqueAsync(string codigo, string motivo, CancellationToken ct)
    {
        if (_alertasArranque.TryAdd(codigo + "|" + motivo, 0))
            await AlertarSinConfiguracionAsync(codigo, motivo, ct);
    }

    /// <summary>La cámara arrancó o cambió su configuración: si vuelve a fallar se alerta de nuevo.</summary>
    private void OlvidarAlertasArranque(string codigo)
    {
        foreach (var clave in _alertasArranque.Keys.Where(k => k.StartsWith(codigo + "|", StringComparison.OrdinalIgnoreCase)))
            _alertasArranque.TryRemove(clave, out _);
    }

    /// <summary>Manda la alerta SIN_CONFIGURACION (con el motivo) de una cámara habilitada que el servicio no puede leer.</summary>
    private async Task AlertarSinConfiguracionAsync(string codigo, string motivo, CancellationToken ct)
    {
        try
        {
            var o = new OpcionesConteo
            {
                Camara = codigo,
                Api = new OpcionesApi
                {
                    UrlBase = _api.UrlBase,
                    ClaveIngesta = _api.ClaveIngesta,
                    CarpetaPendientes = Path.Combine(_api.CarpetaPendientes, codigo),
                    SegundosEntreEnvios = _api.SegundosEntreEnvios
                }
            };
            var publicador = new PublicadorApi(o, _httpFactory.CreateClient("api"), _logger);
            var detalle = motivo.Length > 480 ? motivo[..480] : motivo;
            publicador.Alerta(new AlertaVideo(TipoAlertaVideo.SIN_CONFIGURACION, TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _zona), null, detalle));
            publicador.GuardarPendiente();
            await publicador.EnviarPendientesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Cámara {Camara}: no se pudo mandar la alerta SIN_CONFIGURACION ({Mensaje})", codigo, ex.Message);
        }
    }

    private async Task CorrerCamaraAsync(OpcionesConteo opciones, CancellationToken stoppingToken)
    {
        CredencialesNvr credenciales;
        try
        {
            // Script 48 (T-1150): las de Maestros, o el .env de respaldo (sólo con el host que dice el propio archivo).
            credenciales = CredencialesNvr.De(opciones.Fuente);
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException)
        {
            // Una cámara mal configurada no tira abajo a las otras. El mensaje nunca lleva la clave.
            _logger.LogError("Cámara {Camara} sin credenciales del NVR: {Mensaje}. No se analiza.", opciones.Camara, ex.Message);
            if (opciones.Fuente.HostGrabador != null)
                await AlertarArranqueAsync(opciones.Camara, Clips.CapturadorClips.MensajeParaLaWeb(ex), stoppingToken);
            return;
        }
        OlvidarAlertasArranque(opciones.Camara);
        var fuente = new FuenteFfmpeg(opciones.Fuente, _logger, credenciales.Ocultar);
        var publicador = new PublicadorApi(opciones, _httpFactory.CreateClient("api"), _logger);
        VigilanteVideo cadena;
        var minimo = opciones.EsMangas || opciones.EsBolsones ? _minimos.De(opciones.Camara) : null;
        try { cadena = Analizadores.Crear(opciones, publicador, minimo); }
        catch (InvalidOperationException ex)
        {
            // Calibración inválida (p. ej. Mangas:DetectorParadas desconocido, T-804): no se lee esta cámara.
            _logger.LogError("Cámara {Camara}: {Error} No se lee.", opciones.Camara, ex.Message);
            return;
        }
        var url = credenciales.UrlRtsp(opciones.Fuente.PuertoRtsp, opciones.Fuente.RutaEfectiva);

        _logger.LogInformation("Cámara {Camara} iniciada: método {Metodo}{Detector}, NVR {Nvr}{Ruta}, {Fps} fps a {Ancho}x{Alto}",
            opciones.Camara, opciones.Metodo,
            opciones.EsMangas && opciones.DetectaParadas != false ? $" (paradas: {opciones.Mangas.DetectorParadas.Trim().ToUpperInvariant()})" : "",
            credenciales.Host, opciones.Fuente.RutaEfectiva,
            opciones.Fuente.Fps, opciones.Fuente.AnchoDecodificado, opciones.Fuente.AltoDecodificado);
        // T-1143: la configuración efectiva (appsettings + Maestros) y lo que no va a andar como se espera.
        _logger.LogInformation("Cámara {Camara}, configuración efectiva: {Configuracion}", opciones.Camara, ConfiguracionEfectiva.Texto(opciones, minimo));
        foreach (var aviso in ConfiguracionEfectiva.Advertencias(opciones))
            _logger.LogWarning("Cámara {Camara}: {Aviso}", opciones.Camara, aviso);

        using var envios = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var tareaEnvios = BucleEnviosAsync(opciones, publicador, envios.Token);
        // T-1218: conteo provisional cada Api:SegundosEntreParciales (0 = apagado). La foto se saca en este hilo (el del
        // análisis) y la manda otro, así un POST lento nunca frena la lectura del video.
        var segundosParcial = opciones.Api.SegundosEntreParciales > 0 ? Math.Max(1, opciones.Api.SegundosEntreParciales) : 0;
        var parciales = segundosParcial > 0
            ? System.Threading.Channels.Channel.CreateBounded<LoteConteo>(new System.Threading.Channels.BoundedChannelOptions(1)
                { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true })
            : null;
        var tareaParciales = parciales != null ? BucleParcialesAsync(publicador, parciales.Reader, envios.Token) : Task.CompletedTask;
        DateTimeOffset? proximoParcial = null;

        var espera = TimeSpan.FromSeconds(Math.Max(1, opciones.Fuente.SegundosEsperaReconexion));
        var reloj = new RelojCuadros(opciones.Fuente.Fps, _zona);
        var sinVideo = new AlertaSinVideo(opciones.Vigilancia.SegundosSinVideoParaAlerta, _zona);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var cuadros = 0L;
                reloj.Reiniciar();
                try
                {
                    await foreach (var cuadro in fuente.LeerAsync(url, esRtsp: true, ct: stoppingToken))
                    {
                        var (hora, reanclado) = reloj.Siguiente();
                        if (reanclado)
                        {
                            _logger.LogWarning("Cámara {Camara}: salto en la hora de los cuadros; se descarta la ventana en curso", opciones.Camara);
                            cadena.CortarSenal(final: false);
                        }
                        if (sinVideo.Volvio(hora) is { } cerrada) publicador.Alerta(cerrada);
                        cadena.Cuadro(cuadro, hora);
                        if (parciales != null && (proximoParcial is not { } p || hora >= p))
                        {
                            proximoParcial = hora.AddSeconds(segundosParcial);
                            parciales.Writer.TryWrite(publicador.ArmarParcial(cadena.MinutosEnCurso()));
                        }
                        if (cuadros++ == 0)
                            _logger.LogInformation("Cámara {Camara}: video recibido del NVR", opciones.Camara);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Cámara {Camara}: error leyendo el video", opciones.Camara);
                }

                cadena.CortarSenal(final: false);
                if (stoppingToken.IsCancellationRequested) break;
                if (sinVideo.Revisar(cadena.UltimoCuadro) is { } abierta) publicador.Alerta(abierta);

                espera = cuadros > 0 ? TimeSpan.FromSeconds(Math.Max(1, opciones.Fuente.SegundosEsperaReconexion))
                    : TimeSpan.FromSeconds(Math.Min(60, espera.TotalSeconds * 2));
                _logger.LogWarning("Cámara {Camara}: se cortó el video del NVR; reconexión en {Segundos} s", opciones.Camara, espera.TotalSeconds);
                try { await Task.Delay(espera, stoppingToken); } catch (OperationCanceledException) { break; }
                if (sinVideo.Revisar(cadena.UltimoCuadro) is { } abierta2) publicador.Alerta(abierta2);
            }
        }
        finally
        {
            cadena.CortarSenal(final: true);
            // El minuto de reloj en curso no se manda partido: se completa al volver a arrancar (ver PublicadorApi).
            publicador.GuardarPendiente(apartarMinutoEnCurso: true);
            envios.Cancel();
            try { await tareaEnvios; } catch (OperationCanceledException) { }
            try { await tareaParciales; } catch (OperationCanceledException) { }
            try
            {
                using var ultimo = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await publicador.EnviarPendientesAsync(ultimo.Token);
            }
            catch (Exception ex) { _logger.LogWarning("Cámara {Camara}: no se pudo mandar el último lote ({Mensaje}); queda pendiente", opciones.Camara, ex.Message); }
            _logger.LogInformation("Cámara {Camara} detenida", opciones.Camara);
        }
    }

    /// <summary>T-1218: manda el último provisional (si llegan más rápido de lo que se mandan, quedan sólo los últimos).</summary>
    private static async Task BucleParcialesAsync(PublicadorApi publicador, System.Threading.Channels.ChannelReader<LoteConteo> parciales, CancellationToken ct)
    {
        try
        {
            await foreach (var parcial in parciales.ReadAllAsync(ct))
                await publicador.EnviarParcialAsync(parcial, ct);
        }
        catch (OperationCanceledException) { }
    }

    private async Task BucleEnviosAsync(OpcionesConteo opciones, PublicadorApi publicador, CancellationToken ct)
    {
        var intervalo = TimeSpan.FromSeconds(Math.Max(5, opciones.Api.SegundosEntreEnvios));
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(intervalo, ct); } catch (OperationCanceledException) { return; }
            try
            {
                publicador.GuardarPendiente();
                await publicador.EnviarPendientesAsync(ct);
                if (publicador.UltimaVentana is { } v)
                    _logger.LogDebug("Cámara {Camara}: última ventana {Hora:HH:mm:ss} {Estado}", opciones.Camara, v.Inicio, v.EstadoLinea);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Cámara {Camara}: error guardando o enviando lotes", opciones.Camara);
            }
        }
    }
}

/// <summary>
/// Alerta SIN_VIDEO (pérdida de conexión): se abre cuando pasan <c>segundos</c> sin cuadros desde el último
/// (o desde el arranque del servicio, si nunca llegó ninguno) y se cierra con el primer cuadro que vuelve.
/// </summary>
public sealed class AlertaSinVideo
{
    private readonly TimeSpan _limite;
    private readonly TimeZoneInfo _zona;
    private readonly Func<DateTimeOffset> _ahora;
    private readonly DateTimeOffset _arranque;
    private DateTimeOffset? _abiertaDesde;

    public AlertaSinVideo(int segundos, TimeZoneInfo zona, Func<DateTimeOffset>? ahora = null)
    {
        _limite = TimeSpan.FromSeconds(Math.Max(10, segundos));
        _zona = zona;
        _ahora = ahora ?? (() => DateTimeOffset.UtcNow);
        _arranque = Ahora();
    }

    private DateTimeOffset Ahora() => TimeZoneInfo.ConvertTime(_ahora(), _zona);

    public bool Abierta => _abiertaDesde != null;

    /// <summary>Sin video: devuelve la alerta a abrir si ya pasó el límite y no estaba abierta.</summary>
    public AlertaVideo? Revisar(DateTimeOffset? ultimoCuadro)
    {
        if (_abiertaDesde != null) return null;
        var desde = ultimoCuadro ?? _arranque;
        if (Ahora() - desde < _limite) return null;
        _abiertaDesde = desde;
        return new AlertaVideo(TipoAlertaVideo.SIN_VIDEO, desde, null, "No llega video del grabador (pérdida de conexión de cámara).");
    }

    /// <summary>Llegó un cuadro: devuelve la alerta cerrada si estaba abierta.</summary>
    public AlertaVideo? Volvio(DateTimeOffset hora)
    {
        if (_abiertaDesde is not { } desde) return null;
        _abiertaDesde = null;
        return new AlertaVideo(TipoAlertaVideo.SIN_VIDEO, desde, hora < desde ? desde : hora, "Volvió el video.");
    }
}
