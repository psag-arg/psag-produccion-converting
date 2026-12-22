using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.ConteoCamara.Analisis;
using PSAG.Mantenimiento.ConteoCamara.Salida;
using Xunit.Abstractions;

namespace PSAG.Mantenimiento.ConteoCamara.Tests;

/// <summary>
/// T-1218 · Latencia de punta a punta del conteo de cámara al tablero, con la cadena real (vigilante de video → mangas →
/// minutos) y el reloj de los cuadros = reloj de pared (como en vivo, RelojCuadros).
/// <list type="bullet">
/// <item>Hoy: un minuto M llega a la base a M + 60 (el minuto) + 6 (cuadros retenidos por el vigilante, SegundosCongelado)
/// + 0..10 (cierre de la ventana de 10 s que cruza el minuto) + 0..30 (próximo envío, SegundosEntreEnvios) = 66..106 s,
/// 86 s en promedio. Como 10 y 30 dividen a 60, la fase queda fija desde que arranca la cámara: cada cámara tiene un atraso
/// CONSTANTE (la 10 en prod: 71 s) y el promedio entre arranques da ~85 s, lo medido.</item>
/// <item>Con el provisional (Api:SegundosEntreParciales = P): lo contado hasta hace ~6 s (vigilante) llega cada P s.</item>
/// </list>
/// </summary>
public class LatenciaTableroTests
{
    private readonly ITestOutputHelper _salida;

    public LatenciaTableroTests(ITestOutputHelper salida) => _salida = salida;

    /// <summary>Anota a qué hora (la del cuadro) salió cada minuto cerrado.</summary>
    private sealed class Reloj : ISalidaConteo
    {
        public DateTimeOffset Ahora;
        public List<(ConteoMinuto Minuto, DateTimeOffset Salio)> Minutos_ { get; } = [];
        public void Ventana(ResultadoVentana ventana) { }
        public void Minutos(IReadOnlyList<ConteoMinuto> minutos) => Minutos_.AddRange(minutos.Select(m => (m, Ahora)));
        public void Parada(ParadaDetectada parada) { }
        public void ParadaEnCurso(ParadaEnCurso parada) { }
        public void Alerta(AlertaVideo alerta) { }
    }

    /// <summary>Corre <paramref name="segundos"/> de cámara 10 en marcha arrancando <paramref name="arranque"/> s después de un minuto.</summary>
    private static (Reloj Salida, VigilanteVideo Cadena, Camara10 Cam) Correr(double arranque, double segundos, Action<VigilanteVideo, DateTimeOffset>? cadaCuadro = null)
    {
        var salida = new Reloj();
        var cadena = Analizadores.Crear(Camara10.Opciones(), salida);
        var cam = new Camara10();
        var cuadros = (int)Math.Round(segundos * Camara10.Fps);
        for (var i = 0; i < cuadros; i++)
        {
            var t = arranque + (double)i / Camara10.Fps;
            var hora = Camara10.T0.AddSeconds(t);
            salida.Ahora = hora;
            cadena.Cuadro(cam.Cuadro(true, t % 2.7 < 0.6), hora);
            cadaCuadro?.Invoke(cadena, hora);
        }
        return (salida, cadena, cam);
    }

    [Fact]
    public void Hoy_UnMinutoLlegaALaBase_66a106s_Unos85EnPromedio_ConstantePorCamara()
    {
        var atrasos = new List<double>();
        for (var arranque = 0.0; arranque < 10; arranque += 1)          // fase de las ventanas de 10 s
        {
            var (salida, _, _) = Correr(arranque, 5 * 60);
            for (var fase = 0; fase < 30; fase += 3)                    // fase del envío cada 30 s
            {
                var porCamara = new List<double>();
                foreach (var (m, salio) in salida.Minutos_.Where(x => x.Minuto.Minuto > Camara10.T0))
                {
                    // Primer envío (cada 30 s desde el arranque + fase) después de que el minuto salió del análisis.
                    var t = (salio - Camara10.T0).TotalSeconds;
                    var envio = arranque + fase + 30 * Math.Ceiling((t - arranque - fase) / 30);
                    porCamara.Add(envio - (m.Minuto - Camara10.T0).TotalSeconds);
                }
                Assert.True(porCamara.Max() - porCamara.Min() < 0.5, "con fases fijas el atraso de una cámara es constante");
                atrasos.Add(porCamara.Average());
            }
        }
        _salida.WriteLine($"atraso minuto → base: min {atrasos.Min():0.0} s, promedio {atrasos.Average():0.0} s, máx {atrasos.Max():0.0} s");
        Assert.InRange(atrasos.Min(), 66, 67);
        Assert.InRange(atrasos.Max(), 100, 106);           // grilla de fases de a 1 s y 3 s: el máximo continuo es ~106
        Assert.InRange(atrasos.Average(), 83, 87);            // 60 + 6 + 4,5 + 13,5 en esta grilla (86 continuo)
    }

