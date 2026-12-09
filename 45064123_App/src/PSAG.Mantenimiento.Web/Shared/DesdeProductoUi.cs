using System.Globalization;
using PSAG.Mantenimiento.Web.Models;

namespace PSAG.Mantenimiento.Web.Shared;

/// <summary>
/// T-1114 · "¿Desde qué hora corre este producto?" al entrar al turno con un producto distinto del vigente. La regla es de
/// la API (DeclaracionProductoReglas, que valida de nuevo); acá sólo se arman las opciones, se pre-valida la hora y se
/// escribe el resumen de lo que va a pasar. Horas de planta (las que manda la API).
/// </summary>
public static class DesdeProductoUi
{
    public const string Inicio = "INICIO";
    public const string Ahora = "AHORA";
    public const string Hora = "HORA";

    public sealed record OpcionDesde(string Codigo, string Texto);

    /// <summary>Se pregunta sólo si eligió un producto y es distinto del vigente (el mismo confirma, sin pregunta).</summary>
    public static bool Preguntar(OpcionTurnoProduccionDto o, int? productoElegido) =>
        productoElegido != null && o.Productos.Count > 0 && productoElegido != o.ProductoActualId && o.InicioTurno != null;

    public static string Hhmm(DateTimeOffset? d) => d?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "--:--";

    /// <summary>
    /// Opciones válidas: "desde el inicio del turno" (o "desde que empezó X" si el tramo vigente empezó después) sólo si
    /// la API la ofrece (el vigente no lo declaró otra persona); "desde ahora" y "desde otra hora", siempre.
    /// </summary>
    public static IReadOnlyList<OpcionDesde> Opciones(OpcionTurnoProduccionDto o, DateTimeOffset ahora)
    {
        var lista = new List<OpcionDesde>();
        if (o.DesdeReemplazo is { } r)
        {
            lista.Add(new OpcionDesde(Inicio, r <= o.InicioTurno
                ? $"Desde el inicio del turno ({Hhmm(o.InicioTurno)})"
                : o.ProductoActualId == null
                    ? $"Desde que terminó el producto anterior ({Hhmm(r)})"
                    : $"Desde que empezó {o.ProductoActualNombre ?? "el producto actual"} ({Hhmm(r)})"));
        }
        lista.Add(new OpcionDesde(Ahora, $"Desde ahora ({Hhmm(ahora)})"));
        lista.Add(new OpcionDesde(Hora, "Desde otra hora"));
        return lista;
    }

    /// <summary>Opción inicial: la sugerida por la API si es válida; si no, AHORA.</summary>
    public static string Sugerida(OpcionTurnoProduccionDto o) =>
        o.DesdeSugerido == Inicio && o.DesdeReemplazo != null ? Inicio : Ahora;

    /// <summary>
    /// Lee "hh:mm" (o "h:mm"). También "hh:mm:ss": Blazor normaliza el valor de un &lt;input type="time"&gt; en el evento
    /// change a "17:30:00" (para poder enlazarlo a TimeOnly), aunque el navegador muestre "17:30".
    /// </summary>
    public static TimeOnly? LeerHora(string? texto) =>
        !string.IsNullOrWhiteSpace(texto)
        && TimeOnly.TryParseExact(texto.Trim(), ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var h)
            ? h
            : null;

    /// <summary>Valor del input de hora tal como llega del evento ("17:30:00") → "17:30"; si no es una hora, el texto tal cual.</summary>
    public static string? NormalizarHora(string? texto) =>
        LeerHora(texto) is { } h ? h.ToString("HH:mm", CultureInfo.InvariantCulture) : texto;

    /// <summary>Instante de la hora hh:mm dentro del turno (el día más cerca del medio del turno; como la API).</summary>
    public static DateTimeOffset? InstanteDeHora(OpcionTurnoProduccionDto o, TimeOnly hora)
    {
        if (o.InicioTurno is not { } inicio || o.FinTurno is not { } fin)
            return null;
        var medio = inicio + (fin - inicio) / 2;
        var candidato = new DateTimeOffset(inicio.Date + new TimeSpan(hora.Hour, hora.Minute, 0), inicio.Offset);
        while (candidato - medio > TimeSpan.FromHours(12))
            candidato = candidato.AddDays(-1);
        while (medio - candidato >= TimeSpan.FromHours(12))
            candidato = candidato.AddDays(1);
        return candidato;
    }

    /// <summary>Desde resultante de la opción, o null si falta / no es válida la hora.</summary>
    public static DateTimeOffset? Desde(OpcionTurnoProduccionDto o, string opcion, string? hora, DateTimeOffset ahora) => opcion switch
    {
        Inicio => o.DesdeReemplazo,
        Ahora => ahora,
        _ => LeerHora(hora) is { } h ? InstanteDeHora(o, h) : null
    };

    /// <summary>Error para mostrar antes de enviar (la API valida igual), o null.</summary>
    public static string? Validar(OpcionTurnoProduccionDto o, string opcion, string? hora, DateTimeOffset ahora)
    {
        if (opcion != Hora)
            return null;
        if (LeerHora(hora) == null)
            return "Indicá la hora en formato hh:mm (por ejemplo 05:20).";
        var desde = Desde(o, opcion, hora, ahora)!.Value;
        if (desde > ahora)
            return $"La hora no puede ser posterior a ahora ({Hhmm(ahora)}).";
        if (desde < o.InicioTurno && !MismoMinuto(desde, o.DesdeReemplazo))
            return $"La hora no puede ser anterior al inicio del turno ({Hhmm(o.InicioTurno)}).";
        if (o.ProductoActualDesde is { } d)
        {
            if (MismoMinuto(desde, d) ? o.ProductoActualDeOtro : desde < d)
                return o.ProductoActualDeOtro
                    ? $"La hora tiene que ser posterior a las {Hhmm(d)}: desde esa hora {o.ProductoActualNombre} lo declaró otra persona (lo anterior lo corrige el supervisor)."
                    : $"La hora no puede ser anterior a las {Hhmm(d)}, cuando empezó {o.ProductoActualNombre}.";
        }
        else if (o.DesdeMinimo is { } m && desde < m && !MismoMinuto(desde, m))
        {
            return $"La hora no puede ser anterior a las {Hhmm(m)}.";
        }
        return null;
    }

    /// <summary>Resumen de lo que va a pasar ("El turno queda con SH 50 desde las 05:00; se reemplaza SH 30 (heredado).").</summary>
    public static string? Resumen(OpcionTurnoProduccionDto o, string productoNuevo, string opcion, string? hora, DateTimeOffset ahora)
    {
        if (Validar(o, opcion, hora, ahora) != null || Desde(o, opcion, hora, ahora) is not { } desde)
            return null;
        var actual = o.ProductoActualNombre;
        if (o.ProductoActualDesde is not { } desdeActual || actual == null)
            return $"El turno queda con {productoNuevo} desde las {Hhmm(desde)}.";
        if (opcion == Inicio || MismoMinuto(desde, desdeActual))
            return $"El turno queda con {productoNuevo} desde las {Hhmm(desde)}; se reemplaza {actual}" +
                   (o.ProductoSinConfirmar ? " (heredado)." : ".");
        return $"{actual} queda hasta las {Hhmm(desde)}{(o.ProductoSinConfirmar ? " (lo confirmás hasta esa hora)" : "")} y " +
               $"{productoNuevo} corre desde las {Hhmm(desde)}.";
    }

    private static bool MismoMinuto(DateTimeOffset a, DateTimeOffset? b) =>
        b is { } x && Math.Abs((a - x).TotalSeconds) < 60 && Hhmm(a) == Hhmm(x);
}
