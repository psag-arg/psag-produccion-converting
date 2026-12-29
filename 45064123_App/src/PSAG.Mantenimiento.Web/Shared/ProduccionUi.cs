using System.Globalization;
using PSAG.Mantenimiento.Web.Models;

namespace PSAG.Mantenimiento.Web.Shared;

/// <summary>
/// Textos y colores de las pantallas de producción (T-798 etapa 6): barra de turno, turnos de producción (supervisor),
/// presupuesto vs. real y microcortes. Los números los calcula la API; acá sólo se muestran.
/// "Sin datos" nunca es 0 y "sin objetivo" nunca es 0 %.
/// </summary>
public static class ProduccionUi
{
    /// <summary>Roles que corrigen, cierran o cambian producto en cualquier línea.</summary>
    public static readonly IReadOnlyList<string> RolesSupervision = ["SUPERVISOR", "MANTENIMIENTO", "ADMINISTRADOR"];

    // ===================== Estado de la producción oficial =====================

    /// <summary>Texto del estado del real de una magnitud (VALIDADA, PENDIENTE, PARCIAL, SIN_DATOS).</summary>
    public static string TextoEstadoReal(string? estado) => estado switch
    {
        "VALIDADA" => "Validada",
        "PENDIENTE" => "Pendiente de validar",
        "PARCIAL" => "Parcial (en curso)",
        "SIN_PRODUCTO" => "Cámara (sin producto, no oficial)",
        "SIN_DATOS" => "Sin datos",
        _ => "Sin datos"
    };

    /// <summary>Color (badge) del estado: verde validada, amarillo pendiente, celeste en curso, gris sin datos.</summary>
    public static string ClaseEstadoReal(string? estado) => estado switch
    {
        "VALIDADA" => "text-bg-success",
        "PENDIENTE" => "text-bg-warning",
        "PARCIAL" => "text-bg-info",
        "SIN_PRODUCTO" => "text-bg-light border",
        _ => "text-bg-secondary"
    };

    /// <summary>De dónde sale la cantidad oficial.</summary>
    public static string TextoOrigen(string? origen) => origen switch
    {
        "CAMARA" => "cámara",
        "CAMARA_CORREGIDA" => "cámara corregida",
        "MANUAL" => "carga manual",
        _ => "-"
    };

    /// <summary>"4.100" o "Sin datos" (nunca 0 por falta de dato).</summary>
    public static string TextoCantidad(decimal? cantidad) =>
        cantidad is { } c ? EficienciaUi.Numero(c) : EficienciaUi.TextoSinDatos;

    /// <summary>
    /// Qué acciones tiene el supervisor sobre una magnitud de un tramo. Sólo con el tramo cerrado: validar si hay
    /// conteo de cámara pendiente; corregir si hubo cámara; cargar a mano siempre (p. ej. bolsones sin cámara).
    /// </summary>
    public static (bool Validar, bool Corregir, bool Manual) AccionesProduccion(bool tramoAbierto, MagnitudTramoDto m)
    {
        if (tramoAbierto)
            return (false, false, false);
        var hayCamara = m.Vigente?.CantidadCamara != null;
        return (m.EstadoReal == "PENDIENTE" && hayCamara, hayCamara, true);
    }

    // ===================== Barra de turno =====================

    /// <summary>"T2 (13–21)": código del turno y horario programado (con minutos sólo si no son en punto).</summary>
    public static string TextoTurno(string turnoCodigo, DateTimeOffset inicio, DateTimeOffset fin) =>
        $"{turnoCodigo} ({Hora(inicio)}–{Hora(fin)})";

    private static string Hora(DateTimeOffset h) => h.Minute == 0 ? h.ToString("HH", CultureInfo.InvariantCulture) : h.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"Eficiencia parcial 81 %" (turno abierto) o "Eficiencia 83 %"; "Eficiencia: sin datos" / "sin objetivo".</summary>
    public static string TextoEficienciaBarra(ComparacionProduccionDto c, bool abierto)
    {
        var titulo = abierto ? "Eficiencia parcial" : "Eficiencia";
        return c.Estado switch
        {
            _ when c.SinProducto => $"{titulo}: sin datos (sin producto declarado)",
            "OK" when c.Porcentaje is { } p => $"{titulo} {p.ToString("N0", CultureInfo.CurrentCulture)} %",
            "SIN_OBJETIVO" => $"{titulo}: sin objetivo",
            _ => $"{titulo}: sin datos"
        };
    }

