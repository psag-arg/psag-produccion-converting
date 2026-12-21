using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// Un minuto de una cámara (una fila: cámara + minuto + carril), liviano (sin navegación), para los cálculos de producción
/// y velocidad. <see cref="SegundosSinSenal"/> (T-1115): un minuto sin marcha y mayormente sin señal es "sin datos" para la
/// velocidad, no parada.
/// </summary>
public readonly record struct MinutoConteo(int CamaraId, DateTimeOffset Minuto, decimal Cantidad, short SegundosMarcha, short SegundosSinSenal = 0);

/// <summary>Estado del real de un tramo para los indicadores.</summary>
public static class EstadoRealProduccion
{
    /// <summary>Validada por el supervisor (cámara, cámara corregida o carga manual).</summary>
    public const string Validada = "VALIDADA";
    /// <summary>De la cámara, con cobertura suficiente, sin validar: cuenta como provisorio.</summary>
    public const string Pendiente = "PENDIENTE";
    /// <summary>Tramo abierto: suma al vuelo de la cámara (no se guarda), provisorio.</summary>
    public const string Parcial = "PARCIAL";
    /// <summary>Sin dato (sin cámara, cobertura insuficiente o tramo cerrado sin fila): nunca 0.</summary>
    public const string SinDatos = "SIN_DATOS";
    /// <summary>
    /// T-1143 (P4) · Turno SIN ningún tramo de producto: lo que contó la cámara oficial en la ventana del turno, sin
    /// objetivo y NO oficial (PRD_ProduccionesTurno es por tramo: no hay fila). Provisorio.
    /// </summary>
    public const string SinProducto = "SIN_PRODUCTO";
}

/// <summary>Real de un tramo y una magnitud para los indicadores. <see cref="Cantidad"/> null = "sin datos".</summary>
public sealed record RealProduccion(decimal? Cantidad, string Estado, bool Provisorio)
{
    public static readonly RealProduccion SinDatos = new(null, EstadoRealProduccion.SinDatos, false);

    public bool TieneDato => Cantidad != null;
}

/// <summary>
/// Producción oficial (PRD_ProduccionesTurno, T-798 2.6 y 2.10, etapa 5). Funciones puras. ÚNICO lugar de:
/// <list type="bullet">
/// <item>qué cuenta como real para los indicadores (<see cref="RealParaIndicadores"/>);</item>
/// <item>cómo se arma la fila de la cámara al cerrar un tramo (<see cref="FilaDeCamara"/>: suma, minutos con datos y
/// cobertura contra el umbral);</item>
/// <item>el parcial de un tramo abierto (<see cref="Parcial"/>).</item>
/// </list>
/// </summary>
public static class ProduccionOficialReglas
{
    /// <summary>Cobertura mínima por defecto (minutos con datos ÷ minutos del tramo). Configurable: TurnosProduccion:CoberturaMinimaProduccion.</summary>
    public const decimal CoberturaMinimaPorDefecto = 0.90m;

    /// <summary>T-1143 (B1): ventana por defecto (minutos desde el cierre del tramo) del recálculo de la producción tardía.</summary>
    public const int MinutosRecalculoTardioPorDefecto = 15;

    /// <summary>Fila vigente (no anulada) de la magnitud; si por error hubiera más de una, la última registrada.</summary>
    public static ProduccionTurno? Vigente(IEnumerable<ProduccionTurno> filas, string magnitud) =>
        filas.Where(f => f.AnuladoPorId == null && f.Magnitud == magnitud)
            .OrderByDescending(f => f.FechaHoraRegistro)
            .ThenByDescending(f => f.ProduccionTurnoId)
            .FirstOrDefault();

    /// <summary>
    /// Qué cuenta como real: <c>CantidadOficial</c> de la fila vigente si está VALIDADA o PENDIENTE (pendiente =
    /// provisorio, marcado). SIN_DATOS, sin fila o sin cantidad → "sin datos" (nunca 0).
    /// </summary>
    public static RealProduccion RealParaIndicadores(ProduccionTurno? vigente)
    {
        if (vigente?.CantidadOficial is not { } cantidad)
            return RealProduccion.SinDatos;
        return vigente.EstadoValidacion switch
        {
            EstadoValidacionProduccion.VALIDADA => new RealProduccion(cantidad, EstadoRealProduccion.Validada, false),
            EstadoValidacionProduccion.PENDIENTE => new RealProduccion(cantidad, EstadoRealProduccion.Pendiente, true),
            _ => RealProduccion.SinDatos
        };
    }

    /// <summary>Parcial de un tramo abierto (al vuelo, no se guarda): provisorio; sin ningún minuto, "sin datos".</summary>
    public static RealProduccion Parcial(decimal cantidad, int minutosConDatos) =>
        minutosConDatos <= 0 ? RealProduccion.SinDatos : new RealProduccion(cantidad, EstadoRealProduccion.Parcial, true);

