using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.ConteoCamara.Analisis;
using PSAG.Mantenimiento.ConteoCamara.Salida;

namespace PSAG.Mantenimiento.ConteoCamara.Tests;

/// <summary>
/// T-1218 · Renombrar una cámara en Maestros (prod: T3-CAM28 → T3-CAM29, CamaraId 4) no pierde minutos: lo que la API
/// rechazó con el código viejo queda en la carpeta vieja y, al refrescar la configuración, pasa a la nueva con el código nuevo.
/// </summary>
public sealed class RenombrarCamaraTests : IDisposable
{
    private static readonly TimeSpan Planta = TimeSpan.FromHours(-3);
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), "psag-renombrar-" + Guid.NewGuid().ToString("N"));
    private readonly ApiFalsa _api = new();
    private DateTimeOffset _ahora = new(2026, 12, 22, 12, 19, 40, Planta);

    public void Dispose()
    {
        if (Directory.Exists(_raiz)) Directory.Delete(_raiz, recursive: true);
    }

    private string Carpeta(string codigo) => Path.Combine(_raiz, codigo);

    private PublicadorApi Publicador(string codigo)
    {
        var o = new OpcionesConteo { Camara = codigo };
        o.Api.CarpetaPendientes = Carpeta(codigo);
        o.Api.ClaveIngesta = "clave";
        return new PublicadorApi(o, new HttpClient(_api) { BaseAddress = new Uri("http://api/") }, NullLogger.Instance, () => _ahora);
    }

    private static ConteoMinuto Minuto(int hora, int minuto, double cantidad) =>
        new(new DateTimeOffset(2026, 12, 22, hora, minuto, 0, Planta), 1, cantidad, 60, 0, 0, 0);

    private static IEnumerable<LoteConteo> Lotes(string carpeta) => Directory.Exists(carpeta)
        ? Directory.GetFiles(carpeta, "lote-*.json").Order(StringComparer.Ordinal)
            .Select(f => JsonSerializer.Deserialize<LoteConteo>(File.ReadAllText(f), LoteConteo.Json)!)
        : [];

    [Fact]
    public async Task LotesRechazadosConElCodigoViejo_PasanAlNuevo_YSeMandan()
    {
        // La API ya no conoce T3-CAM28 (la renombraron): como en prod, 400 con el mismo motivo para todos.
        _api.Responder = c => c == "T3-CAM28"
            ? (HttpStatusCode.BadRequest, JsonSerializer.Serialize(new { detail = "No existe la cámara T3-CAM28 o está inactiva." }))
            : (HttpStatusCode.OK, "{}");
        var vieja = Publicador("T3-CAM28");
        vieja.Minutos([Minuto(12, 18, 20)]);
        vieja.GuardarPendiente();
        await vieja.EnviarPendientesAsync(CancellationToken.None);
        vieja.Minutos([Minuto(12, 19, 21)]);
        vieja.GuardarPendiente();
        for (var i = 0; i < 4; i++)
            await vieja.EnviarPendientesAsync(CancellationToken.None);
        // Al refrescar la configuración la cámara vieja se detiene: el minuto en curso va a minuto-en-curso.json.
        vieja.Minutos([new ConteoMinuto(new DateTimeOffset(2026, 12, 22, 12, 19, 0, Planta).AddMinutes(1), 1, 7, 30, 0, 0, 30)]);
        _ahora = new DateTimeOffset(2026, 12, 22, 12, 20, 30, Planta);
        vieja.GuardarPendiente(apartarMinutoEnCurso: true);

        // Nada se perdió ni fue a rechazados\: quedó en la carpeta vieja.
        Assert.Equal(2, Lotes(Carpeta("T3-CAM28")).Count());
        Assert.False(Directory.Exists(Path.Combine(Carpeta("T3-CAM28"), PublicadorApi.CarpetaRechazados)));

        var movidos = PendientesRenombrados.Mover(Carpeta("T3-CAM28"), Carpeta("T3-CAM29"), "T3-CAM28", "T3-CAM29");

        Assert.Equal(2, movidos);
        Assert.Empty(Lotes(Carpeta("T3-CAM28")));
        Assert.False(File.Exists(Path.Combine(Carpeta("T3-CAM28"), PublicadorApi.ArchivoMinutoEnCurso)));
        Assert.All(Lotes(Carpeta("T3-CAM29")), l => Assert.Equal("T3-CAM29", l.Camara));
        Assert.Equal([12 * 60 + 18, 12 * 60 + 19], Lotes(Carpeta("T3-CAM29")).SelectMany(l => l.Minutos).Select(m => m.Minuto.Hour * 60 + m.Minuto.Minute));

        // La cámara arranca con el código nuevo: completa el minuto que quedó a medias y manda todo.
        _api.Recibidos.Clear();
        var nueva = Publicador("T3-CAM29");
        nueva.Minutos([new ConteoMinuto(new DateTimeOffset(2026, 12, 22, 12, 20, 0, Planta), 1, 8, 28, 0, 0, 32)]);
        nueva.GuardarPendiente();
        await nueva.EnviarPendientesAsync(CancellationToken.None);
        Assert.Equal(["T3-CAM29", "T3-CAM29", "T3-CAM29"], _api.Recibidos);
        Assert.Equal(0, nueva.Pendientes);
    }

    [Fact]
    public void Mover_SoloLotesDelCodigoViejo_YNoTocaLaMismaCarpeta()
    {
        Directory.CreateDirectory(Carpeta("comun"));
        File.WriteAllText(Path.Combine(Carpeta("comun"), "lote-00000000000000001-a.json"),
            JsonSerializer.Serialize(new LoteConteo { Camara = "T2-CAM09" }, LoteConteo.Json));
        File.WriteAllText(Path.Combine(Carpeta("comun"), "lote-00000000000000002-b.json"),
            JsonSerializer.Serialize(new LoteConteo { Camara = "T3-CAM28" }, LoteConteo.Json));
        Directory.CreateDirectory(Path.Combine(Carpeta("comun"), PublicadorApi.CarpetaRechazados));
        File.WriteAllText(Path.Combine(Carpeta("comun"), PublicadorApi.CarpetaRechazados, "lote-00000000000000003-c.json"),
            JsonSerializer.Serialize(new LoteConteo { Camara = "T3-CAM28" }, LoteConteo.Json));

        Assert.Equal(0, PendientesRenombrados.Mover(Carpeta("comun"), Carpeta("comun"), "T3-CAM28", "T3-CAM29"));
        Assert.Equal(2, PendientesRenombrados.Mover(Carpeta("comun"), Carpeta("T3-CAM29"), "T3-CAM28", "T3-CAM29"));

        Assert.Equal(["T2-CAM09"], Lotes(Carpeta("comun")).Select(l => l.Camara));        // la de otra cámara queda
        Assert.Equal(["T3-CAM29"], Lotes(Carpeta("T3-CAM29")).Select(l => l.Camara));
        Assert.Equal(["T3-CAM29"], Lotes(Path.Combine(Carpeta("T3-CAM29"), PublicadorApi.CarpetaRechazados)).Select(l => l.Camara));
    }

    [Fact]
    public void Renombrada_PorCamaraIdDeLaApi()
    {
        // Como llega de la API (CamaraConfiguracionDto → JSON → CamaraRemota).
        var dto = new PSAG.Mantenimiento.Application.DTOs.Camaras.CamaraConfiguracionDto
        {
            CamaraId = 4, Codigo = "T3-CAM29", Funcion = "CONTEO", MetodoDeteccion = "PASOS", DetectaParadas = true, Canal = 29
        };
        var remota = JsonSerializer.Deserialize<CamaraRemota>(
            JsonSerializer.Serialize(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web)), LoteConteo.Json)!;
        var (correr, sin) = PlanCamaras.Elegir([new OpcionesConteo { Camara = "T3-CAM29", Metodo = MetodosConteo.Mangas }], [remota]);
        Assert.Empty(sin);
        Assert.Equal(4, Assert.Single(correr).CamaraId);

        Assert.Same(correr[0], ServicioConteo.Renombrada(new OpcionesConteo { Camara = "T3-CAM28", CamaraId = 4 }, correr));
        Assert.Null(ServicioConteo.Renombrada(new OpcionesConteo { Camara = "T3-CAM29", CamaraId = 4 }, correr));   // misma
        Assert.Null(ServicioConteo.Renombrada(new OpcionesConteo { Camara = "T3-CAM28" }, correr));                 // API anterior
        // El id no cambia la huella (renombrar ya la cambia por el código; nada más).
        Assert.DoesNotContain("CamaraId", correr[0].Huella());
    }
}