    [Fact]
    public void Provisional_VaUnos6sAtrasDelVideo_YNoCambiaLosMinutosCerrados()
    {
        // Mismo video con y sin fotos del provisional en cada cuadro: los minutos cerrados (lo oficial) son idénticos.
        var sin = Correr(3, 4 * 60).Salida.Minutos_.Select(x => x.Minuto).ToList();
        var fotos = new List<(DateTimeOffset Hora, IReadOnlyList<ConteoMinuto> EnCurso)>();
        var con = Correr(3, 4 * 60, (c, hora) => fotos.Add((hora, c.MinutosEnCurso()))).Salida.Minutos_.Select(x => x.Minuto).ToList();
        Assert.Equal(sin, con);

        // A mitad de un minuto, el provisional de ese minuto tiene las mangas que pasaron hasta ~6-8 s antes.
        var mitad = Camara10.T0.AddMinutes(2).AddSeconds(40);
        var foto = fotos.Last(f => f.Hora <= mitad).EnCurso;
        var delMinuto = foto.Where(m => m.Minuto == Camara10.T0.AddMinutes(2)).Sum(m => m.Rollos);
        var reales = Enumerable.Range(0, 1000).Select(k => 2.7 * k).Count(t => t >= 120 && t < 120 + 40 - 6);
        _salida.WriteLine($"provisional del minuto a los 40 s: {delMinuto} mangas; reales hasta 6 s antes: {reales}");
        Assert.InRange(delMinuto, reales - 1, reales + 1);
        // Y al cerrar el minuto, el cerrado es lo que se suma (el provisional se descarta).
        var cerrado = con.Where(m => m.Minuto == Camara10.T0.AddMinutes(2)).Sum(m => m.Rollos);
        Assert.InRange(cerrado, 21, 24);                                // 60 / 2,7 = 22,2
    }

    [Fact]
    public async Task Publicador_ElParcialLlevaLoQueEsperaElEnvio_ElCerradoGana_YSeLimpiaAlConfirmar()
    {
        var carpeta = Path.Combine(Path.GetTempPath(), "psag-parcial-" + Guid.NewGuid().ToString("N"));
        try
        {
            var api = new ApiFalsa();
            var ahora = new DateTimeOffset(2026, 12, 22, 12, 20, 40, TimeSpan.FromHours(-3));
            var o = new OpcionesConteo { Camara = "T2-CAM10" };
            o.Api.CarpetaPendientes = carpeta;
            o.Api.ClaveIngesta = "clave";
            var p = new PublicadorApi(o, new HttpClient(api) { BaseAddress = new Uri("http://api/") }, NullLogger.Instance, () => ahora);
            var m19 = new ConteoMinuto(ahora.AddSeconds(-100), 1, 22, 60, 0, 0, 0);       // 12:19 cerrado, espera el envío
            var m20 = new ConteoMinuto(new DateTimeOffset(2026, 12, 22, 12, 20, 0, TimeSpan.FromHours(-3)), 1, 12, 34, 0, 0, 26);
            p.Minutos([m19 with { Minuto = new DateTimeOffset(2026, 12, 22, 12, 19, 0, TimeSpan.FromHours(-3)) }]);

            var parcial = p.ArmarParcial([m20, m20 with { Minuto = new DateTimeOffset(2026, 12, 22, 12, 19, 0, TimeSpan.FromHours(-3)), Rollos = 5 }]);
            Assert.Equal([(19, 22m), (20, 12m)], parcial.Minutos.Select(m => (m.Minuto.Minute, m.Cantidad)));   // el cerrado gana

            p.GuardarPendiente();                                                  // escrito en un lote: sigue en el parcial
            Assert.Equal(2, p.ArmarParcial([m20]).Minutos.Count);
            await p.EnviarPendientesAsync(CancellationToken.None);                 // la API lo aceptó: ya está en la base
            Assert.Equal([20], p.ArmarParcial([m20]).Minutos.Select(m => m.Minuto.Minute));

            Assert.True(await p.EnviarParcialAsync(parcial, CancellationToken.None));
            Assert.Equal("T2-CAM10", api.Recibidos.Last());
            Assert.Equal(0, p.Pendientes);                                         // el parcial no deja nada en disco
        }
        finally
        {
            if (Directory.Exists(carpeta)) Directory.Delete(carpeta, recursive: true);
        }
    }
}
