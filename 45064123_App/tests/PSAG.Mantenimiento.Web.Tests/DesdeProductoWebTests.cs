using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests;

/// <summary>
/// T-1114 · "¿Desde qué hora corre este producto?" en Inicio de turno: la pregunta aparece sólo si el producto elegido es
/// distinto del vigente, con las opciones válidas, la validación de la hora y el resumen de lo que va a pasar.
/// </summary>
public class DesdeProductoWebTests
{
    private static DateTimeOffset H(int hora, int minuto = 0) => new(2026, 11, 19, hora, minuto, 0, TimeSpan.FromHours(-3));
    private static readonly DateTimeOffset Ahora = H(5, 20);

    private static OpcionTurnoProduccionDto Heredado() => new()
    {
        LineaId = 1, LineaNombre = "TANGO 2", ProductoActualId = 30, ProductoActualNombre = "SH 30", ProductoSinConfirmar = true,
        InicioTurno = H(5), FinTurno = H(13), ProductoActualDesde = H(5), DesdeReemplazo = H(5), DesdeMinimo = H(5), DesdeSugerido = "INICIO",
        Productos = [new ProductoHabilitadoDto { ProductoMaestroId = 30, Nombre = "SH 30" }, new ProductoHabilitadoDto { ProductoMaestroId = 50, Nombre = "SH 50" }]
    };

    private static OpcionTurnoProduccionDto DeOtro() => new()
    {
        LineaId = 1, ProductoActualId = 30, ProductoActualNombre = "SH 30", ProductoActualDeOtro = true,
        InicioTurno = H(5), FinTurno = H(13), ProductoActualDesde = H(9), DesdeMinimo = H(9), DesdeSugerido = "AHORA",
        Productos = [new ProductoHabilitadoDto { ProductoMaestroId = 30 }, new ProductoHabilitadoDto { ProductoMaestroId = 50 }]
    };

    [Fact]
    public void Preguntar_SoloSiElProductoCambia()
    {
        Assert.True(DesdeProductoUi.Preguntar(Heredado(), 50));
        Assert.False(DesdeProductoUi.Preguntar(Heredado(), 30));     // mismo producto: confirma, sin pregunta
        Assert.False(DesdeProductoUi.Preguntar(Heredado(), null));
    }

    [Fact]
    public void Opciones_DesdeElInicioSoloSiEsValida()
    {
        var conInicio = DesdeProductoUi.Opciones(Heredado(), Ahora);
        Assert.Equal(["INICIO", "AHORA", "HORA"], conInicio.Select(o => o.Codigo));
        Assert.Equal("Desde el inicio del turno (05:00)", conInicio[0].Texto);
        Assert.Equal("Desde ahora (05:20)", conInicio[1].Texto);
        Assert.Equal("INICIO", DesdeProductoUi.Sugerida(Heredado()));

        // Declarado por otro: no se reemplaza desde el login.
        Assert.Equal(["AHORA", "HORA"], DesdeProductoUi.Opciones(DeOtro(), H(10)).Select(o => o.Codigo));
        Assert.Equal("AHORA", DesdeProductoUi.Sugerida(DeOtro()));

        // Tramo propio que empezó después del inicio: "desde que empezó".
        var propio = Heredado();
        propio.ProductoSinConfirmar = false;
        propio.ProductoActualDesde = propio.DesdeReemplazo = H(9, 15);
        Assert.Equal("Desde que empezó SH 30 (09:15)", DesdeProductoUi.Opciones(propio, H(10))[0].Texto);

        // Sin producto vigente pero con un tramo ya cerrado a las 08:00: no es "desde que empezó".
        var sinVigente = Heredado();
        sinVigente.ProductoActualId = null;
        sinVigente.ProductoActualNombre = null;
        sinVigente.ProductoSinConfirmar = false;
        sinVigente.ProductoActualDesde = null;
        sinVigente.DesdeReemplazo = sinVigente.DesdeMinimo = H(8);
        Assert.Equal("Desde que terminó el producto anterior (08:00)", DesdeProductoUi.Opciones(sinVigente, H(10))[0].Texto);
    }

    [Theory]
    [InlineData("05:10", null)]
    [InlineData("5:10", null)]
    [InlineData("04:50", "La hora no puede ser anterior al inicio del turno (05:00).")]
    [InlineData("05:30", "La hora no puede ser posterior a ahora (05:20).")]
    [InlineData("xx", "Indicá la hora en formato hh:mm (por ejemplo 05:20).")]
    public void ValidarHora(string hora, string? error) =>
        Assert.Equal(error, DesdeProductoUi.Validar(Heredado(), "HORA", hora, Ahora));

