using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages.Maestros;
using PSAG.Mantenimiento.Web.Services;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1217 (bUnit) · Maestros → Parámetros línea + producto: "Mínimo entre mangas (s)" opcional, con la ayuda que dice el de
/// la cámara de mangas de la línea, el aviso en vivo por el ritmo del producto (se pueden saltear mangas / puede contar dos
/// veces) y la columna del listado. Datos de Tango 3: T3-CAM28 con 3 s; producto rápido 26.400 mangas en 480 min (1,09 s).
/// </summary>
public class MinimoEntreMangasWebTests : TestContext
{
    private Falso<IMaestrosProduccionService> _control = null!;

    public MinimoEntreMangasWebTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<ParametrosLineaProducto> Pantalla(params ParametroLineaProductoDto[] parametros)
    {
        var (maestros, control) = Falso<IMaestrosProduccionService>.Crear();
        _control = control;
        control.Responder(nameof(IMaestrosProduccionService.GetProductosAsync), _ => new List<ProductoMaestroDto>
        {
            new() { ProductoMaestroId = 1, Nombre = "Producto rápido", MetrosPorManga = 30m },
            new() { ProductoMaestroId = 2, Nombre = "Maxirollo 200", MetrosPorManga = 30m }
        });
        control.Responder(nameof(IMaestrosProduccionService.GetParametrosAsync), _ => parametros.ToList());
        control.Responder(nameof(IMaestrosProduccionService.GetMinimosCamaraAsync), _ => new List<MinimoCamaraLineaDto>
        {
            new() { LineaId = 7, CamaraCodigo = "T3-CAM28", CamaraNombre = "Cámara 28", Oficial = true, SegundosCalibracion = 3, Segundos = 3 }
        });
        control.Responder(nameof(IMaestrosProduccionService.GuardarParametroAsync), a => ((ParametroLineaProductoDto?, string?))((ParametroLineaProductoDto)a![0]!, null));
        var (catalogos, cc) = Falso<ICatalogosService>.Crear();
        cc.Responder(nameof(ICatalogosService.GetLineasAsync), _ => new List<LineaDto> { new() { LineaId = 7, Nombre = "TANGO 3" }, new() { LineaId = 8, Nombre = "SIN CÁMARA" } });
        var (permisos, cp) = Falso<IPermisosService>.Crear();
        cp.Responder(nameof(IPermisosService.ObtenerAsync), _ => PermisosUsuario.Ninguno);
        Services.AddSingleton(maestros);
        Services.AddSingleton(catalogos);
        Services.AddSingleton(permisos);
        return RenderComponent<ParametrosLineaProducto>();
    }

    private static ParametroLineaProductoDto Rapido(decimal? minimo, int lineaId = 7) => new()
    {
        ParametroLineaProductoId = 20, LineaId = lineaId, LineaNombre = lineaId == 7 ? "TANGO 3" : "SIN CÁMARA", ProductoMaestroId = 1,
        ProductoNombre = "Producto rápido", ProductoActivo = true, VigenteDesde = new DateOnly(2026, 12, 1), Habilitado = true,
        MangasObjetivoTurno = 26400, MinutosTurnoReferencia = 480, MetrosPorManga = 30m, SegundosMinimosEntreMangas = minimo, EstadoVigencia = "VIGENTE"
    };

    [Fact]
    public void Listado_ColumnaMinimo_ValorOElDeLaCamara()
    {
        var sinValor = Rapido(null);
        sinValor.ParametroLineaProductoId = 21; sinValor.ProductoMaestroId = 2; sinValor.ProductoNombre = "Maxirollo 200";
        var cut = Pantalla(Rapido(1.1m), sinValor);

        var celdas = cut.FindAll("[data-testid=minimo-mangas-fila]");
        Assert.Equal("1,1 s", celdas[0].TextContent.Trim());
        Assert.Equal("cámara (3,0 s)", celdas[1].TextContent.Trim());
    }

    [Fact]
    public void Formulario_Ayuda_ConElMinimoDeLaCamaraDeLaLinea_YAvisoEnVivo()
    {
        var cut = Pantalla(Rapido(null));
        cut.Find("button[title='Corregir esta fila']").Click();

        var ayuda = cut.Find("[data-testid=minimo-mangas-ayuda]").TextContent;
        Assert.Contains("Vacío o 0 = usa el de la cámara", ayuda);
        Assert.Contains("3,0 s", ayuda);
        Assert.Contains("T3-CAM28", ayuda);

        // Vacío: con el de la cámara (3 s) y una manga cada 1,09 s se pueden saltear mangas.
        var aviso = cut.Find("[data-testid=minimo-mangas-aviso]").TextContent;
        Assert.Contains("Con el de la cámara", aviso);
        Assert.Contains("se pueden saltear mangas", aviso);
        Assert.Contains("1,09 s", aviso);

        cut.Find("[data-testid=input-minimo-mangas]").Input("0.8");
        Assert.Empty(cut.FindAll("[data-testid=minimo-mangas-aviso]"));              // 73 % del intervalo: bien

        cut.Find("[data-testid=input-minimo-mangas]").Input("0.2");
        Assert.Contains("puede contar dos veces la misma manga", cut.Find("[data-testid=minimo-mangas-aviso]").TextContent);

        cut.Find("[data-testid=input-minimo-mangas]").Input("0");                   // 0 = el de la cámara
        Assert.Contains("Con el de la cámara", cut.Find("[data-testid=minimo-mangas-aviso]").TextContent);

        cut.Find("[data-testid=input-minimo-mangas]").Input("75");                  // fuera de rango: lo dice
        Assert.Contains("de 0,1 a 60 s", cut.Find("[data-testid=minimo-mangas-aviso]").TextContent);
    }

    [Fact]
    public void Formulario_LineaSinCamaraDeMangas_LoDice()
    {
        var cut = Pantalla(Rapido(null, lineaId: 8));
        cut.Find("button[title='Corregir esta fila']").Click();
        Assert.Contains("la línea no tiene cámara de mangas", cut.Find("[data-testid=minimo-mangas-ayuda]").TextContent);
        Assert.Empty(cut.FindAll("[data-testid=minimo-mangas-aviso]"));
    }

    [Fact]
    public void Guardar_MandaElMinimo()
    {
        var cut = Pantalla(Rapido(null));
        cut.Find("button[title='Corregir esta fila']").Click();
        cut.Find("[data-testid=input-minimo-mangas]").Input("1");
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Guardar").Click();

        var llamada = _control.Llamadas.Single(l => l.Metodo == nameof(IMaestrosProduccionService.GuardarParametroAsync));
        Assert.Equal(1m, ((ParametroLineaProductoDto)llamada.Argumentos![0]!).SegundosMinimosEntreMangas);
    }
}