    /// <summary>"(mangas 4.100 / obj. a la hora 5.060)" o con "sin datos" / "sin objetivo" en lugar del número.</summary>
    public static string TextoMangasBarra(ComparacionProduccionDto mangas, bool abierto)
    {
        var real = mangas.Real is { } r ? EficienciaUi.Numero(r) : "sin datos";
        var objetivo = mangas.Objetivo is { } o ? EficienciaUi.Numero(o) : "sin objetivo";
        return $"(mangas {real} / {(abierto ? "obj. a la hora" : "obj.")} {objetivo})";
    }

    /// <summary>
    /// Estado legible (fuera de ABIERTO). Turno automático: SIN_APERTURA ya no se genera (queda en turnos viejos).
    /// </summary>
    public static string TextoEstado(string estado) => estado switch
    {
        "ABIERTO" => "Abierto",
        "SIN_APERTURA" => "Sin apertura (histórico)",
        _ => "Cerrado"
    };

    /// <summary>Turno automático: "Abierto sin operador" si el turno de máquina está abierto y nadie lo tomó.</summary>
    public static string TextoEstadoTurno(TurnoProduccionDto t) =>
        t.Estado == "ABIERTO" && t.SinOperador ? "Abierto sin operador" : TextoEstado(t.Estado);

    /// <summary>
    /// Pedido 24/11: duración detectada por la cámara de una pendiente ("40 s", "30 min"); misma regla que el tablero
    /// (los segundos los calcula la API con DetencionCamaraReglas.SegundosDetectados). Null si no hay.
    /// </summary>
    public static string? TextoDuracionDetectada(int? segundos) =>
        segundos is not { } s ? null : s < 60 ? $"{Math.Max(0, s)} s" : $"{(int)Math.Round(s / 60m, MidpointRounding.AwayFromZero)} min";

    /// <summary>T-1143 (N1/N6b): "14:05–14:32", "14:05 (sigue)" o "sin hora" (hora de planta, como la manda la API).</summary>
    public static string TextoHorasDetencion(DateTimeOffset? parada, DateTimeOffset? arranque) =>
        parada is not { } p ? "sin hora" : arranque is { } a ? $"{p:HH:mm}–{a:HH:mm}" : $"{p:HH:mm} (sigue)";

    /// <summary>
    /// Partes de la barra de turno: "Tango 2", "T2 (13–21)", "SH 30 desde 13:05", "Op. Juan", "Eficiencia parcial 81 %
    /// (mangas 4.100 / obj. a la hora 5.060)". Sin indicadores (la API falló) se omite la última.
    /// </summary>
    public static List<string> PartesBarra(TurnoProduccionDto t, IndicadoresTurnoDto? ind)
    {
        var abierto = t.Estado == "ABIERTO";
        var partes = new List<string>
        {
            t.LineaNombre,
            TextoTurno(t.TurnoCodigo, t.InicioProgramado, t.FinProgramado),
            t.ProductoActual is { } p
                ? $"{p.ProductoNombre} desde {p.Desde:HH:mm}" + (p.SinConfirmar ? " (supuesto, sin confirmar)" : "")
                : "Producto a completar",
            t.OperadorActual is { } o ? $"Op. {o.OperadorNombre ?? o.OperadorUsuarioId}" : "Sin operador"
        };
        if (!abierto)
            partes.Add(TextoEstado(t.Estado));
        if (ind != null)
            // T-1143 (punto 4): la eficiencia es la de mangas; sin cámara oficial de mangas, lo dice.
            // T-1143 (P4): sin producto, lo que cuenta la cámara igual se ve (no oficial).
            partes.Add(ind.Eficiencia.SinCamaraOficial
                ? $"{TextoEficienciaBarra(ind.Eficiencia, abierto)} (sin cámara oficial de mangas)"
                : ind.Eficiencia.SinProducto
                    ? $"{TextoEficienciaBarra(ind.Eficiencia, abierto)} (mangas {(ind.Eficiencia.Real is { } r ? EficienciaUi.Numero(r) : "sin datos")}, {EficienciaUi.TextoCamaraSinProducto})"
                    : $"{TextoEficienciaBarra(ind.Eficiencia, abierto)} {TextoMangasBarra(ind.Eficiencia, abierto)}");
        return partes;
    }

