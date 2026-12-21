using System.Globalization;
using ClosedXML.Excel;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

/// <summary>
/// T-1143 (N6c) · Libro de Presupuesto vs. real (ClosedXML, en el servidor, sin CDN). Dos hojas, porque son dos
/// granularidades (una fila por turno / una fila por detención) y se cruzan por la Clave (TurnoProduccionId):
/// <list type="bullet">
/// <item>"Turnos": la grilla por turno con las columnas por magnitud del punto 4 (MANGAS y BOLSONES: objetivo, real y %;
/// las demás, sólo el real) y una fila "Total" separada por una fila en blanco (fuera del autofiltro).</item>
/// <item>"Detenciones": las del DETALLE (N6b: largas, con las pendientes de declarar y las programadas marcadas), con la
/// clave, la fecha, la línea y el turno repetidos para poder filtrar sin cruzar.</item>
/// </list>
/// En las dos: la fila 1 dice el filtro aplicado, la 2 es el encabezado (congelado) y el autofiltro va del encabezado a la
/// última fila de datos. "Sin datos" y "Sin objetivo" van como texto, nunca 0.
/// </summary>
public static class PresupuestoRealXlsx
{
    public const string HojaTurnos = "Turnos";
    public const string HojaDetenciones = "Detenciones";
    public const int FilaFiltro = 1;
    public const int FilaEncabezado = 2;

    public const string SinDatos = "Sin datos";
    public const string SinObjetivo = "Sin objetivo";

    /// <summary>T-1143 (P4): estado de un turno sin producto (el real es el conteo de la cámara, no oficial).</summary>
    public const string SinProducto = "Sin producto (cámara, no oficial)";

    /// <summary>T-1143 (P4): % / eficiencia / velocidad de un turno sin producto.</summary>
    public const string SinDatosSinProducto = "Sin datos (sin producto declarado)";

    /// <summary>Texto de la fila 1: "Presupuesto vs. real · Desde 15/12/2026 · Hasta 15/12/2026 · Línea: Todas · Calculado ...".</summary>
    public static string TextoFiltro(PresupuestoRealDto p, string linea) =>
        $"Presupuesto vs. real · Desde {p.Desde:dd/MM/yyyy} · Hasta {p.Hasta:dd/MM/yyyy} · Línea: {linea} · Por turno · " +
        $"Calculado {p.CalculadoEn.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} (hora de planta)";

    /// <summary>"Mangas", "Bolsones", "Pallets"...</summary>
    public static string Titulo(string magnitud) =>
        magnitud.Length == 0 ? magnitud : magnitud[0] + magnitud[1..].ToLowerInvariant();

    /// <summary>Encabezados de la hoja "Turnos" para esas magnitudes (en ese orden).</summary>
    public static List<string> EncabezadosTurnos(IReadOnlyList<string> magnitudes)
    {
        var e = new List<string> { "Clave", "Fecha de producción", "Línea", "Turno", "Estado", "Provisorio" };
        foreach (var m in magnitudes)
        {
            if (IndicadoresProduccionCalculador.MagnitudesConPresupuesto.Contains(m))
                e.AddRange([$"{Titulo(m)} objetivo", $"{Titulo(m)} real", $"{Titulo(m)} %"]);
            else
                e.Add($"{Titulo(m)} real");
        }
        e.AddRange(["Eficiencia % (mangas)", "Velocidad (m/min)", "Minutos programados", "Minutos de parada que cuentan",
            "Indisponibilidad %", "Microcortes", "Minutos de microcortes", "Microcortes %", "Detenciones largas"]);
        return e;
    }

    public static readonly IReadOnlyList<string> EncabezadosDetenciones =
    [
        "Clave", "Fecha de producción", "Línea", "Turno", "Código", "Hora de parada", "Hora de arranque", "Minutos",
        "Detectado por la cámara (min)", "Tipo de falla", "Equipo", "Detalle de falla", "Descripción", "Estado", "Cuenta en indisponibilidad"
    ];

    public static byte[] Generar(PresupuestoRealDto presupuesto, IReadOnlyDictionary<long, List<DetencionTurnoDto>> detenciones, string linea)
    {
        using var libro = new XLWorkbook();
        var filtro = TextoFiltro(presupuesto, linea);
        HojaDeTurnos(libro.Worksheets.Add(HojaTurnos), presupuesto, detenciones, filtro);
        HojaDeDetenciones(libro.Worksheets.Add(HojaDetenciones), presupuesto, detenciones, filtro);
        using var memoria = new MemoryStream();
        libro.SaveAs(memoria);
        return memoria.ToArray();
    }

