using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · 2c (bUnit): solapa "Declaraciones de la línea de otros turnos" (sólo lectura): columnas pedidas, rango por
/// defecto que elige la API, filtro de fechas y el código que abre el modal de N1. Y la solapa sólo para el obligado.
/// </summary>
public class DeclaradasLineaTests : MisPendientesBunit
{
    private static DeclaracionesLineaDto Datos(bool hayMas = false) => new()
    {
        Desde = new DateOnly(2026, 11, 16), Hasta = new DateOnly(2026, 12, 16), Limite = 500, HayMas = hayMas,
        Items =
        [
            new DeclaracionLineaDto
            {
                DetencionId = 31, Codigo = "DET-20261215-000031", Fecha = new DateOnly(2026, 12, 15), LineaNombre = "TANGO 2",
                TurnoNombre = "Turno 2", OperadorNombre = "Oper Dos",
                FechaHoraParada = new DateTimeOffset(2026, 12, 15, 14, 5, 0, TimeSpan.FromHours(-3)),
                FechaHoraArranque = new DateTimeOffset(2026, 12, 15, 14, 32, 0, TimeSpan.FromHours(-3)),
                MinutosEfectivos = 27, EquipoNombre = "Cortadora", TipoFallaNombre = "Mecánica", DetalleFallaNombre = "Cuchilla rota",
                Descripcion = "Se rompió la cuchilla", EstadoActual = "REGISTRADA"
            }
        ]
    };

    private void ApiDevuelve(DeclaracionesLineaDto? dto, string? error = null) =>
        Analisis.Responder(nameof(IAnalisisService.GetDeclaradasDeLineaAsync), _ => (dto, error));

    [Fact]
    public void MuestraLasColumnasPedidas_YElRangoQueEligioLaApi()
    {
        ApiDevuelve(Datos());
        var cut = RenderComponent<DeclaradasLinea>();

        var encabezados = cut.FindAll("[data-testid=tabla-declaradas-linea] th").Select(t => t.TextContent.Trim()).ToList();
        Assert.Equal(["Código", "Fecha", "Turno", "Operador", "Hora de parada", "Minutos", "Equipo", "Tipo y detalle de falla", "Descripción"], encabezados);
        var fila = cut.Find("[data-testid=tabla-declaradas-linea] tbody tr").TextContent;
        foreach (var texto in new[] { "DET-20261215-000031", "15/12/2026", "Turno 2", "Oper Dos", "14:05–14:32", "27 min", "Cortadora", "Mecánica", "Cuchilla rota", "Se rompió la cuchilla" })
            Assert.Contains(texto, fila);
        Assert.Equal("2026-11-16", cut.Find("[data-testid=declaradas-desde]").GetAttribute("value"));
        Assert.Equal("2026-12-16", cut.Find("[data-testid=declaradas-hasta]").GetAttribute("value"));
        // La primera consulta va sin fechas (la API usa los últimos 30 días)
        var primera = Analisis.Llamadas.First(l => l.Metodo == nameof(IAnalisisService.GetDeclaradasDeLineaAsync));
        Assert.Null(primera.Argumentos![0]);
        Assert.Null(primera.Argumentos[1]);
        // Sólo lectura: ningún botón de acción además del filtro y los códigos
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Contains("Declarar"));
    }

    [Fact]
    public void FiltroDeFechas_ConsultaConEsasFechas()
    {
        ApiDevuelve(Datos());
        var cut = RenderComponent<DeclaradasLinea>();
        cut.Find("[data-testid=declaradas-desde]").Change("2026-01-01");
        cut.Find("[data-testid=declaradas-hasta]").Change("2026-02-01");
        cut.Find("[data-testid=declaradas-buscar]").Click();

        var ultima = Analisis.Llamadas.Last(l => l.Metodo == nameof(IAnalisisService.GetDeclaradasDeLineaAsync));
        Assert.Equal(new DateOnly(2026, 1, 1), ultima.Argumentos![0]);
        Assert.Equal(new DateOnly(2026, 2, 1), ultima.Argumentos[1]);
    }

    [Fact]
    public void ElCodigoAbreElModalDeSoloLectura()
    {
        ApiDevuelve(Datos());
        Detenciones.Detalles[31] = new DetencionDetalleDto { DetencionId = 31, Codigo = "DET-20261215-000031", EstadoActual = "REGISTRADA" };
        var cut = RenderComponent<DeclaradasLinea>();
        cut.Find("[data-testid=codigo-declarada]").Click();
        Assert.Equal("true", cut.Find("[data-testid=modal-detencion-resumen]").GetAttribute("data-solo-lectura"));
        Assert.Equal([31L], Detenciones.Pedidas);
    }

    [Fact]
    public void ErrorDeLaApi_YTopeDeFilas_SeAvisan()
    {
        ApiDevuelve(null, "Elegí un rango de hasta 366 días.");
        var cut = RenderComponent<DeclaradasLinea>();
        Assert.Contains("366", cut.Find("[data-testid=declaradas-error]").TextContent);

        ApiDevuelve(Datos(hayMas: true));
        cut.Find("[data-testid=declaradas-buscar]").Click();
        Assert.Contains("500", cut.Find("[data-testid=declaradas-hay-mas]").TextContent);
    }

    [Fact]
    public void Solapa_SoloParaElObligado()
    {
        ApiDevuelve(Datos());
        var operario = Pagina(new MisPendientesDto { VeDeclaracion = true, ObligadoATurno = true }, "OPERARIO");
        var solapa = operario.FindAll(".nav-tabs button").Single(b => b.TextContent.Contains("Declaraciones de la línea de otros turnos"));
        solapa.Click();
        Assert.NotNull(operario.Find("[data-testid=tabla-declaradas-linea]"));
    }

    [Fact]
    public void Solapa_ElSupervisorNoLaVe()
    {
        var sup = Pagina(new MisPendientesDto { VeDeclaracion = true }, "SUPERVISOR");
        Assert.DoesNotContain(sup.FindAll(".nav-tabs button"), b => b.TextContent.Contains("Declaraciones de la línea"));
    }
}
