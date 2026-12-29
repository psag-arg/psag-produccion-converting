using Bunit;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// Integración 2do paquete (T-1218 + T-1143-2d + T-1252/T-1251): el tablero único del operador con "Ver otro turno" convive
/// con el refresco sólo del turno abierto (T-1218) y con las marcas de paradas del gráfico de velocidad de 1 minuto (T-1252):
/// el modal de la parada funciona en el turno que se está mirando, en sólo lectura si no es el suyo.
/// </summary>
public class Integracion2TableroTests : TableroBunit
{
    private static readonly DateOnly Hoy = new(2026, 12, 29);
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 13, 0, 0, TimeSpan.FromHours(-3));

    private static VelocidadTableroDto Velocidad() => new()
    {
        Desde = T0, EjeDesde = T0, EjeHasta = T0.AddHours(8), MetrosPorMinuto = [600m], Actual = 600m,
        UmbralDetencionSegundos = 300, UmbralDetencionTexto = "5 min", CamaraCreaDetenciones = true,
        Rangos =
        [
            new RangoVelocidadDto { Desde = T0, Minutos = 1, MetrosPorMinuto = 600m, Mangas = 20, MinutosCorrida = 1 },
            new RangoVelocidadDto { Desde = T0.AddMinutes(1), Minutos = 10, Parada = true, SegundosParada = 600, SuperaUmbral = true, DetencionIds = [21] },
            new RangoVelocidadDto { Desde = T0.AddMinutes(11), Minutos = 1, MetrosPorMinuto = 600m, Mangas = 20, MinutosCorrida = 1 }
        ]
    };

    private static TableroTurnoDto Turno(long id, int linea, string lineaNombre, string codigo, bool abierto, bool soloLectura)
    {
        var t = ConPendiente(soloLectura, puedeDeclarar: !soloLectura);
        t.TurnoProduccionId = id;
        t.LineaId = linea;
        t.LineaNombre = lineaNombre;
        t.TurnoCodigo = codigo;
        t.FechaProduccion = Hoy;
        t.Abierto = abierto;
        t.Velocidad = Velocidad();
        t.Detenciones =
        [
            new DetencionTableroDto
            {
                DetencionId = 21, Codigo = "DET-20261229-000021", FechaHoraParada = T0.AddMinutes(1), PendienteDeclaracion = true,
                SegundosDetectados = 600, Cuenta = true, EstadoActual = "PENDIENTE_JUSTIFICACION",
                EstadoActualDescripcion = "Pendiente de declaración", OrigenRegistro = "CAMARA"
            }
        ];
        return t;
    }

    /// <summary>Obligado en su T2 abierto de TANGO 2 (50); FUTURA 1 (2) tiene su T2 abierto (62) y un T1 cerrado (61).</summary>
    private IRenderedComponent<PSAG.Mantenimiento.Web.Pages.Produccion.TableroOperador> Operador()
    {
        Tablero.Responder(nameof(ITableroService.GetTurnosAsync), _ => new TurnosTableroDto
        {
            Fecha = Hoy,
            Lineas = [new LineaTableroDto { LineaId = 1, Nombre = "TANGO 2" }, new LineaTableroDto { LineaId = 2, Nombre = "FUTURA 1" }],
            Turnos =
            [
                new TurnoTableroItemDto { TurnoProduccionId = 50, LineaId = 1, TurnoCodigo = "T2", Abierto = true, InicioProgramado = T0 },
                new TurnoTableroItemDto { TurnoProduccionId = 61, LineaId = 2, TurnoCodigo = "T1", InicioProgramado = T0.AddHours(-8) },
                new TurnoTableroItemDto { TurnoProduccionId = 62, LineaId = 2, TurnoCodigo = "T2", Abierto = true, InicioProgramado = T0 }
            ]
        });
        // La API (T-1143-2d): el obligado mirando otro turno, sólo lectura y sin declarar, aunque esté abierto.
        Tablero.Responder(nameof(ITableroService.GetTurnoGerencialAsync), a => (long)a![0]! switch
        {
            61 => Turno(61, 2, "FUTURA 1", "T1", abierto: false, soloLectura: true),
            _ => Turno(62, 2, "FUTURA 1", "T2", abierto: true, soloLectura: true)
        });
        return DelOperador(Turno(50, 1, "TANGO 2", "T2", abierto: true, soloLectura: false));
    }

    private static void VerTurno(IRenderedComponent<PSAG.Mantenimiento.Web.Pages.Produccion.TableroOperador> cut, long id)
    {
        cut.Find("[data-testid=boton-ver-otro]").Click();
        cut.Find("#otro-linea").Change("2");
        cut.Find($"[data-testid=otro-turnos] button[data-turno='{id}']").Click();
    }

    [Fact]
    public void SuTurno_ParadaDelGrafico_DeclaraDesdeElModal_YLeyendaPorMinuto()
    {
        var cut = Operador();
        Assert.Contains("un punto por minuto de corrida", cut.Find("[data-testid=velocidad-rangos]").TextContent);   // T-1251
        cut.Find("[data-testid=ind-velocidad] [data-testid=velocidad-parada]").Click();
        Assert.Equal("false", cut.Find("[data-testid=modal-detalle]").GetAttribute("data-solo-lectura"));
        var item = Assert.Single(cut.FindAll("[data-testid=lista-detenciones-parada] [data-testid=item-detencion]"));
        Assert.NotNull(item.QuerySelector(".boton-declarar"));
    }

    [Theory]
    [InlineData(61L)]   // otro turno cerrado
    [InlineData(62L)]   // otro turno abierto (otra línea): igual sólo lectura
    public void OtroTurno_ParadaDelGrafico_AbreSusDetenciones_EnSoloLectura(long id)
    {
        var cut = Operador();
        VerTurno(cut, id);
        Assert.NotNull(cut.Find("[data-testid=cartel-otro-turno]"));

        cut.Find("[data-testid=ind-velocidad] [data-testid=velocidad-parada]").Click();
        Assert.Equal("true", cut.Find("[data-testid=modal-detalle]").GetAttribute("data-solo-lectura"));
        var item = Assert.Single(cut.FindAll("[data-testid=lista-detenciones-parada] [data-testid=item-detencion]"));
        Assert.Contains("DET-20261229-000021", item.TextContent);
        Assert.Null(item.QuerySelector(".boton-declarar"));
        Assert.Contains("10 min a declarar", cut.Find("[data-testid=modal-parada]").TextContent);
    }

    [Fact]
    public void VolverASuTurno_ElModalDeLaParadaVuelveADeclarar()
    {
        var cut = Operador();
        VerTurno(cut, 62);
        cut.Find("[data-testid=volver-mi-turno]").Click();
        cut.Find("[data-testid=ind-velocidad] [data-testid=velocidad-parada]").Click();
        Assert.Equal("false", cut.Find("[data-testid=modal-detalle]").GetAttribute("data-solo-lectura"));
        Assert.NotNull(cut.Find("[data-testid=lista-detenciones-parada] .boton-declarar"));
    }

    /// <summary>
    /// T-1218 + T-1143-2d: "Ver otro turno" (sólo lectura) no se sigue en línea ni tiene refresco rápido, aunque ese turno
    /// esté abierto: cerrado no se refresca; abierto, sólo el refresco lento. El turno propio / de la línea sigue igual.
    /// </summary>
    [Fact]
    public void OtroTurno_SinSeguimientoEnLineaNiRefrescoRapido()
    {
        Assert.False(TableroUi.SeguirEnLinea(turnoAbierto: true, otroTurno: true));
        Assert.False(TableroUi.SeguirEnLinea(turnoAbierto: false, otroTurno: true));
        Assert.True(TableroUi.SeguirEnLinea(turnoAbierto: true, otroTurno: false));
        foreach (var conectado in new[] { false, true })
        {
            Assert.Null(TableroUi.EsperaRefresco(false, gerencial: false, conectado, otroTurno: true));
            Assert.Equal(TableroUi.RefrescoConectado, TableroUi.EsperaRefresco(true, gerencial: false, conectado, otroTurno: true));
        }
        Assert.Equal(TableroUi.RefrescoRespaldo, TableroUi.EsperaRefresco(true, gerencial: false, conectado: false));
        Assert.True(TableroUi.RefrescoConectado > TableroUi.RefrescoRespaldo);
    }
}