    private static void HojaDeTurnos(IXLWorksheet hoja, PresupuestoRealDto p, IReadOnlyDictionary<long, List<DetencionTurnoDto>> detenciones, string filtro)
    {
        var encabezados = EncabezadosTurnos(p.Magnitudes);
        Encabezado(hoja, filtro, encabezados);
        var fila = FilaEncabezado;
        foreach (var f in p.Filas)
        {
            fila++;
            var c = 1;
            hoja.Cell(fila, c++).Value = f.TurnoProduccionId;
            Fecha(hoja.Cell(fila, c++), f.FechaProduccion);
            hoja.Cell(fila, c++).Value = f.LineaNombre ?? string.Empty;
            hoja.Cell(fila, c++).Value = f.TurnoNombre ?? f.TurnoCodigo ?? string.Empty;
            hoja.Cell(fila, c++).Value = (f.IncluyeAbiertos ? "En curso" : "Cerrado") + (f.Eficiencia.SinProducto ? $" · {SinProducto}" : string.Empty);
            Valores(hoja, fila, c, p.Magnitudes, f, f.TurnoProduccionId is { } id ? detenciones.GetValueOrDefault(id)?.Count ?? 0 : 0);
        }
        var ultimaDatos = fila;
        // Total: separado por una fila en blanco, fuera del autofiltro (ordenar o filtrar no lo mezcla con los turnos).
        fila += 2;
        hoja.Cell(fila, 1).Value = "Total";
        hoja.Cell(fila, 2).Value = $"{p.Total.Turnos} turnos";
        hoja.Cell(fila, 5).Value = p.Total.IncluyeAbiertos ? "Incluye turnos en curso" : string.Empty;
        Valores(hoja, fila, 6, p.Magnitudes, p.Total, detenciones.Values.Sum(l => l.Count));
        hoja.Row(fila).Style.Font.Bold = true;
        Cerrar(hoja, encabezados.Count, ultimaDatos);
    }

    /// <summary>Desde la columna "Provisorio": magnitudes, eficiencia, velocidad, paradas, microcortes y detenciones.</summary>
    private static void Valores(IXLWorksheet hoja, int fila, int c, IReadOnlyList<string> magnitudes, FilaPresupuestoRealDto f, int cantidadDetenciones)
    {
        hoja.Cell(fila, c++).Value = f.Eficiencia.Provisorio || f.Produccion.Any(x => x.Provisorio) ? "Sí" : "No";
        foreach (var m in magnitudes)
        {
            var x = f.Produccion.FirstOrDefault(p => p.Magnitud == m);
            if (IndicadoresProduccionCalculador.MagnitudesConPresupuesto.Contains(m))
            {
                Numero(hoja.Cell(fila, c++), x?.Objetivo, x == null ? null : SinObjetivo, "#,##0");
                Numero(hoja.Cell(fila, c++), x?.Real, x == null ? null : SinDatos, "#,##0");
                Porcentaje(hoja.Cell(fila, c++), x);
            }
            else
            {
                Numero(hoja.Cell(fila, c++), x?.Real, x == null ? null : SinDatos, "#,##0");
            }
        }
        Porcentaje(hoja.Cell(fila, c++), f.Eficiencia);
        Numero(hoja.Cell(fila, c++), f.VelocidadMetrosMinuto, f.Eficiencia.SinProducto ? SinDatosSinProducto : null, "#,##0");
        Numero(hoja.Cell(fila, c++), f.MinutosProgramados, null, "#,##0");
        Numero(hoja.Cell(fila, c++), f.MinutosParadaQueCuentan, null, "#,##0");
        Numero(hoja.Cell(fila, c++), f.Indisponibilidad, null, "0.0");
        Numero(hoja.Cell(fila, c++), f.Microcortes, null, "#,##0");
        Numero(hoja.Cell(fila, c++), f.MinutosMicrocortes, null, "#,##0");
        Numero(hoja.Cell(fila, c++), f.PorcentajeMicrocortes, null, "0.0");
        hoja.Cell(fila, c).Value = cantidadDetenciones;
    }

