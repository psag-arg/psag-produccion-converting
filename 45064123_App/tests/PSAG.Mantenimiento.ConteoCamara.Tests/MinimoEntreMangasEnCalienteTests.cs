using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.ConteoCamara.Analisis;
using PSAG.Mantenimiento.ConteoCamara.Salida;

namespace PSAG.Mantenimiento.ConteoCamara.Tests;

/// <summary>
/// T-1217 · El mínimo entre mangas del producto se aplica EN CALIENTE: el mismo procesador (sin reiniciar el video ni
/// perder el conteo) cambia el umbral desde la próxima manga; el refresco de la configuración no reinicia la cámara si
/// sólo cambió ese valor; cada cambio se loguea; sin API queda el último. Cámara sintética (<see cref="Camara10"/>) a 20 fps
/// con la hora de cada cuadro en ticks exactos (sin el redondeo de 0,2 s de 5 fps).
/// </summary>
public class MinimoEntreMangasEnCalienteTests
{
    private readonly Camara10 _cam = new();
    private readonly Captura _salida = new();
    private const int Fps = 20;

    /// <summary>Cámara de mangas SIN detector de paradas (sólo cuenta): el conteo no depende de las reglas de parada.</summary>
    private (VigilanteVideo Cadena, ProcesadorMangas Procesador) Cadena(MinimoEntreMangasVivo minimo, double minimoCamara = 3.0)
    {
        var o = Camara10.Opciones();
        o.DetectaParadas = false;
        o.Fuente.Fps = Fps;
        o.Mangas.SegundosMinimosEntrePasos = minimoCamara;
        var procesador = new ProcesadorMangas(o, _salida, detectarParadas: false, minimo);
        return (new VigilanteVideo(procesador, _salida, o.Vigilancia, Camara10.Ancho * Camara10.Alto), procesador);
    }

    /// <summary>
    /// Pasa <paramref name="segundos"/> de video desde el segundo <paramref name="desde"/> con una manga cada
    /// <paramref name="periodo"/> s; cada manga tapa la mesa 0,5 s (un pulso al entrar y otro al salir).
    /// </summary>
    private void Tren(IAnalizadorCuadros a, int desde, int segundos, double periodo)
    {
        var cada = (int)Math.Round(periodo * Fps);
        for (var n = desde * Fps; n < (desde + segundos) * Fps; n++)
            a.Cuadro(_cam.Cuadro(rodilloGira: true, manga: n % cada < Fps / 2), Camara10.T0.AddTicks(n * TimeSpan.TicksPerSecond / Fps));
    }

    private double Mangas(double desde, double hasta) =>
        _salida.Ventanas.Where(v => v.Inicio >= Camara10.T0.AddSeconds(desde) && v.Inicio < Camara10.T0.AddSeconds(hasta)).Sum(v => v.Rollos);

    [Fact]
    public void TrenRapido_ConElMinimoDeLaCamaraSeSaltea_YConElDelProductoEnCalienteCuentaTodo()
    {
        // Producto rápido de Tango 3: una manga cada 1,1 s (55 por minuto). Cámara T3-CAM28: 3 s.
        var minimo = new MinimoEntreMangasVivo();
        var (cadena, procesador) = Cadena(minimo);
        Assert.Equal(3.0, procesador.SegundosMinimosEntrePasos);

        Tren(cadena, 0, 66, periodo: 1.1);
        // Cambia el producto: el del parámetro (1,0 s) pisa al de la cámara, con la cámara corriendo.
        var cambio = minimo.Actualizar("T3-CAM28", 1.0, "Producto rápido");
        Assert.Equal("T3-CAM28: mínimo entre mangas 3,0 → 1,0 s (producto Producto rápido)", cambio);
        Assert.Equal(1.0, procesador.SegundosMinimosEntrePasos);
        Tren(cadena, 66, 66, periodo: 1.1);
        cadena.CortarSenal(final: true);

        var antes = Mangas(0, 50);
        var despues = Mangas(70, 120);         // ventanas enteras del tramo nuevo (la de 60-70 mezcla los dos)
        Assert.InRange(antes, 13, 20);         // con 3 s se saltean más de la mitad (pasaron 46)
        Assert.InRange(despues, 45, 46);       // con 1,0 s: todas (46 en 50 s)
        // El mismo procesador siguió contando (no se reinició ni se perdió nada): los minutos suman todas las ventanas.
        Assert.Equal(_salida.Ventanas.Sum(v => v.Rollos), _salida.Minutos_.Sum(m => m.Rollos), 6);
    }

