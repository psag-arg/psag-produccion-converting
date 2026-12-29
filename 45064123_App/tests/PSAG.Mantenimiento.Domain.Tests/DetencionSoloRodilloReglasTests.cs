using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1253 · "Detenciones: mirar solo el rodillo" (<see cref="DetencionSoloRodilloReglas"/>): SÍ/NO × PARADA/SIN_MANGAS × bajo/sobre
/// umbral × antes/después de la fecha del tilde; snapshot de la parada, guardado del tilde y aviso sin rodillo.
/// </summary>
public class DetencionSoloRodilloReglasTests
{
    private static readonly DateTimeOffset Tilde = new(2026, 12, 29, 5, 0, 0, TimeSpan.FromHours(-3));

    private static ParadaCamara Parada(TipoParadaCamara tipo, DateTimeOffset inicio, int segundos, DateTimeOffset? soloRodilloDesde) => new()
    {
        FechaHoraInicio = inicio, FechaHoraFin = inicio.AddSeconds(segundos), DuracionSegundos = segundos, Tipo = tipo,
        UmbralSegundos = 300, SuperaUmbral = DetencionCamaraReglas.SuperaUmbral(inicio, inicio.AddSeconds(segundos), 300),
        NoCuentaSoloRodillo = DetencionSoloRodilloReglas.MarcaAlIngresar(soloRodilloDesde, tipo, inicio)
    };

    public static TheoryData<bool, TipoParadaCamara, int, bool, bool, bool> Casos => new()
    {
        // tilde, tipo, segundos, después del tilde, ⇒ microcorte, ⇒ detención
        { true, TipoParadaCamara.SIN_MANGAS, 60, true, false, false },     // rodillo girando: nada, aunque sea corta
        { true, TipoParadaCamara.SIN_MANGAS, 3600, true, false, false },   // ni aunque dure una hora
        { true, TipoParadaCamara.PARADA, 60, true, true, false },          // rodillo parado: el umbral decide
        { true, TipoParadaCamara.PARADA, 600, true, false, true },
        { true, TipoParadaCamara.SIN_MANGAS, 60, false, true, false },     // anterior al tilde: como antes
        { true, TipoParadaCamara.SIN_MANGAS, 600, false, false, true },
        { false, TipoParadaCamara.SIN_MANGAS, 60, true, true, false },     // tilde en NO: como siempre
        { false, TipoParadaCamara.SIN_MANGAS, 600, true, false, true },
        { false, TipoParadaCamara.PARADA, 60, true, true, false },
        { false, TipoParadaCamara.PARADA, 600, true, false, true },
    };

    [Theory]
    [MemberData(nameof(Casos))]
    public void Regla_SiNo_Tipo_Umbral_Fecha(bool tildado, TipoParadaCamara tipo, int segundos, bool despues, bool microcorte, bool detencion)
    {
        var inicio = despues ? Tilde.AddMinutes(1) : Tilde.AddMinutes(-10);
        var p = Parada(tipo, inicio, segundos, tildado ? Tilde : null);

        Assert.Equal(microcorte, DetencionSoloRodilloReglas.EsMicrocorte(p));
        Assert.Equal(detencion, DetencionSoloRodilloReglas.EsDetencion(p));
        Assert.Equal(!(microcorte || detencion), DetencionSoloRodilloReglas.NoCuenta(tildado ? Tilde : null, tipo, inicio));
    }

    [Fact]
    public void MarcaAlIngresar_NullSinTilde_TrueSoloSinMangasDesdeElTilde()
    {
        Assert.Null(DetencionSoloRodilloReglas.MarcaAlIngresar(null, TipoParadaCamara.SIN_MANGAS, Tilde));
        Assert.Null(DetencionSoloRodilloReglas.MarcaAlIngresar(Tilde, TipoParadaCamara.SIN_MANGAS, Tilde.AddSeconds(-1)));
        Assert.True(DetencionSoloRodilloReglas.MarcaAlIngresar(Tilde, TipoParadaCamara.SIN_MANGAS, Tilde));   // inclusive
        Assert.False(DetencionSoloRodilloReglas.MarcaAlIngresar(Tilde, TipoParadaCamara.PARADA, Tilde));
        Assert.False(DetencionSoloRodilloReglas.MarcaAlIngresar(Tilde, TipoParadaCamara.ACUMULACION, Tilde));
    }

    [Fact]
    public void ParadaRegistradaSinMarca_Cuenta_AunqueDespuesSeTilde()
    {
        // Snapshot: la anterior al script 50 (o con la línea en NO al ingresar) cuenta siempre; destildar no cambia las marcadas.
        var vieja = Parada(TipoParadaCamara.SIN_MANGAS, Tilde.AddMinutes(1), 60, null);
        var marcada = Parada(TipoParadaCamara.SIN_MANGAS, Tilde.AddMinutes(1), 60, Tilde);
        Assert.True(DetencionSoloRodilloReglas.EsMicrocorte(vieja));
        Assert.False(DetencionSoloRodilloReglas.Cuenta(marcada));
    }

    [Fact]
    public void DesdeAlGuardar_TildarPoneAhora_ConservaLaFecha_DestildarLimpia_NullNoCambia()
    {
        var ahora = Tilde.AddDays(1);
        Assert.Equal(ahora, DetencionSoloRodilloReglas.DesdeAlGuardar(true, null, ahora));
        Assert.Equal(Tilde, DetencionSoloRodilloReglas.DesdeAlGuardar(true, Tilde, ahora));
        Assert.Null(DetencionSoloRodilloReglas.DesdeAlGuardar(false, Tilde, ahora));
        Assert.Equal(Tilde, DetencionSoloRodilloReglas.DesdeAlGuardar(null, Tilde, ahora));
        Assert.Null(DetencionSoloRodilloReglas.DesdeAlGuardar(null, null, ahora));
    }

    private static Camara Cam(string codigo, bool detecta = true, string? calibracion = null) => new()
    {
        Codigo = codigo, Activo = true, Habilitada = true, DetectaParadas = detecta, MetodoDeteccion = MetodoDeteccionCamara.Pasos,
        CalibracionJson = calibracion
    };

    [Fact]
    public void AvisoSinRodillo_SinCamaraQueDetecte_OCalibracionSinRodillo_AvisaSinBloquear()
    {
        Assert.Null(DetencionSoloRodilloReglas.AvisoSinRodillo([Cam("T2-CAM10")]));                       // calibración del servicio
        Assert.Null(DetencionSoloRodilloReglas.AvisoSinRodillo([Cam("T2-CAM10", calibracion: """{"Mangas":{"UsarRodillo":true}}""")]));
        Assert.Contains("no tiene una cámara", DetencionSoloRodilloReglas.AvisoSinRodillo([Cam("T2-CAM08", detecta: false)]));
        var aviso = DetencionSoloRodilloReglas.AvisoSinRodillo([Cam("T3-CAM01", calibracion: """{"Mangas":{"UsarRodillo":false}}""")]);
        Assert.Contains("T3-CAM01", aviso);
        Assert.Contains("no mira el rodillo", aviso);
    }
}