    private static void HojaDeDetenciones(IXLWorksheet hoja, PresupuestoRealDto p, IReadOnlyDictionary<long, List<DetencionTurnoDto>> detenciones, string filtro)
    {
        Encabezado(hoja, filtro, EncabezadosDetenciones);
        var fila = FilaEncabezado;
        foreach (var t in p.Filas)
        {
            if (t.TurnoProduccionId is not { } id || !detenciones.TryGetValue(id, out var lista))
                continue;
            foreach (var d in lista)
            {
                fila++;
                var c = 1;
                hoja.Cell(fila, c++).Value = id;
                Fecha(hoja.Cell(fila, c++), t.FechaProduccion);
                hoja.Cell(fila, c++).Value = t.LineaNombre ?? string.Empty;
                hoja.Cell(fila, c++).Value = t.TurnoNombre ?? t.TurnoCodigo ?? string.Empty;
                hoja.Cell(fila, c++).Value = d.Codigo;
                hoja.Cell(fila, c++).Value = d.FechaHoraParada?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;
                hoja.Cell(fila, c++).Value = d.FechaHoraArranque?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;
                hoja.Cell(fila, c++).Value = d.MinutosEfectivos;
                Numero(hoja.Cell(fila, c++), d.PendienteDeclaracion && d.SegundosDetectados is { } s
                    ? Math.Round(Math.Max(0, s) / 60m, 1, MidpointRounding.AwayFromZero) : null, null, "0.0");
                hoja.Cell(fila, c++).Value = d.TipoFallaNombre ?? string.Empty;
                hoja.Cell(fila, c++).Value = d.EquipoNombre ?? string.Empty;
                hoja.Cell(fila, c++).Value = d.DetalleFallaNombre ?? string.Empty;
                hoja.Cell(fila, c++).Value = d.Descripcion;
                hoja.Cell(fila, c++).Value = Estado(d);
                hoja.Cell(fila, c).Value = d.Cuenta ? "Sí" : "No";
            }
        }
        Cerrar(hoja, EncabezadosDetenciones.Count, fila);
    }

    /// <summary>"Pendiente de declarar", "Programada (no cuenta)" o el estado de la detención.</summary>
    public static string Estado(DetencionTurnoDto d) =>
        d.PendienteDeclaracion ? "Pendiente de declarar" : d.Programada ? "Programada (no cuenta)" : d.EstadoActualDescripcion;

    private static void Encabezado(IXLWorksheet hoja, string filtro, IReadOnlyList<string> encabezados)
    {
        hoja.Cell(FilaFiltro, 1).Value = filtro;
        hoja.Cell(FilaFiltro, 1).Style.Font.Italic = true;
        for (var c = 0; c < encabezados.Count; c++)
            hoja.Cell(FilaEncabezado, c + 1).Value = encabezados[c];
        hoja.Row(FilaEncabezado).Style.Font.Bold = true;
    }

    /// <summary>Encabezado congelado (filas 1 y 2), autofiltro del encabezado a la última fila de datos y anchos.</summary>
    private static void Cerrar(IXLWorksheet hoja, int columnas, int ultimaFila)
    {
        hoja.SheetView.FreezeRows(FilaEncabezado);
        hoja.Range(FilaEncabezado, 1, Math.Max(ultimaFila, FilaEncabezado), columnas).SetAutoFilter();
        hoja.Columns(1, columnas).AdjustToContents(FilaEncabezado, Math.Max(ultimaFila + 2, FilaEncabezado));
        foreach (var col in hoja.Columns(1, columnas))
            if (col.Width > 60) col.Width = 60;
    }

    private static void Fecha(IXLCell celda, DateOnly? fecha)
    {
        if (fecha is not { } f)
            return;
        celda.Value = f.ToDateTime(TimeOnly.MinValue);
        celda.Style.DateFormat.Format = "dd/MM/yyyy";
    }

    /// <summary>El número con su formato; sin número, el texto (o vacío si la fila no tiene esa magnitud).</summary>
    private static void Numero(IXLCell celda, decimal? valor, string? sinValor, string formato)
    {
        if (valor is { } v)
        {
            celda.Value = v;
            celda.Style.NumberFormat.Format = formato;
        }
        else if (sinValor != null)
        {
            celda.Value = sinValor;
        }
    }

    private static void Numero(IXLCell celda, int? valor, string? sinValor, string formato) => Numero(celda, (decimal?)valor, sinValor, formato);

    /// <summary>El % con un decimal si es OK; si no, "Sin objetivo" o "Sin datos" (nunca 0 %). Vacío si no está la magnitud.</summary>
    private static void Porcentaje(IXLCell celda, ComparacionProduccionDto? c)
    {
        if (c == null)
            return;
        if (c.SinProducto)
        {
            celda.Value = SinDatosSinProducto;
        }
        else if (c.Estado == EstadoIndicador.Ok && c.Porcentaje is { } p)
        {
            celda.Value = p;
            celda.Style.NumberFormat.Format = "0.0";
        }
        else
        {
            celda.Value = c.Estado == EstadoIndicador.SinObjetivo ? SinObjetivo : SinDatos;
        }
    }
}