    /// <summary>
    /// T-1143 (P4) · Real de un turno SIN tramos de producto: el conteo de la cámara oficial en la ventana del turno, sin
    /// objetivo y no oficial (<see cref="EstadoRealProduccion.SinProducto"/>, provisorio); sin ningún minuto, "sin datos".
    /// </summary>
    public static RealProduccion RealSinProducto(decimal cantidad, int minutosConDatos) =>
        minutosConDatos <= 0 ? RealProduccion.SinDatos : new RealProduccion(cantidad, EstadoRealProduccion.SinProducto, true);

    /// <summary>
    /// T-1143 (P4) · Inicio de la ventana del turno: el inicio programado, o el real si fue antes (la misma regla que el
    /// tablero y la herencia de producto).
    /// </summary>
    public static DateTimeOffset InicioVentanaTurno(DateTimeOffset inicioProgramado, DateTimeOffset? inicioReal) =>
        inicioReal is { } ir && ir < inicioProgramado ? ir : inicioProgramado;

    /// <summary>
    /// T-1143 (P4) · Fin de la ventana del turno: el fin real si cerró; abierto, "ahora"; cerrado sin fin real (turnos
    /// viejos), el programado.
    /// </summary>
    public static DateTimeOffset FinVentanaTurno(DateTimeOffset finProgramado, DateTimeOffset? finReal, bool abierto, DateTimeOffset ahora) =>
        finReal ?? (abierto ? ahora : finProgramado);

    /// <summary>
    /// T-1143 (P4) · Fin de la ventana para la producción OFICIAL (fila CAMARA al cerrar el tramo y recálculo B1): con el
    /// turno cerrado, su fin (<see cref="FinVentanaTurno"/>); abierto, el fin del último tramo: el hueco del final todavía
    /// no tiene dueño (puede llegar otro producto) y se adjudica al cerrar el turno (B1 lo recuenta). En vivo, ese hueco se
    /// suma como parcial al último tramo (<see cref="ObjetivoTurnoReglas.VentanasEfectivas"/> con el fin del turno).
    /// </summary>
    public static DateTimeOffset FinVentanaOficial(IReadOnlyList<TramoParaObjetivo> tramos, DateTimeOffset finProgramado, DateTimeOffset? finReal,
        bool abierto, DateTimeOffset ahora)
    {
        if (!abierto || tramos.Count == 0)
            return FinVentanaTurno(finProgramado, finReal, abierto, ahora);
        return tramos.Max(t => t.Hasta);
    }

    /// <summary>
    /// T-1143 (P4) · Fin de un tramo para contar: su Hasta; abierto, el fin de la ventana del turno (ahora con el turno
    /// abierto). Nunca antes de su Desde.
    /// </summary>
    public static DateTimeOffset FinTramo(TurnoProduccion tp, TurnoProduccionProducto tramo, DateTimeOffset ahora)
    {
        var fin = tramo.Hasta ?? FinVentanaTurno(tp.FinProgramado, tp.FinReal, tp.EstaAbierto, ahora);
        return fin > tramo.Desde ? fin : tramo.Desde;
    }

    /// <summary>
    /// T-1143 (P4) · Los tramos vivos (no anulados) del turno en orden de Desde, cada uno con su VENTANA EFECTIVA
    /// (<see cref="ObjetivoTurnoReglas.VentanasEfectivas"/>) sobre la ventana del turno. <paramref name="oficial"/>: la de la
    /// producción oficial (sin el hueco final de un turno abierto, <see cref="FinVentanaOficial"/>); si no, la de los
    /// indicadores en vivo (hasta ahora). Lo usan el cierre del tramo, el recálculo B1, los indicadores y el tablero.
    /// </summary>
    public static IReadOnlyList<(TurnoProduccionProducto Tramo, TramoParaObjetivo Ventana)> VentanasDelTurno(
        TurnoProduccion tp, DateTimeOffset ahora, bool oficial)
    {
        var vivos = tp.Productos.Where(p => !p.Anulado).OrderBy(p => p.Desde).ThenBy(p => p.TurnoProduccionProductoId).ToList();
        if (vivos.Count == 0)
            return [];
        var tramos = vivos.Select(p => new TramoParaObjetivo(p.Desde, FinTramo(tp, p, ahora))).ToList();
        var inicio = InicioVentanaTurno(tp.InicioProgramado, tp.InicioReal);
        var fin = oficial
            ? FinVentanaOficial(tramos, tp.FinProgramado, tp.FinReal, tp.EstaAbierto, ahora)
            : FinVentanaTurno(tp.FinProgramado, tp.FinReal, tp.EstaAbierto, ahora);
        var ventanas = ObjetivoTurnoReglas.VentanasEfectivas(tramos, inicio, fin);
        return vivos.Select((p, i) => (p, ventanas[i])).ToList();
    }

