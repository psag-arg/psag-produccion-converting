using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// T-1114 · "¿Desde qué hora corre este producto?" (docs/diseno/T-798 2.6 bis, C.10 bis). Cuando el operario entra al
/// turno y declara un producto DISTINTO del vigente, dice desde cuándo corre:
/// <list type="bullet">
/// <item><see cref="Inicio"/>: desde el inicio del turno (o desde que empezó el tramo vigente, si ese tramo se puede
/// reemplazar): el vigente queda ANULADO por el nuevo (insert-only, <c>AnuladoPorId</c>).</item>
/// <item><see cref="Ahora"/>: cambio real: el vigente se corta ahora (si era HEREDADO sin confirmar, queda confirmado hasta
/// esa hora) y el nuevo arranca ahora.</item>
/// <item><see cref="Hora"/>: lo mismo, a la hora hh:mm que indica el operario.</item>
/// </list>
/// Funciones puras: la API (<c>TurnoProduccionService.AbrirAsync</c>) y la propuesta del login usan las mismas.
/// </summary>
public static class DeclaracionProductoReglas
{
    public const string Inicio = "INICIO";
    public const string Ahora = "AHORA";
    public const string Hora = "HORA";

    public static readonly IReadOnlyCollection<string> Opciones = [Inicio, Ahora, Hora];

    // Códigos del 400 (extensión "codigo" del ProblemDetails).
    public const string CodigoOpcionInvalida = "DESDE_INVALIDA";
    public const string CodigoHoraRequerida = "DESDE_HORA_REQUERIDA";
    public const string CodigoInicioNoDisponible = "DESDE_INICIO_NO_DISPONIBLE";
    public const string CodigoAnteriorAlTurno = "DESDE_ANTERIOR_AL_TURNO";
    public const string CodigoAnteriorAlTramo = "DESDE_ANTERIOR_AL_TRAMO";
    public const string CodigoFutura = "DESDE_FUTURA";

    /// <summary>
    /// ¿El operario puede reemplazar el tramo vigente desde su inicio? Sí si es un HEREDADO sin confirmar (un supuesto del
    /// sistema) o si lo declaró / confirmó él mismo. No si lo declaró o confirmó otra persona (relevo, supervisor): lo que
    /// declaró el anterior no se reescribe desde el login; eso lo corrige el supervisor con "Corregir producto".
    /// </summary>
    public static bool EsReemplazable(TurnoProduccionProducto vigente, string usuarioId) =>
        vigente.SinConfirmar
        || (vigente.Origen == OrigenTramoProducto.HEREDADO
            ? vigente.ConfirmadoPorUsuarioId == usuarioId
            : vigente.DeclaradoPorUsuarioId == usuarioId);

    /// <summary>Límites para declarar un producto nuevo en el turno (ver <see cref="LimitesDeclaracionProducto"/>).</summary>
    public static LimitesDeclaracionProducto Limites(
        DateTimeOffset inicioTurno, DateTimeOffset finTurno, IEnumerable<TurnoProduccionProducto> tramos, string usuarioId)
    {
        var vivos = tramos.Where(t => !t.Anulado).ToList();
        var vigente = TurnoProduccionReglas.ProductoVigente(vivos);
        if (vigente != null)
        {
            var reemplazable = EsReemplazable(vigente, usuarioId);
            return new LimitesDeclaracionProducto(inicioTurno, finTurno, vigente, reemplazable,
                vigente.Desde, reemplazable ? vigente.Desde : null);
        }
        // Sin producto vigente: desde el inicio del turno o desde que terminó el último tramo cerrado (no se superpone).
        var minimo = vivos.Where(t => t.Hasta != null).Select(t => t.Hasta!.Value).Append(inicioTurno).Max();
        return new LimitesDeclaracionProducto(inicioTurno, finTurno, null, false, minimo, minimo);
    }

    /// <summary>
    /// Opción por defecto (la de la pantalla y la de un pedido sin opción): <see cref="Inicio"/> si el vigente es un
    /// HEREDADO sin confirmar (lo más probable es que el supuesto estuviera mal); si no, <see cref="Ahora"/> (lo de
    /// siempre: un turno sin producto o un producto declarado por alguien cambia desde ahora, salvo que digan otra cosa).
    /// </summary>
    public static string OpcionSugerida(LimitesDeclaracionProducto limites) =>
        limites.DesdeReemplazo != null && limites.Vigente?.SinConfirmar == true ? Inicio : Ahora;