    [Fact]
    public void ConElDelProducto_NoCuentaDosVecesLaMismaManga_ConUnoMuyChicoSi()
    {
        // Mangas cada 3,6 s: cada una da un pulso al entrar y otro al salir (0,5 s después). Con 1,0 s cuenta una sola vez.
        var minimo = new MinimoEntreMangasVivo();
        var (cadena, _) = Cadena(minimo);
        minimo.Actualizar("T3-CAM28", 1.0, "Maxirollo 200");
        Tren(cadena, 0, 60, periodo: 3.6);
        Assert.Equal(14, Mangas(0, 50));       // en 0-50 s pasaron 14 (0; 3,6; ... 46,8 s): una vez cada una

        // Uno absurdo (0,2 s): cuenta la entrada y la salida (por eso el aviso "puede contar dos veces la misma manga").
        minimo.Actualizar("T3-CAM28", 0.2, "Maxirollo 200");
        Tren(cadena, 60, 70, periodo: 3.6);
        cadena.CortarSenal(final: true);
        Assert.Equal(28, Mangas(70, 120));     // en 70-120 s pasaron 14 (72; ... 118,8 s): dos veces cada una
    }

    [Fact]
    public void ProductoSinMinimoOCero_VuelveElDeLaCamara()
    {
        var minimo = new MinimoEntreMangasVivo();
        var (_, procesador) = Cadena(minimo, minimoCamara: 2.5);
        minimo.Actualizar("T3-CAM28", 1.1, "Rápido");
        Assert.Equal("T3-CAM28: mínimo entre mangas 1,1 → 2,5 s (el de la cámara; producto Maxirollo sin mínimo propio)",
            minimo.Actualizar("T3-CAM28", 0, "Maxirollo"));
        Assert.Equal(2.5, procesador.SegundosMinimosEntrePasos);
        Assert.Null(minimo.Actualizar("T3-CAM28", null, "Maxirollo"));    // sin cambio: no se loguea
        Assert.Equal("T3-CAM28: mínimo entre mangas 2,5 → 1,0 s (producto Rápido)", minimo.Actualizar("T3-CAM28", 1.0, "Rápido"));
        Assert.Equal("T3-CAM28: mínimo entre mangas 1,0 → 2,5 s (el de la cámara; sin producto)", minimo.Actualizar("T3-CAM28", null, null));
    }

    [Fact]
    public void Registro_CamaraQueTodaviaNoArranco_GuardaElValor_YLoUsaAlArrancar()
    {
        var minimos = new MinimosEntreMangas();
        var cambios = minimos.Aplicar([new MinimoEntreMangasRemoto { Codigo = "T3-CAM28", SegundosProducto = 1.1, Origen = "PRODUCTO", Producto = "Rápido" }]);
        Assert.Empty(cambios);                                    // no corría: se ve en su configuración efectiva al arrancar

        var (_, procesador) = Cadena(minimos.De("T3-CAM28"));
        Assert.Equal(1.1, procesador.SegundosMinimosEntrePasos);

        // La API liviana deja de mandarla (ya no es de mangas): vuelve la de la cámara.
        Assert.Equal(["T3-CAM28: mínimo entre mangas 1,1 → 3,0 s (el de la cámara; sin producto)"], minimos.Aplicar(Array.Empty<MinimoEntreMangasRemoto>()));

        // Si la cámara se reinicia (cambió su calibración), el procesador nuevo toma el del producto que sigue vigente.
        minimos.Aplicar([new MinimoEntreMangasRemoto { Codigo = "T3-CAM28", SegundosProducto = 1.1, Origen = "PRODUCTO", Producto = "Rápido" }]);
        var (_, nuevo) = Cadena(minimos.De("T3-CAM28"), minimoCamara: 2.0);
        Assert.Equal(1.1, nuevo.SegundosMinimosEntrePasos);
    }

    [Fact]
    public void ConfiguracionEfectiva_IncluyeElMinimoYSuOrigen()
    {
        var minimo = new MinimoEntreMangasVivo();
        var o = Camara10.Opciones();
        o.Mangas.SegundosMinimosEntrePasos = 3.0;
        _ = new ProcesadorMangas(o, _salida, detectarParadas: false, minimo);
        Assert.EndsWith(", mínimo entre mangas 3,0 s (de la cámara)", ConfiguracionEfectiva.Texto(o, minimo));
        minimo.Actualizar("T3-CAM28", 1.1, "Rápido");
        Assert.EndsWith(", mínimo entre mangas 1,1 s (del producto Rápido; cámara 3,0 s)", ConfiguracionEfectiva.Texto(o, minimo));
        Assert.DoesNotContain("mínimo entre mangas", ConfiguracionEfectiva.Texto(o));   // sin el vivo, como antes
    }

    // ===================== El refresco no reinicia la cámara =====================

