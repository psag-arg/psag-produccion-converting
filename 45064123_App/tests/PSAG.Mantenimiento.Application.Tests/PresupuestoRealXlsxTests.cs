using ClosedXML.Excel;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Implementations;

namespace PSAG.Mantenimiento.Application.Tests;

/// <summary>
/// T-1143 · N6c (unidad, sin base): el libro de Presupuesto vs. real. Columnas por magnitud (MANGAS/BOLSONES con
/// objetivo y %, las demás sólo el real), "Sin datos" / "Sin objetivo" como texto (nunca 0) y estado de cada detención.
/// </summary>
public class PresupuestoRealXlsxTests
{
    private static ComparacionProduccionDto C(string m, decimal? real, decimal? objetivo, decimal? porcentaje, string estado) =>
        new() { Magnitud = m, Real = real, Objetivo = objetivo, Porcentaje = porcentaje, Estado = estado };

    [Fact]
    public void Encabezados_PorMagnitud()
    {
        var e = PresupuestoRealXlsx.EncabezadosTurnos(["MANGAS", "PAQUETES", "BOLSONES", "PALLETS"]);
        Assert.Equal(["Clave", "Fecha de producción", "Línea", "Turno", "Estado", "Provisorio",
            "Mangas objetivo", "Mangas real", "Mangas %", "Paquetes real", "Bolsones objetivo", "Bolsones real", "Bolsones %", "Pallets real"],
            e.Take(14));
        Assert.Contains("Eficiencia % (mangas)", e);
        Assert.Equal("Detenciones largas", e[^1]);
    }

    [Fact]
    public void SinDatos_YSinObjetivo_ComoTexto_NuncaCero()
    {
        var fila = new FilaPresupuestoRealDto
        {
            Clave = "9", TurnoProduccionId = 9, LineaNombre = "TANGO 2", TurnoNombre = "Turno 1", FechaProduccion = new DateOnly(2026, 12, 15),
            Produccion = [C("MANGAS", null, 1400, null, "SIN_DATOS"), C("PALLETS", 12, null, null, "SIN_OBJETIVO")],
            Eficiencia = C("MANGAS", null, 1400, null, "SIN_DATOS")
        };
        var p = new PresupuestoRealDto
        {
            Desde = new DateOnly(2026, 12, 15), Hasta = new DateOnly(2026, 12, 15), Magnitudes = ["MANGAS", "PALLETS"],
            Filas = [fila], Total = new FilaPresupuestoRealDto { Clave = "total", Turnos = 1, Produccion = fila.Produccion, Eficiencia = fila.Eficiencia }
        };
        var det = new Dictionary<long, List<DetencionTurnoDto>>
        {
            [9] = [new DetencionTurnoDto { Codigo = "DET-A", PendienteDeclaracion = true, SegundosDetectados = 90 },
                   new DetencionTurnoDto { Codigo = "DET-B", Programada = true, MinutosEfectivos = 30 },
                   new DetencionTurnoDto { Codigo = "DET-C", Cuenta = true, MinutosEfectivos = 5, EstadoActualDescripcion = "Registrada" }]
        };

        using var libro = new XLWorkbook(new MemoryStream(PresupuestoRealXlsx.Generar(p, det, "TANGO 2")));

        var t = libro.Worksheet("Turnos");
        Assert.Contains("Línea: TANGO 2", t.Cell(1, 1).GetString());
        Assert.Equal(1400d, t.Cell(3, 7).GetDouble());          // Mangas objetivo
        Assert.Equal("Sin datos", t.Cell(3, 8).GetString());     // Mangas real
        Assert.Equal("Sin datos", t.Cell(3, 9).GetString());     // Mangas %
        Assert.Equal(12d, t.Cell(3, 10).GetDouble());           // Pallets real
        Assert.Equal("Sin datos", t.Cell(3, 11).GetString());    // Eficiencia
        var d = libro.Worksheet("Detenciones");
        Assert.Equal(["Pendiente de declarar", "Programada (no cuenta)", "Registrada"], Enumerable.Range(3, 3).Select(r => d.Cell(r, 14).GetString()));
        Assert.Equal(1.5d, d.Cell(3, 9).GetDouble());           // detectado por la cámara
        Assert.Equal(["No", "No", "Sí"], Enumerable.Range(3, 3).Select(r => d.Cell(r, 15).GetString()));
    }
}
