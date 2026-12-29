using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1253 (bUnit): al declarar una detención, los campos obligatorios que faltan se marcan en rojo con su mensaje abajo,
/// el aviso de arriba dice todo lo que falta y no se envía nada a la API. Al completarlos se envía. Equipo y detalle de
/// falla siguen opcionales. Vale para el formulario de la cámara (pantalla, Mis pendientes y modal del tablero) y para la
/// declaración manual.
/// </summary>
public class DeclaracionCamposObligatoriosTests : TestContext
{
    private readonly Falso<IDeclaracionDetencionService> _declaracion;
    private readonly Falso<IDetencionesService> _detenciones;
    private readonly Falso<ICatalogosService> _catalogos;

    public DeclaracionCamposObligatoriosTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        IDeclaracionDetencionService declaracion; IDetencionesService detenciones; ICatalogosService catalogos;
        (declaracion, _declaracion) = Falso<IDeclaracionDetencionService>.Crear();
        (detenciones, _detenciones) = Falso<IDetencionesService>.Crear();
        (catalogos, _catalogos) = Falso<ICatalogosService>.Crear();
        Services.AddSingleton(declaracion);
        Services.AddSingleton(detenciones);
        Services.AddSingleton(catalogos);

        _catalogos.Responder(nameof(ICatalogosService.GetTiposFallaAsync), _ => new List<TipoFallaDto> { new() { TipoFallaId = 3, Nombre = "Mecánica", Activo = true } });
        _catalogos.Responder(nameof(ICatalogosService.GetLineasAsync), _ => new List<LineaDto> { new() { LineaId = 1, Nombre = "TANGO 2", Activo = true } });
        _declaracion.Responder(nameof(IDeclaracionDetencionService.GetAsync), a => new DeclaracionDetencionDto
        {
            DetencionId = (long)a![0]!, Codigo = "DET-20261229-000001", LineaId = 1, LineaNombre = "TANGO 2", TurnoNombre = "Turno 1",
            EstadoActual = "PENDIENTE_JUSTIFICACION", EstadoActualDescripcion = "Pendiente", PendienteDeclaracion = true
        });
        _declaracion.Responder(nameof(IDeclaracionDetencionService.DeclararAsync), _ =>
            ((DeclararDetencionResponse?)new DeclararDetencionResponse { DetencionId = 1, Codigo = "DET-20261229-000001", MinutosEfectivos = 6 }, (string?)null));
    }

    private bool Declaro => _declaracion.Llamadas.Any(l => l.Metodo == nameof(IDeclaracionDetencionService.DeclararAsync));

    [Fact]
    public void FormularioCamara_SinNada_MarcaLosCamposQueFaltan_YNoEnvia()
    {
        var cut = RenderComponent<FormularioDeclaracion>(p => p.Add(x => x.DetencionId, 1L));
        Assert.Empty(cut.FindAll(".is-invalid"));   // antes de intentar guardar, nada en rojo

        cut.Find("[data-testid=guardar-declaracion]").Click();

        Assert.False(Declaro);
        Assert.Contains("is-invalid", cut.Find("[data-testid=tipo-falla]").ClassName);
        Assert.Contains("is-invalid", cut.Find("[data-testid=descripcion]").ClassName);
        Assert.Contains("is-invalid", cut.Find("[data-testid=hora-arranque]").ClassName);
        Assert.Contains("is-invalid", cut.Find("[data-testid=minutos]").ClassName);
        Assert.Equal(CamposDeclaracionUi.MensajeTipoFalla, cut.Find($"[data-testid=falta-{CamposDeclaracionUi.TipoFalla}]").TextContent);
        Assert.Equal(CamposDeclaracionUi.MensajeDescripcion, cut.Find($"[data-testid=falta-{CamposDeclaracionUi.Descripcion}]").TextContent);
        Assert.Equal(CamposDeclaracionUi.MensajeTiempoDeclaracion, cut.Find($"[data-testid=falta-{CamposDeclaracionUi.Minutos}]").TextContent);
        var aviso = cut.Find("[data-testid=error-declaracion]").TextContent;
        Assert.Contains(CamposDeclaracionUi.MensajeTipoFalla, aviso);
        Assert.Contains(CamposDeclaracionUi.MensajeDescripcion, aviso);
        Assert.Contains(CamposDeclaracionUi.MensajeTiempoDeclaracion, aviso);
    }

    [Fact]
    public void FormularioCamara_SoloFaltaElTipo_MarcaSoloEse_YAlElegirloSeEnviaSinEquipoNiDetalle()
    {
        var cut = RenderComponent<FormularioDeclaracion>(p => p.Add(x => x.DetencionId, 1L));
        cut.Find("[data-testid=minutos]").Change("6");
        cut.Find("[data-testid=descripcion]").Change("Se trabó la cortadora");
        cut.Find("[data-testid=guardar-declaracion]").Click();

        Assert.False(Declaro);
        Assert.Single(cut.FindAll(".is-invalid"));
        Assert.Contains("is-invalid", cut.Find("[data-testid=tipo-falla]").ClassName);

        cut.Find("[data-testid=tipo-falla]").Change("3");
        Assert.Empty(cut.FindAll(".is-invalid"));   // se actualiza al completarlo
        cut.Find("[data-testid=guardar-declaracion]").Click();

        var llamada = Assert.Single(_declaracion.Llamadas, l => l.Metodo == nameof(IDeclaracionDetencionService.DeclararAsync));
        var pedido = Assert.IsType<DeclararDetencionRequest>(llamada.Argumentos![1]);
        Assert.Equal(3, pedido.TipoFallaId);
        Assert.Null(pedido.EquipoId);
        Assert.Null(pedido.DetalleFallaId);
        Assert.NotNull(cut.Find("[data-testid=declarada-ok]"));
    }

    [Fact]
    public void DeclaracionManual_SinNada_MarcaLosCamposQueFaltan_YNoEnvia()
    {
        var cut = RenderComponent<DeclararDetencionManual>();
        cut.Find("button.btn-primary").Click();   // Guardar detención manual

        Assert.DoesNotContain(_detenciones.Llamadas, l => l.Metodo == nameof(IDetencionesService.CrearDetencionAsync));
        Assert.Equal(CamposDeclaracionUi.MensajeHoras, cut.Find($"[data-testid=falta-{CamposDeclaracionUi.Horas}]").TextContent);
        Assert.Equal(CamposDeclaracionUi.MensajeTipoFalla, cut.Find($"[data-testid=falta-{CamposDeclaracionUi.TipoFalla}]").TextContent);
        Assert.Equal(CamposDeclaracionUi.MensajeMotivo, cut.Find($"[data-testid=falta-{CamposDeclaracionUi.Descripcion}]").TextContent);
        // Con una sola línea viene elegida: la máquina no falta.
        Assert.Empty(cut.FindAll($"[data-testid=falta-{CamposDeclaracionUi.Linea}]"));
        Assert.Equal(4, cut.FindAll(".is-invalid").Count);   // desde, hasta, tipo de falla y motivo
        Assert.Contains(CamposDeclaracionUi.MensajeTipoFalla, cut.Find(".alert-danger").TextContent);
    }

    [Fact]
    public void Reglas_MismosCamposQueLaApi()
    {
        Assert.Empty(CamposDeclaracionUi.Declaracion(3, "Atasco", null, 5));
        Assert.Empty(CamposDeclaracionUi.Declaracion(3, "Atasco", new TimeOnly(10, 5), null));
        Assert.Equal([CamposDeclaracionUi.TipoFalla, CamposDeclaracionUi.Descripcion, CamposDeclaracionUi.HoraArranque, CamposDeclaracionUi.Minutos],
            CamposDeclaracionUi.Declaracion(null, " ", null, 0).Keys);
        Assert.Equal([CamposDeclaracionUi.Linea, CamposDeclaracionUi.TipoFalla, CamposDeclaracionUi.Descripcion, CamposDeclaracionUi.Minutos],
            CamposDeclaracionUi.Alta(0, null, "", false).Keys);
        Assert.Empty(CamposDeclaracionUi.Alta(1, 3, "Atasco", true));
    }
}
