using PSAG.Mantenimiento.Domain.Entities;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// T-1143 (2b, opción B) · Cierre de la sesión (login) del operario obligado a turno al terminar su ventana para declarar.
/// La ventana y el logout coinciden: el mismo valor, <c>ABM_Turnos.ToleranciaCierreOperadorMinutos</c> (sin parámetro nuevo).
/// <para><b>Qué se compara.</b> El INICIO DE LA SESIÓN (hora del login con usuario y clave; viaja en el token como
/// <see cref="ClaimInicioSesion"/> y un refresh lo conserva, así que no "revive" una sesión vencida) contra el
/// <b>límite</b> de su último tramo de operador: fin del tramo + la tolerancia del turno de ese tramo. El fin del tramo es
/// su <c>Hasta</c> (al vencer la tolerancia el job lo pone en el FinReal del turno; si terminó antes o lo relevaron, la hora
/// en que lo hizo) o, si todavía no tiene, el FinReal del turno de máquina cerrado.</para>
/// <para><b>Cuándo.</b> Sólo si el usuario es obligado a turno y NO es el operador vigente de un turno abierto (con turno
/// abierto nunca se corta). Vencida = ya pasó el límite y la sesión empezó antes del límite. El que vuelve a entrar después
/// (login nuevo) sigue como siempre: sin turno, 409 TURNO_REQUERIDO e "Inicio de turno".</para>
/// </summary>
public static class CierreSesionTurnoReglas
{
    /// <summary>Claim del token con el inicio de la sesión (segundos Unix, UTC). Sin él, se usa <c>iat</c>.</summary>
    public const string ClaimInicioSesion = "inicio_sesion";

    /// <summary>Extensión "codigo" del 401 cuando la sesión terminó con el turno (la Web lleva al login con "Terminó tu turno").</summary>
    public const string CodigoTurnoTerminado = "TURNO_TERMINADO";

    public const string TituloTurnoTerminado = "Terminó tu turno";
    public const string MensajeTurnoTerminado = "Terminó tu turno y se cerró la sesión. Volvé a entrar con tu usuario y clave.";

    /// <summary>La Web avisa esta cantidad de segundos antes de cerrar la sesión.</summary>
    public const int SegundosAviso = 60;

    /// <summary>Fin del tramo del operario: su Hasta o, si sigue vigente en un turno ya cerrado, el fin del turno. Null = sigue.</summary>
    public static DateTimeOffset? FinDelTramo(TurnoProduccionOperador tramo, TurnoProduccion turno) =>
        tramo.Hasta ?? (turno.EstaCerrado ? turno.FinReal ?? turno.FinProgramado : null);

    /// <summary>Límite de la sesión: fin del tramo + tolerancia del turno (minutos; negativa = 0). Null si el tramo sigue.</summary>
    public static DateTimeOffset? Limite(DateTimeOffset? finDelTramo, int toleranciaMinutos) =>
        finDelTramo?.AddMinutes(Math.Max(0, toleranciaMinutos));

    /// <summary>Con el turno abierto, el límite previsto: fin programado + tolerancia (el turno cierra solo a esa hora).</summary>
    public static DateTimeOffset LimitePrevisto(TurnoProduccion turnoAbierto, int toleranciaMinutos) =>
        turnoAbierto.FinProgramado.AddMinutes(Math.Max(0, toleranciaMinutos));

    /// <summary>
    /// La sesión terminó con el turno: hay límite, ya pasó y la sesión empezó antes. Sin inicio conocido (token viejo sin
    /// claims) cuenta como anterior.
    /// </summary>
    public static bool SesionVencida(DateTimeOffset? inicioSesion, DateTimeOffset? limite, DateTimeOffset ahora) =>
        limite is { } l && ahora >= l && (inicioSesion ?? DateTimeOffset.MinValue) < l;

    /// <summary>Inicio de sesión desde el valor del claim (segundos Unix). Null si no es un número.</summary>
    public static DateTimeOffset? InicioDesdeClaim(string? valor) =>
        long.TryParse(valor, out var segundos) ? DateTimeOffset.FromUnixTimeSeconds(segundos) : null;
}