    private static CamaraRemota Remota(double? producto, string? origen)
    {
        var dto = new CamaraConfiguracionDto
        {
            Codigo = "T3-CAM28", Nombre = "Cámara 28", LineaId = 3, Funcion = "CONTEO", Cuenta = true, Magnitud = "MANGAS",
            MetodoDeteccion = "PASOS", DetectaParadas = true, UmbralDetencionSegundos = 300,
            CalibracionJson = """{"Mangas":{"Mesa":{"X":1,"Y":2,"Ancho":300,"Alto":400},"SegundosMinimosEntrePasos":3}}""",
            SegundosMinimosEntreMangasProducto = producto, OrigenMinimoEntreMangas = origen, ProductoMinimoEntreMangas = origen == "PRODUCTO" ? "Rápido" : null
        };
        return JsonSerializer.Deserialize<CamaraRemota>(JsonSerializer.Serialize(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web)), LoteConteo.Json)!;
    }

    private static OpcionesConteo BaseComun() => new()
    {
        Camara = string.Empty, Fuente = new OpcionesFuente { ArchivoCredenciales = Path.Combine(Path.GetTempPath(), "nvr.env") },
        Api = new OpcionesApi { CarpetaPendientes = "pendientes" }
    };

    [Fact]
    public void Refresco_SoloCambiaElMinimoDelProducto_MismaHuella_NoSeReinicia()
    {
        var sinProducto = PlanCamaras.Elegir([], [Remota(null, "CAMARA")], BaseComun()).Correr.Single();
        var conProducto = PlanCamaras.Elegir([], [Remota(1.1, "PRODUCTO")], BaseComun()).Correr.Single();

        Assert.Equal(sinProducto.Huella(), conProducto.Huella());
        Assert.Equal(3.0, conProducto.Mangas.SegundosMinimosEntrePasos);   // la calibración de la cámara no se toca

        // Y el registro toma el valor del producto de esa misma lista.
        var minimos = new MinimosEntreMangas();
        var (_, procesador) = Cadena(minimos.De("T3-CAM28"));
        Assert.Equal(["T3-CAM28: mínimo entre mangas 3,0 → 1,1 s (producto Rápido)"], minimos.Aplicar([Remota(1.1, "PRODUCTO")]));
        Assert.Equal(1.1, procesador.SegundosMinimosEntrePasos);
        Assert.Empty(minimos.Aplicar([Remota(1.1, "PRODUCTO")]));                  // mismo valor: sin log
    }

    [Fact]
    public void ApiAnteriorSinOrigen_NoTocaElMinimo()
    {
        var minimos = new MinimosEntreMangas();
        var (_, procesador) = Cadena(minimos.De("T3-CAM28"));
        Assert.Empty(minimos.Aplicar([Remota(1.1, null)]));   // sin origen la cámara no toma el del producto
        Assert.Equal(3.0, procesador.SegundosMinimosEntrePasos);
    }

    // ===================== Cliente del endpoint liviano =====================

    private sealed class ApiMinimos : HttpMessageHandler
    {
        public Func<HttpResponseMessage>? Responder { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("/" + ClienteConfiguracionCamaras.RutaMinimos, request.RequestUri!.AbsolutePath);
            Assert.Equal("clave", request.Headers.GetValues(PublicadorApi.HeaderClave).Single());
            return Responder is { } r ? Task.FromResult(r()) : throw new HttpRequestException("API caída");
        }
    }

    [Fact]
    public async Task ClienteMinimos_Responde_CaidaONoExiste_Null()
    {
        var carpeta = Path.Combine(Path.GetTempPath(), "psag-minimos-" + Guid.NewGuid().ToString("N"));
        try
        {
            var api = new ApiMinimos();
            var cliente = new ClienteConfiguracionCamaras(new OpcionesApi { CarpetaPendientes = carpeta, ClaveIngesta = "clave" },
                new HttpClient(api) { BaseAddress = new Uri("http://api/") }, NullLogger.Instance);

            api.Responder = () => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new[]
                {
                    new MinimoEntreMangasCamaraDto { Codigo = "T3-CAM28", SegundosProducto = 1.1, Origen = "PRODUCTO", Producto = "Rápido" }
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web)))
            };
            var lista = await cliente.ObtenerMinimosAsync(CancellationToken.None);
            var m = Assert.Single(lista!);
            Assert.Equal(("T3-CAM28", 1.1, "PRODUCTO", "Rápido"), (m.Codigo, m.SegundosProducto!.Value, m.Origen, m.Producto));

            api.Responder = null;                                                       // API caída: queda el último
            Assert.Null(await cliente.ObtenerMinimosAsync(CancellationToken.None));
            api.Responder = () => new HttpResponseMessage(HttpStatusCode.NotFound);     // API anterior sin el endpoint
            Assert.Null(await cliente.ObtenerMinimosAsync(CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(carpeta)) Directory.Delete(carpeta, recursive: true);
        }
    }
}