    /// <summary>Σ cantidad y minutos con fila de la cámara dentro de la ventana efectiva de un tramo.</summary>
    public static (decimal Cantidad, int MinutosConDatos) ConteoDelTramo(IEnumerable<MinutoConteo> minutos, int camaraId, TramoParaObjetivo ventana) =>
        ConteoDelTramo(minutos, camaraId, ventana.Desde, ventana.Hasta);

    /// <summary>Σ cantidad y minutos con fila de la cámara con Minuto en [desde, hasta).</summary>
    public static (decimal Cantidad, int MinutosConDatos) ConteoDelTramo(
        IEnumerable<MinutoConteo> minutos, int camaraId, DateTimeOffset desde, DateTimeOffset hasta)
    {
        var delTramo = minutos.Where(m => m.CamaraId == camaraId && m.Minuto >= desde && m.Minuto < hasta).ToList();
        return (delTramo.Sum(m => m.Cantidad), delTramo.Select(m => m.Minuto).Distinct().Count());
    }

    /// <summary>Minutos del tramo [desde, hasta) (con fracción).</summary>
    public static decimal MinutosTramo(DateTimeOffset desde, DateTimeOffset hasta) =>
        hasta > desde ? (decimal)(hasta - desde).TotalMinutes : 0m;

    /// <summary>¿Los minutos con datos cubren al menos el umbral de los minutos del tramo?</summary>
    public static bool CoberturaSuficiente(int minutosConDatos, decimal minutosTramo, decimal coberturaMinima) =>
        minutosTramo > 0 && minutosConDatos / minutosTramo >= coberturaMinima;

    /// <summary>
    /// Valores de la fila CAMARA al cerrar el tramo: con cobertura suficiente, PENDIENTE con CantidadOficial =
    /// CantidadCamara; si no, SIN_DATOS con CantidadOficial null (la cantidad contada queda en CantidadCamara).
    /// </summary>
    public static (decimal CantidadCamara, int MinutosConDatos, decimal? CantidadOficial, EstadoValidacionProduccion Estado) FilaDeCamara(
        decimal cantidad, int minutosConDatos, decimal minutosTramo, decimal coberturaMinima)
    {
        var redondeada = Math.Round(cantidad, 1, MidpointRounding.AwayFromZero);
        return CoberturaSuficiente(minutosConDatos, minutosTramo, coberturaMinima)
            ? (redondeada, minutosConDatos, redondeada, EstadoValidacionProduccion.PENDIENTE)
            : (redondeada, minutosConDatos, null, EstadoValidacionProduccion.SIN_DATOS);
    }

    /// <summary>
    /// T-1143 (B1): ¿el tramo cerró hace menos de <paramref name="minutosVentana"/> minutos? (Hasta ≤ ahora &lt; Hasta +
    /// ventana). Pasada la ventana la fila queda como está: no hay recálculo histórico.
    /// </summary>
    public static bool EnVentanaRecalculoTardio(DateTimeOffset hasta, DateTimeOffset ahora, int minutosVentana) =>
        minutosVentana > 0 && hasta <= ahora && ahora < hasta.AddMinutes(minutosVentana);

    /// <summary>
    /// T-1143 (B1): la fila vigente se puede recalcular con los minutos tardíos sólo si es de la CÁMARA tal como la grabó el
    /// sistema (PENDIENTE o SIN_DATOS) y nadie la validó ni la corrigió. Nunca VALIDADA, CAMARA_CORREGIDA ni MANUAL.
    /// </summary>
    public static bool RecalculableTardia(ProduccionTurno? vigente) =>
        vigente != null
        && !vigente.Anulado
        && vigente.Origen == OrigenProduccionTurno.CAMARA
        && vigente.EstadoValidacion is EstadoValidacionProduccion.PENDIENTE or EstadoValidacionProduccion.SIN_DATOS
        && vigente.ValidadoPorUsuarioId == null
        && vigente.FechaHoraValidacion == null;

    /// <summary>T-1143 (B1): ¿el nuevo conteo cambia la fila? (cantidad de la cámara, minutos con datos o estado).</summary>
    public static bool CambiaFila(ProduccionTurno vigente,
        (decimal CantidadCamara, int MinutosConDatos, decimal? CantidadOficial, EstadoValidacionProduccion Estado) nueva) =>
        vigente.CantidadCamara != nueva.CantidadCamara
        || vigente.MinutosConDatos != nueva.MinutosConDatos
        || vigente.CantidadOficial != nueva.CantidadOficial
        || vigente.EstadoValidacion != nueva.Estado;
}