    /// <summary>
    /// Instante de una hora hh:mm del turno: el día que deja la hora más cerca del medio del turno (el T3 21–05: 02:00 es
    /// del día siguiente, 20:50 del mismo día). La hora es de pared de la planta.
    /// </summary>
    public static DateTimeOffset InstanteDeHora(TimeOnly hora, DateTimeOffset inicioTurno, DateTimeOffset finTurno, TimeZoneInfo zona)
    {
        var inicioPared = TimeZoneInfo.ConvertTime(inicioTurno, zona).DateTime;
        var medio = inicioPared + (finTurno - inicioTurno) / 2;
        var candidato = inicioPared.Date + new TimeSpan(hora.Hour, hora.Minute, 0);
        while (candidato - medio > TimeSpan.FromHours(12))
            candidato = candidato.AddDays(-1);
        while (medio - candidato >= TimeSpan.FromHours(12))
            candidato = candidato.AddDays(1);
        return HoraPlanta.DesdeHoraDePared(candidato, zona);
    }

    /// <summary>Interpreta "hh:mm" (o "h:mm"); null si no es una hora válida.</summary>
    public static TimeOnly? LeerHora(string? texto) =>
        !string.IsNullOrWhiteSpace(texto)
        && TimeOnly.TryParseExact(texto.Trim(), ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"], System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var h)
            ? h
            : null;

    /// <summary>
    /// Qué hacer con los tramos según la opción elegida, o el motivo del rechazo. <paramref name="opcion"/> null = la
    /// sugerida. <paramref name="hora"/> sólo para <see cref="Hora"/> (texto hh:mm, hora de pared de la planta).
    /// <para>Reglas: no antes del inicio del turno ni del Desde del tramo vigente (igual al Desde = reemplazarlo, si es
    /// reemplazable; si lo declaró otro, tiene que ser posterior); no después de ahora.</para>
    /// </summary>
    public static ResultadoDeclaracionProducto Planificar(
        LimitesDeclaracionProducto limites, string? opcion, string? hora, DateTimeOffset ahora, TimeZoneInfo zona, string productoNuevo)
    {
        string Hhmm(DateTimeOffset d) => HoraPlanta.En(d, zona)!.Value.ToString("HH:mm");
        var vigente = limites.Vigente;
        var nombreVigente = vigente?.ProductoMaestro?.Nombre ?? "el producto anterior";

        var elegida = string.IsNullOrWhiteSpace(opcion) ? OpcionSugerida(limites) : opcion.Trim().ToUpperInvariant();
        if (!Opciones.Contains(elegida))
            return ResultadoDeclaracionProducto.Rechazo(CodigoOpcionInvalida,
                "Indicá desde cuándo corre el producto: desde el inicio del turno (INICIO), desde ahora (AHORA) o desde otra hora (HORA).");

        DateTimeOffset desde;
        switch (elegida)
        {
            case Inicio:
                if (limites.DesdeReemplazo is not { } reemplazo)
                    return ResultadoDeclaracionProducto.Rechazo(CodigoInicioNoDisponible,
                        $"{nombreVigente} lo declaró otra persona desde las {Hhmm(vigente!.Desde)}: desde el login no se reemplaza. " +
                        "Elegí desde ahora u otra hora posterior (lo anterior lo corrige el supervisor con \"Corregir producto\").");
                desde = reemplazo;
                break;
            case Ahora:
                desde = ahora;
                break;
            default:
                if (LeerHora(hora) is not { } h)
                    return ResultadoDeclaracionProducto.Rechazo(CodigoHoraRequerida, "Indicá la hora (hh:mm) desde la que corre el producto.");
                desde = InstanteDeHora(h, limites.InicioTurno, limites.FinTurno, zona);
                // La hora se indica al minuto: la del inicio del tramo vigente (aunque tenga segundos) es reemplazarlo.
                if (vigente != null && Hhmm(desde) == Hhmm(vigente.Desde) && Math.Abs((desde - vigente.Desde).TotalMinutes) < 1)
                    desde = vigente.Desde;
                break;
        }

        if (elegida != Ahora && desde > ahora)
            return ResultadoDeclaracionProducto.Rechazo(CodigoFutura, $"La hora no puede ser posterior a ahora ({Hhmm(ahora)}).");
        if (desde < limites.InicioTurno && desde != limites.DesdeReemplazo)
            return ResultadoDeclaracionProducto.Rechazo(CodigoAnteriorAlTurno,
                $"La hora no puede ser anterior al inicio del turno ({Hhmm(limites.InicioTurno)}).");

        if (vigente == null)
        {
            if (desde < limites.Minimo)
                return ResultadoDeclaracionProducto.Rechazo(CodigoAnteriorAlTramo,
                    $"La hora no puede ser anterior a las {Hhmm(limites.Minimo)}: hasta esa hora el turno ya tiene producto declarado.");
            var texto = desde <= limites.InicioTurno ? $"corre desde el inicio del turno ({Hhmm(desde)})"
                : elegida == Inicio ? $"corre desde que terminó el producto anterior ({Hhmm(desde)})"
                : DescribirDesde(elegida, Hhmm(desde));
            return ResultadoDeclaracionProducto.Ok(new PlanDeclaracionProducto(desde, null, null, false, OrigenTramoProducto.LOGIN,
                $"Declarado al entrar: {texto}."));
        }

        if (elegida == Ahora && desde <= vigente.Desde)
        {
            // Borde de reloj (entró en el mismo instante en que arrancó el tramo): reemplaza si puede; si no, un segundo después.
            desde = limites.VigenteReemplazable ? vigente.Desde : vigente.Desde.AddSeconds(1);
        }

        var deQuien = vigente.SinConfirmar ? "heredado, sin confirmar" : vigente.Origen == OrigenTramoProducto.HEREDADO ? "heredado" : "declarado";
        if (desde < vigente.Desde || (desde == vigente.Desde && !limites.VigenteReemplazable))
        {
            return ResultadoDeclaracionProducto.Rechazo(CodigoAnteriorAlTramo, limites.VigenteReemplazable
                ? $"La hora no puede ser anterior a las {Hhmm(vigente.Desde)}, cuando empezó {nombreVigente}."
                : $"La hora tiene que ser posterior a las {Hhmm(vigente.Desde)}: desde esa hora {nombreVigente} lo declaró otra persona " +
                  "(lo anterior lo corrige el supervisor con \"Corregir producto\").");
        }

        if (desde == vigente.Desde)
        {
            var texto = desde <= limites.InicioTurno
                ? $"corre desde el inicio del turno ({Hhmm(desde)})"
                : $"corre desde que empezó {nombreVigente} ({Hhmm(desde)})";
            return ResultadoDeclaracionProducto.Ok(new PlanDeclaracionProducto(desde, vigente, null, false, OrigenTramoProducto.LOGIN,
                $"Declarado al entrar: {texto}; reemplaza {nombreVigente} ({deQuien})."));
        }

        var confirma = vigente.SinConfirmar;
        return ResultadoDeclaracionProducto.Ok(new PlanDeclaracionProducto(desde, null, vigente, confirma, OrigenTramoProducto.CAMBIO,
            $"Declarado al entrar: {DescribirDesde(elegida, Hhmm(desde))}; {nombreVigente} queda hasta esa hora" +
            (confirma ? " (confirmado)." : ".")));
    }

    private static string DescribirDesde(string opcion, string hhmm) =>
        opcion == Ahora ? $"cambio de producto desde ahora ({hhmm})" : $"corre desde las {hhmm} (hora indicada)";
}

/// <summary>
/// Límites para declarar un producto en el turno (T-1114).
/// <para><see cref="Minimo"/>: primera hora aceptada (el Desde del tramo vigente, o el inicio del turno / el fin del último
/// tramo si no hay vigente). <see cref="DesdeReemplazo"/>: el Desde de la opción "desde el inicio" (null = no se ofrece,
/// porque el vigente lo declaró otro).</para>
/// </summary>
public sealed record LimitesDeclaracionProducto(
    DateTimeOffset InicioTurno,
    DateTimeOffset FinTurno,
    TurnoProduccionProducto? Vigente,
    bool VigenteReemplazable,
    DateTimeOffset Minimo,
    DateTimeOffset? DesdeReemplazo)
{
    /// <summary>La opción "desde el inicio" arranca en el inicio del turno (si no, es "desde que empezó el tramo vigente").</summary>
    public bool ReemplazoEsInicioDelTurno => DesdeReemplazo is { } d && d <= InicioTurno;
}

/// <summary>
/// Plan de la declaración: el tramo nuevo arranca en <see cref="Desde"/>; si <see cref="Anula"/> no es null, ese tramo queda
/// anulado por el nuevo; si <see cref="Corta"/> no es null, se cierra en <see cref="Desde"/> (y se confirma si
/// <see cref="ConfirmaCortado"/>). <see cref="Motivo"/>: texto automático para la auditoría del tramo nuevo.
/// </summary>
public sealed record PlanDeclaracionProducto(
    DateTimeOffset Desde,
    TurnoProduccionProducto? Anula,
    TurnoProduccionProducto? Corta,
    bool ConfirmaCortado,
    OrigenTramoProducto Origen,
    string Motivo);

public sealed record ResultadoDeclaracionProducto(PlanDeclaracionProducto? Plan, string? Codigo, string? Mensaje)
{
    public bool EsValido => Plan != null;
    public static ResultadoDeclaracionProducto Ok(PlanDeclaracionProducto plan) => new(plan, null, null);
    public static ResultadoDeclaracionProducto Rechazo(string codigo, string mensaje) => new(null, codigo, mensaje);
}