    /// <summary>Puede cambiar producto / cerrar desde la barra: supervisión, o el operario habilitado en esa línea.</summary>
    public static bool PuedeOperarTurno(IEnumerable<string> roles, IEnumerable<int> lineasHabilitadas, int lineaId)
    {
        var r = roles.ToList();
        return r.Any(RolesSupervision.Contains) || (r.Contains("OPERARIO") && lineasHabilitadas.Contains(lineaId));
    }

    /// <summary>T-803 · Columna Microcortes del presupuesto vs. real: null (línea sin cámara de conteo) es "-", nunca 0.</summary>
    public static string TextoMicrocortes(int? cantidad) => cantidad is { } c ? c.ToString("N0") : "-";

    // ===================== Alertas de cámara =====================

    /// <summary>
    /// T-1253 alertas · "desde las 12:30" si el corte empezó hoy (el día de <paramref name="ahora"/>, en la hora del corte); si no,
    /// "desde el 24/12 12:30" (un cartel de hace días no puede parecer de hoy).
    /// </summary>
    public static string TextoDesdeAlerta(DateTimeOffset desde, DateTimeOffset ahora) =>
        ahora.ToOffset(desde.Offset).Date == desde.Date ? $"desde las {desde:HH:mm}" : $"desde el {desde:dd/MM HH:mm}";

    // ===================== Microcortes por turno y cámara =====================

    /// <summary>Paradas de una cámara en un turno: las que llegaron al umbral y los microcortes (no llegaron).</summary>
    public sealed record MicrocortesTurnoCamara(
        long? TurnoProduccionId, string TurnoNombre, int CamaraId, string CamaraCodigo, string LineaNombre,
        int Paradas, int SegundosParadas, int Microcortes, int SegundosMicrocortes)
    {
        public int MinutosParadas => (int)Math.Round(SegundosParadas / 60m, MidpointRounding.AwayFromZero);
        public int MinutosMicrocortes => (int)Math.Round(SegundosMicrocortes / 60m, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Agrupa las paradas de cámara por turno de producción y cámara (las sin turno van juntas, "Sin turno"). T-1253: las que no
    /// cuentan (<see cref="ParadaCamaraDto.NoCuenta"/>: rodillo girando en una línea "solo rodillo") no son paradas ni microcortes.
    /// </summary>
    public static List<MicrocortesTurnoCamara> MicrocortesPorTurno(IEnumerable<ParadaCamaraDto> paradas) =>
        paradas
            .Where(p => !p.NoCuenta)
            .GroupBy(p => (p.TurnoProduccionId, p.CamaraId))
            .Select(g =>
            {
                var primera = g.OrderBy(p => p.FechaHoraInicio).First();
                var llegaron = g.Where(p => p.SuperaUmbral).ToList();
                var micro = g.Where(p => !p.SuperaUmbral).ToList();
                return new MicrocortesTurnoCamara(
                    g.Key.TurnoProduccionId, primera.TurnoNombre ?? "Sin turno", g.Key.CamaraId, primera.CamaraCodigo, primera.LineaNombre,
                    llegaron.Count, llegaron.Sum(p => p.DuracionSegundos), micro.Count, micro.Sum(p => p.DuracionSegundos));
            })
            .OrderBy(x => x.LineaNombre).ThenBy(x => x.TurnoProduccionId ?? long.MaxValue).ThenBy(x => x.CamaraCodigo)
            .ToList();
}
