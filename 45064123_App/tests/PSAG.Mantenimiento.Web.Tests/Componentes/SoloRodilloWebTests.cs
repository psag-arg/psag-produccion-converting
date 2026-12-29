using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Domain.Services;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages.Maestros;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1253 · Web del tilde "Detenciones: mirar solo el rodillo": Maestros → Líneas (tilde con ayuda y aviso sin rodillo, lo manda
/// al guardar), microcortes por turno y gráfico del tablero sin las paradas que no cuentan.
/// </summary>
public class SoloRodilloWebTests : TableroBunit
{
    private readonly Falso<ICatalogosService> _catalogos;

    public SoloRodilloWebTests()
    {
        ICatalogosService catalogos;
        (catalogos, _catalogos) = Falso<ICatalogosService>.Crear();
        Services.AddSingleton(catalogos);
        Permisos.Responder(nameof(IPermisosService.ObtenerAsync), _ => new PermisosUsuario(new PermisosMiosDto
        {
            Opciones = [new OpcionPermitidaDto { Codigo = Opciones.MaestrosLineas, Ver = true, Alta = true, Modificar = true }]
        }));
    }

    [Fact]
    public void Textos_SonLosDeLaRegla()
    {
        Assert.Equal(DetencionSoloRodilloReglas.TextoTilde, SoloRodilloUi.TextoTilde);
        Assert.Equal(DetencionSoloRodilloReglas.TextoAyuda, SoloRodilloUi.TextoAyuda);
    }

    private static readonly DateTimeOffset Desde = new(2026, 12, 29, 12, 0, 0, TimeSpan.FromHours(-3));

    private IRenderedComponent<Lineas> Pagina()
    {
        _catalogos.Responder(nameof(ICatalogosService.GetLineasAsync), _ => new List<LineaDto>
        {
            new() { LineaId = 1, Nombre = "TANGO 2", Activo = true, DetencionSoloRodillo = true, DetencionSoloRodilloDesde = Desde },
            new() { LineaId = 3, Nombre = "TANGO 3", Activo = true, DetencionSoloRodillo = true, DetencionSoloRodilloDesde = Desde,
                    AvisoSoloRodillo = "La cámara T3-CAM01 no mira el rodillo" },
            new() { LineaId = 4, Nombre = "FUTURA 2", Activo = true }
        });
        return RenderComponent<Lineas>();
    }

    [Fact]
    public void Lineas_ColumnaSoloRodillo_YModalConTildeAyudaYAviso()
    {
        var cut = Pagina();
        Assert.Contains("Sí", cut.Find("[data-testid=solo-rodillo-1]").TextContent);
        Assert.Contains("No", cut.Find("[data-testid=solo-rodillo-4]").TextContent);
        Assert.NotNull(cut.Find("[data-testid=solo-rodillo-3] .bi-exclamation-triangle"));
        Assert.Equal("700", cut.Find("[data-testid=velocidad-maxima-1]").TextContent.Trim());   // T-1251 ajuste: vacía = 700

        cut.FindAll("button.btn-outline-primary")[1].Click();              // editar TANGO 3
        Assert.True(cut.Find("[data-testid=tilde-solo-rodillo]").HasAttribute("checked"));
        Assert.Contains(SoloRodilloUi.TextoTilde, cut.Find("label[for=soloRodillo]").TextContent);
        var ayuda = cut.Find("[data-testid=ayuda-solo-rodillo]").TextContent;
        Assert.Contains(SoloRodilloUi.TextoAyuda, ayuda);
        Assert.Contains("29/12/2026 12:00", ayuda);
        Assert.Contains("T3-CAM01", cut.Find("[data-testid=aviso-solo-rodillo]").TextContent);   // avisa, no bloquea

        cut.Find("[data-testid=tilde-solo-rodillo]").Change(false);
        Assert.Empty(cut.FindAll("[data-testid=aviso-solo-rodillo]"));
        cut.FindAll(".modal-footer .btn-primary")[0].Click();
        var enviada = (LineaDto)_catalogos.Llamadas.Last(l => l.Metodo == nameof(ICatalogosService.UpdateLineaAsync)).Argumentos![0]!;
        Assert.Equal(3, enviada.LineaId);
        Assert.False(enviada.DetencionSoloRodillo);
    }

    [Fact]
    public void Lineas_EditarSinTocarElTilde_LoMandaComoEstaba()
    {
        var cut = Pagina();
        cut.FindAll("button.btn-outline-primary")[0].Click();              // TANGO 2
        cut.FindAll(".modal-footer .btn-primary")[0].Click();
        var enviada = (LineaDto)_catalogos.Llamadas.Last(l => l.Metodo == nameof(ICatalogosService.UpdateLineaAsync)).Argumentos![0]!;
        Assert.True(enviada.DetencionSoloRodillo);
    }

    private static ParadaCamaraDto P(int segundos, bool supera, bool noCuenta) => new()
    {
        TurnoProduccionId = 50, TurnoNombre = "Turno 1", CamaraId = 10, CamaraCodigo = "T2-CAM10", LineaNombre = "TANGO 2",
        FechaHoraInicio = Desde, DuracionSegundos = segundos, Tipo = noCuenta ? "SIN_MANGAS" : "PARADA", SuperaUmbral = supera, NoCuenta = noCuenta
    };

    [Fact]
    public void MicrocortesPorTurno_SinLasQueNoCuentan()
    {
        var fila = Assert.Single(ProduccionUi.MicrocortesPorTurno([P(90, false, true), P(120, false, true), P(420, true, true), P(60, false, false)]));
        Assert.Equal(1, fila.Microcortes);
        Assert.Equal(60, fila.SegundosMicrocortes);
        Assert.Equal(0, fila.Paradas);
    }

    [Fact]
    public void Tablero_SinEsosMicrocortes_NiMarcaEnElGrafico()
    {
        var t0 = new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.FromHours(-3));
        var t = new TableroTurnoDto
        {
            LineaNombre = "TANGO 2", TurnoCodigo = "T1", Abierto = true, SoloLectura = true,
            CifrasDetenciones = new CifrasDetencionesTableroDto { Microcortes = new CifraDetencionesDto { Cantidad = 0, Minutos = 0 }, PorcentajeMicrocortes = 0m },
            Velocidad = new VelocidadTableroDto
            {
                Desde = t0, EjeDesde = t0, EjeHasta = t0.AddHours(8), MetrosPorMinuto = [600m], Actual = 600m,
                UmbralDetencionSegundos = 300, UmbralDetencionTexto = "5 min", CamaraCreaDetenciones = true,
                Rangos =
                [
                    new() { Desde = t0, Minutos = 1, MetrosPorMinuto = 600m, Mangas = 20, MinutosCorrida = 1 },
                    // 09:12, 7 min con el rodillo girando: la API no la marca (NoCuenta).
                    new() { Desde = t0.AddMinutes(12), Minutos = 7, Parada = true, SegundosParada = 420, SuperaUmbral = false, NoCuenta = true },
                    new() { Desde = t0.AddMinutes(19), Minutos = 1, MetrosPorMinuto = 600m, Mangas = 20, MinutosCorrida = 1 }
                ]
            }
        };
        Assert.Empty(GraficosUi.ParadasMarcadas(t.Velocidad, []));
        var cut = Gerencial(t);
        cut.WaitForAssertion(() => Assert.Equal("0 min", cut.Find("[data-testid=micro-minutos]").TextContent.Trim()));
        Assert.Empty(cut.FindAll("[data-testid=velocidad-parada]"));
    }
}
