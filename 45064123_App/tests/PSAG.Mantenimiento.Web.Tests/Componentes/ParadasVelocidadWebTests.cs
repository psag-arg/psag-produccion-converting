using Bunit;
using Microsoft.AspNetCore.Components.Web;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1252 · Gráfico de velocidad del tablero: las paradas que llegan al umbral de detención de la cámara muestran sus minutos
/// (los de la detención registrada, como la lista del tablero) y el clic abre sus detenciones en el modal del tablero, en el
/// operador y en el gerencial; turno cerrado: sólo lectura. Lógica pura (GraficosUi) y bUnit.
/// </summary>
public class ParadasVelocidadWebTests : TableroBunit
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 13, 0, 0, TimeSpan.FromHours(-3));

    private static RangoVelocidadDto Corrida(int minuto) => new() { Desde = T0.AddMinutes(minuto), Minutos = 1, MetrosPorMinuto = 600m, Mangas = 20, MinutosCorrida = 1 };

    private static RangoVelocidadDto Parada(int minuto, int minutos, bool supera, params long[] ids) => new()
    {
        Desde = T0.AddMinutes(minuto), Minutos = minutos, Parada = true, SegundosParada = minutos * 60, SuperaUmbral = supera, DetencionIds = ids.ToList()
    };

    private static DetencionTableroDto Pendiente(long id, int segundos) => new()
    {
        DetencionId = id, Codigo = $"DET-20261229-{id:000000}", FechaHoraParada = T0.AddMinutes(1), PendienteDeclaracion = true,
        SegundosDetectados = segundos, Cuenta = true, EstadoActual = "PENDIENTE_JUSTIFICACION", EstadoActualDescripcion = "Pendiente de declaración",
        OrigenRegistro = "CAMARA"
    };

    private static DetencionTableroDto Declarada(long id, int minutos) => new()
    {
        DetencionId = id, Codigo = $"DET-20261229-{id:000000}", FechaHoraParada = T0.AddMinutes(1), FechaHoraArranque = T0.AddMinutes(1 + minutos),
        MinutosEfectivos = minutos, Cuenta = true, EstadoActual = "REGISTRADA", EstadoActualDescripcion = "Registrada", OrigenRegistro = "CAMARA"
    };

    /// <summary>
    /// 13:01–13:11 parada de 10 min con la detención 21 (pendiente, 610 s detectados); 13:20 parada de 4 min (no llega al
    /// umbral); 13:30 parada de 8 min sin detención registrada.
    /// </summary>
    private static VelocidadTableroDto Velocidad(bool creaDetenciones = true) => new()
    {
        Desde = T0, EjeDesde = T0, EjeHasta = T0.AddHours(8), MetrosPorMinuto = [600m], Actual = 600m,
        UmbralDetencionSegundos = 300, UmbralDetencionTexto = "5 min", CamaraCreaDetenciones = creaDetenciones,
        Rangos = [Corrida(0), Parada(1, 10, true, 21), Corrida(11), Parada(20, 4, false), Corrida(24), Parada(30, 8, true), Corrida(38)]
    };

    // ===================== Lógica pura (GraficosUi) =====================

    [Fact]
    public void Marcadas_LasQueLleganAlUmbral_ConSuDetencionYMinutos_LasCortasNo()
    {
        var paradas = GraficosUi.ParadasMarcadas(Velocidad(), [Pendiente(21, 610)]);

        Assert.Equal([T0.AddMinutes(1), T0.AddMinutes(30)], paradas.Select(p => p.Desde));       // la de 4 min no se marca
        Assert.Equal(21, Assert.Single(paradas[0].Detenciones).DetencionId);
        Assert.Equal("10 min a declarar", paradas[0].TextoMinutos);                             // los detectados de la pendiente
        Assert.Contains("DET-20261229-000021: 10 min a declarar", paradas[0].Tooltip);
        Assert.True(paradas[1].SinDetencion);
        Assert.Equal("8 min", paradas[1].TextoMinutos);                                          // la duración del tramo del gráfico
        Assert.Contains(GraficosUi.TextoSinDetencion, paradas[1].Tooltip);
        Assert.DoesNotContain("no crea detenciones", paradas[1].Tooltip);
    }

    [Fact]
    public void Minutos_LosDeLaDetencion_DeclaradaVsPendiente_NoLosDelGrafico()
    {
        // El tramo del gráfico dice 10 min, la detención declarada 12: manda la detención (MinutosEfectivos).
        Assert.Equal("12 min", GraficosUi.ParadasMarcadas(Velocidad(), [Declarada(21, 12)])[0].TextoMinutos);
        // Pendiente de menos de un minuto: en segundos, como la lista ("40 s").
        Assert.Equal("40 s a declarar", GraficosUi.TextoMinutosDetencion(Pendiente(21, 40)));
        // Varias detenciones en la misma parada: la suma (declarada 12 + pendiente 610 s ≈ 10).
        var v = Velocidad();
        v.Rangos[1].DetencionIds = [21, 22];
        Assert.Equal("22 min", GraficosUi.ParadasMarcadas(v, [Declarada(21, 12), Pendiente(22, 610)])[0].TextoMinutos);
    }

    [Fact]
    public void UmbralDistinto_LaApiMarcaOtras_YLaWebSigueLaMarca()
    {
        // Con la cámara en 3 min, la API marca también la de 4 min (SuperaUmbral): la Web no decide con un 5 fijo.
        var v = Velocidad();
        v.UmbralDetencionSegundos = 180;
        v.Rangos[3].SuperaUmbral = true;
        Assert.Equal(3, GraficosUi.ParadasMarcadas(v, []).Count);
    }

    [Fact]
    public void SinDetencion_CamaraQueNoCreaDetenciones_LoDice()
    {
        var p = GraficosUi.ParadasMarcadas(Velocidad(creaDetenciones: false), [])[1];
        Assert.Contains("sin detención registrada (la cámara no crea detenciones)", p.Tooltip);
    }

    [Fact]
    public void ApiVieja_SinMarcas_NoMarcaNada()
    {
        var v = Velocidad();
        foreach (var r in v.Rangos) { r.SuperaUmbral = false; r.DetencionIds = []; }
        Assert.Empty(GraficosUi.ParadasMarcadas(v, [Pendiente(21, 610)]));
    }

    // ===================== bUnit: el gráfico =====================

    private IRenderedComponent<LineaVelocidad> Grafico(List<GraficosUi.ParadaGrafico> elegidas, params DetencionTableroDto[] detenciones) =>
        RenderComponent<LineaVelocidad>(p => p
            .Add(x => x.Velocidad, Velocidad())
            .Add(x => x.Detenciones, detenciones)
            .Add(x => x.AlElegirParada, (GraficosUi.ParadaGrafico pg) => elegidas.Add(pg)));

    [Fact]
    public void Grafico_TooltipConLosMinutos_YLasCortasSinMarca()
    {
        var cut = Grafico([], Pendiente(21, 610));

        var paradas = cut.FindAll("[data-testid=velocidad-parada]");
        Assert.Equal(2, paradas.Count);
        Assert.Equal("13:01", paradas[0].GetAttribute("data-desde"));
        Assert.Equal("10 min a declarar", paradas[0].GetAttribute("data-minutos"));
        Assert.Equal("21", paradas[0].GetAttribute("data-detenciones"));
        Assert.Contains("DET-20261229-000021: 10 min a declarar", paradas[0].QuerySelector("title")!.TextContent);
        Assert.Contains("sin detención registrada", paradas[1].QuerySelector("title")!.TextContent);
        Assert.DoesNotContain(paradas, p => p.GetAttribute("data-desde") == "13:20");
    }

    [Fact]
    public void Grafico_SinDetencionesDelTablero_NoMarca()
    {
        var cut = RenderComponent<LineaVelocidad>(p => p.Add(x => x.Velocidad, Velocidad()));
        Assert.Empty(cut.FindAll("[data-testid=velocidad-parada]"));
    }

    [Fact]
    public void Grafico_ClicConMouse_Abre_SinDetencionSoloLoDice()
    {
        var elegidas = new List<GraficosUi.ParadaGrafico>();
        var cut = Grafico(elegidas, Pendiente(21, 610));

        cut.FindAll("[data-testid=velocidad-parada]")[0].Click();
        Assert.Equal(21, Assert.Single(Assert.Single(elegidas).Detenciones).DetencionId);

        cut.FindAll("[data-testid=velocidad-parada]")[1].Click();                        // sin detención: no abre
        Assert.Single(elegidas);
        Assert.Contains(GraficosUi.TextoSinDetencion, cut.Find("[data-testid=velocidad-parada-etiqueta]").TextContent);
    }

    [Fact]
    public void Grafico_Tablet_UnToqueMuestra_ElSegundoAbre()
    {
        var elegidas = new List<GraficosUi.ParadaGrafico>();
        var cut = Grafico(elegidas, Pendiente(21, 610));

        var parada = cut.FindAll("[data-testid=velocidad-parada]")[0];
        parada.PointerDown(new PointerEventArgs { PointerType = "touch" });
        cut.FindAll("[data-testid=velocidad-parada]")[0].Click();
        Assert.Empty(elegidas);
        var etiqueta = cut.Find("[data-testid=velocidad-parada-etiqueta]").TextContent;
        Assert.Contains("10 min a declarar", etiqueta);
        Assert.Contains("DET-20261229-000021", etiqueta);

        parada = cut.FindAll("[data-testid=velocidad-parada]")[0];
        parada.PointerDown(new PointerEventArgs { PointerType = "touch" });
        cut.FindAll("[data-testid=velocidad-parada]")[0].Click();
        Assert.Single(elegidas);
    }

    // ===================== bUnit: el tablero (operador y gerencial) =====================

    private static TableroTurnoDto Tablero(bool abierto, bool soloLectura, bool puedeDeclarar) => new()
    {
        LineaNombre = "TANGO 2", TurnoCodigo = "T2", Abierto = abierto, SoloLectura = soloLectura, PuedeDeclarar = puedeDeclarar,
        Velocidad = Velocidad(),
        Detenciones = [Pendiente(21, 610), Declarada(30, 7)]     // la 30 es de otra hora: no es de la parada
    };

    private static void ClicParada(IRenderedComponent<PSAG.Mantenimiento.Web.Pages.Produccion.TableroOperador> cut) =>
        cut.Find("[data-testid=ind-velocidad] [data-testid=velocidad-parada]").Click();

    [Fact]
    public void Operador_ClicEnLaParada_AbreSusDetenciones_YPuedeDeclarar()
    {
        var cut = DelOperador(Tablero(abierto: true, soloLectura: false, puedeDeclarar: true));
        ClicParada(cut);

        var modal = cut.Find("[data-testid=modal-detalle]");
        Assert.Equal("false", modal.GetAttribute("data-solo-lectura"));
        Assert.Contains("10 min a declarar", cut.Find("[data-testid=modal-parada]").TextContent);
        var item = Assert.Single(cut.FindAll("[data-testid=lista-detenciones-parada] [data-testid=item-detencion]"));
        Assert.Contains("DET-20261229-000021", item.TextContent);
        Assert.DoesNotContain("DET-20261229-000030", cut.Find("[data-testid=lista-detenciones-parada]").TextContent);
        Assert.NotNull(item.QuerySelector(".boton-declarar"));
    }

    [Fact]
    public void Gerencial_TurnoCerrado_SoloLectura()
    {
        var cut = Gerencial(Tablero(abierto: false, soloLectura: true, puedeDeclarar: true));
        ClicParada(cut);

        Assert.Equal("true", cut.Find("[data-testid=modal-detalle]").GetAttribute("data-solo-lectura"));
        Assert.Single(cut.FindAll("[data-testid=lista-detenciones-parada] [data-testid=item-detencion]"));
        Assert.Empty(cut.FindAll("[data-testid=lista-detenciones-parada] .boton-declarar"));
        Assert.Contains("el turno está cerrado", cut.Find("[data-testid=parada-solo-lectura]").TextContent);
    }

    [Fact]
    public void Gerencial_TurnoAbierto_SinPermisoDeDeclarar_SoloLectura()
    {
        var sin = Gerencial(Tablero(abierto: true, soloLectura: true, puedeDeclarar: false));
        ClicParada(sin);
        Assert.Equal("true", sin.Find("[data-testid=modal-detalle]").GetAttribute("data-solo-lectura"));
        Assert.Empty(sin.FindAll("[data-testid=lista-detenciones-parada] .boton-declarar"));
        Assert.Contains("operador del turno o un supervisor", sin.Find("[data-testid=parada-solo-lectura]").TextContent);
    }

    [Fact]
    public void Gerencial_TurnoAbierto_ConPermiso_Declara()
    {
        var con = Gerencial(Tablero(abierto: true, soloLectura: true, puedeDeclarar: true));
        ClicParada(con);
        Assert.Equal("false", con.Find("[data-testid=modal-detalle]").GetAttribute("data-solo-lectura"));
        Assert.Single(con.FindAll("[data-testid=lista-detenciones-parada] .boton-declarar"));
    }

    [Fact]
    public void DesdeElModalDeVelocidad_AbreLaParada_YVuelve()
    {
        var cut = Gerencial(Tablero(abierto: false, soloLectura: true, puedeDeclarar: false));
        cut.Find("[data-testid=ind-velocidad] button.boton-tablet").Click();          // Ver detalle
        cut.Find("[data-testid=modal-detalle] [data-testid=velocidad-parada]").Click();

        Assert.NotNull(cut.Find("[data-testid=lista-detenciones-parada]"));
        cut.Find("[data-testid=volver-velocidad]").Click();
        Assert.Empty(cut.FindAll("[data-testid=lista-detenciones-parada]"));
        Assert.NotNull(cut.Find("[data-testid=modal-detalle] [data-testid=linea-velocidad]"));
    }
}