    /// <summary>
    /// Bug de la prueba en el navegador: Blazor entrega el change de un input type="time" como "17:30:00" (aunque el
    /// navegador muestre 17:30). Antes eso daba "Indicá la hora en formato hh:mm" y dejaba el botón deshabilitado.
    /// </summary>
    [Fact]
    public void HoraDelInputTime_ConSegundos_SeAcepta_YSeNormaliza()
    {
        Assert.Equal(new TimeOnly(17, 30), DesdeProductoUi.LeerHora("17:30:00"));
        Assert.Equal("17:30", DesdeProductoUi.NormalizarHora("17:30:00"));
        Assert.Equal("05:10", DesdeProductoUi.NormalizarHora("5:10"));
        Assert.Equal("xx", DesdeProductoUi.NormalizarHora("xx"));
        Assert.Null(DesdeProductoUi.NormalizarHora(null));
        Assert.Null(DesdeProductoUi.Validar(DeOtro(), "HORA", "09:30:00", H(10)));
        Assert.Equal("SH 30 queda hasta las 05:10 (lo confirmás hasta esa hora) y SH 50 corre desde las 05:10.",
            DesdeProductoUi.Resumen(Heredado(), "SH 50", "HORA", "05:10:00", Ahora));
    }

    [Fact]
    public void ValidarHora_DeclaradoPorOtro_TieneQueSerPosteriorASuDesde()
    {
        Assert.Contains("posterior a las 09:00", DesdeProductoUi.Validar(DeOtro(), "HORA", "09:00", H(10)));
        Assert.Contains("posterior a las 09:00", DesdeProductoUi.Validar(DeOtro(), "HORA", "08:00", H(10)));
        Assert.Null(DesdeProductoUi.Validar(DeOtro(), "HORA", "09:30", H(10)));
    }

    [Fact]
    public void Resumen_DeLoQueVaAPasar()
    {
        Assert.Equal("El turno queda con SH 50 desde las 05:00; se reemplaza SH 30 (heredado).",
            DesdeProductoUi.Resumen(Heredado(), "SH 50", "INICIO", null, Ahora));
        Assert.Equal("SH 30 queda hasta las 05:20 (lo confirmás hasta esa hora) y SH 50 corre desde las 05:20.",
            DesdeProductoUi.Resumen(Heredado(), "SH 50", "AHORA", null, Ahora));
        Assert.Equal("SH 30 queda hasta las 05:10 (lo confirmás hasta esa hora) y SH 50 corre desde las 05:10.",
            DesdeProductoUi.Resumen(Heredado(), "SH 50", "HORA", "05:10", Ahora));
        Assert.Equal("El turno queda con SH 50 desde las 05:00; se reemplaza SH 30 (heredado).",
            DesdeProductoUi.Resumen(Heredado(), "SH 50", "HORA", "05:00", Ahora));
        Assert.Null(DesdeProductoUi.Resumen(Heredado(), "SH 50", "HORA", "05:30", Ahora));
    }

    [Fact]
    public void InstanteDeHora_T3CruzaMedianoche()
    {
        var t3 = new OpcionTurnoProduccionDto { InicioTurno = H(21), FinTurno = H(21).AddHours(8) };
        Assert.Equal(H(21).AddHours(5), DesdeProductoUi.InstanteDeHora(t3, new TimeOnly(2, 0)));
        Assert.Equal(H(20, 50), DesdeProductoUi.InstanteDeHora(t3, new TimeOnly(20, 50)));
    }

    private static async Task<string> RenderAsync(Dictionary<string, object?> parametros)
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<PreguntaDesdeProducto>(ParameterView.FromDictionary(parametros))).ToHtmlString());
    }

    [Fact]
    public async Task Pregunta_MuestraHoras_Opciones_YResumen()
    {
        var html = await RenderAsync(new()
        {
            ["Opcion"] = Heredado(), ["ProductoNuevo"] = "SH 50", ["Ahora"] = Ahora, ["Elegida"] = "INICIO"
        });
        Assert.Contains("¿Desde qué hora corre SH 50?", html);
        Assert.Contains("Inicio del turno: <strong>05:00</strong>", html);
        Assert.Contains("Ahora: <strong>05:20</strong>", html);
        Assert.Contains("Desde el inicio del turno (05:00)", html);
        Assert.Contains("Desde otra hora", html);
        Assert.Contains("se reemplaza SH 30 (heredado)", html);
        Assert.DoesNotContain("hora-desde", html);

        var conHora = await RenderAsync(new()
        {
            ["Opcion"] = Heredado(), ["ProductoNuevo"] = "SH 50", ["Ahora"] = Ahora, ["Elegida"] = "HORA", ["Hora"] = "05:40"
        });
        Assert.Contains("hora-desde", conHora);
        Assert.Contains("no puede ser posterior a ahora", conHora);
        Assert.DoesNotContain("resumen-desde", conHora);
    }
}
