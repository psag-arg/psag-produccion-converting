using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// Reglas de la detención automática por cámara (T-610). Funciones puras: las usan la ingesta del servicio de
/// cámara, la declaración del operador y el aviso de fin de turno.
/// </summary>
public static class DetencionCamaraReglas
{
    /// <summary>Umbral por defecto (reunión 03/11/2026 [26:21]): 5 minutos, configurable por cámara.</summary>
    public const int MinutosUmbralPorDefecto = 5;

    public const int SegundosUmbralPorDefecto = MinutosUmbralPorDefecto * 60;

    /// <summary>Minutos antes del fin del turno en que se avisa al operador que le quedan detenciones sin declarar.</summary>
    public const int MinutosAvisoFinTurnoPorDefecto = 30;

    /// <summary>Duración máxima que se acepta al declarar con hora de arranque.</summary>
    public const int MaximoHorasDeclaradas = 12;

    /// <summary>Usuario técnico con el que queda creada la detención automática (CreadoPorUsuarioId).</summary>
    public const string UsuarioSistemaCamara = "SISTEMA-CAMARA";

    /// <summary>Una detención pendiente de declaración no se edita: se declara.</summary>
    public const string MensajeEditarPendiente =
        "La detención está pendiente de declaración: no se edita. Declarala desde Mis pendientes (Declarar).";

    /// <summary>
    /// Rango del umbral de detención en segundos (CAM_Camaras.UmbralDetencionSegundos, T-798 etapa 4). Mínimo 30 s
    /// (criterio del 20/11: "hoy 30 s"; la cámara 10 da una parada a los 10 s sin mangas desde T-784, la 09 a los
    /// 20 s). El máximo equivale a 240 minutos.
    /// </summary>
    public const int SegundosUmbralMinimo = 30;
    public const int SegundosUmbralMaximo = 240 * 60;

    /// <summary>
    /// La detención sólo se crea si la parada llegó al umbral efectivo de la cámara, en segundos (inclusive; ver
    /// <see cref="UmbralSegundos(Camara)"/>). Un valor fuera de rango vuelve al por defecto (5 min).
    /// </summary>
    public static bool SuperaUmbral(DateTimeOffset inicio, DateTimeOffset hasta, int segundosUmbral) =>
        hasta - inicio >= TimeSpan.FromSeconds(UmbralSegundosValido(segundosUmbral));

    /// <summary>
    /// Umbral efectivo de la cámara, en segundos: <c>UmbralDetencionSegundos</c> si está cargado y en rango; si no,
    /// el por defecto (5 min). ÚNICO lugar donde se decide el umbral: ingesta, log de paradas y microcortes usan esto.
    /// </summary>
    public static int UmbralSegundos(Camara camara) => UmbralSegundos(camara.UmbralDetencionSegundos);

    public static int UmbralSegundos(int? segundosUmbral) =>
        segundosUmbral is { } s ? UmbralSegundosValido(s) : SegundosUmbralPorDefecto;

    /// <summary>Umbral en segundos dentro del rango admitido (fuera de rango vuelve al por defecto, 5 min).</summary>
    public static int UmbralSegundosValido(int segundosUmbral) =>
        segundosUmbral is >= SegundosUmbralMinimo and <= SegundosUmbralMaximo ? segundosUmbral : SegundosUmbralPorDefecto;

    /// <summary>Motivo por el que el umbral cargado en Maestros → Cámaras no es válido, o null (vacío = por defecto).</summary>
    public static string? MotivoUmbralInvalido(int? segundosUmbral) =>
        segundosUmbral is null or (>= SegundosUmbralMinimo and <= SegundosUmbralMaximo)
            ? null
            : $"El umbral de detención tiene que estar entre {SegundosUmbralMinimo} segundos y {SegundosUmbralMaximo / 60} minutos " +
              "(la cámara confirma una parada recién a los 10-20 s).";

    /// <summary>Umbral legible para mostrar: "5 min" si es un número entero de minutos, si no "45 s".</summary>
    public static string TextoUmbral(int segundosUmbral) =>
        segundosUmbral % 60 == 0 ? $"{segundosUmbral / 60} min" : $"{segundosUmbral} s";

    /// <summary>Umbral de la parada: el guardado al ingresarla (T-784) o, en las anteriores, el actual de su cámara.</summary>
    public static int? UmbralSegundos(ParadaCamara parada) =>
        parada.UmbralSegundos ?? (parada.Camara == null ? null : UmbralSegundos(parada.Camara));

    /// <summary>Marca de la parada: la guardada al ingresarla o, en las anteriores, calculada con el umbral actual.</summary>
    public static bool SuperaUmbral(ParadaCamara parada) =>
        parada.SuperaUmbral
        ?? (UmbralSegundos(parada) is { } umbral && SuperaUmbral(parada.FechaHoraInicio, parada.FechaHoraFin, umbral));

    /// <summary>Umbral efectivo legible de la cámara ("5 min", "45 s").</summary>
    public static string TextoUmbral(Camara camara) => TextoUmbral(UmbralSegundos(camara));

    /// <summary>Texto de la detención automática que ve el operador mientras está pendiente (la descripción la escribe él).</summary>
    public static string ObservacionAlta(string codigoCamara, DateTimeOffset inicioPlanta, bool inicioIncierto) =>
        $"Detención creada por la cámara {codigoCamara}: parada desde {inicioPlanta:HH:mm:ss}" +
        (inicioIncierto ? " (la cámara arrancó con la máquina parada: pudo empezar antes)." : ".");

    /// <summary>
    /// T-1226: observación del historial cuando la cámara cierra la detención (pone el arranque detectado). Sólo si hay
    /// algo que avisar: el fin de la parada es incierto (la cámara perdió, congeló o re-ancló el video cerca del arranque:
    /// la hora es la última que vio parada) o la detención ya estaba declarada (lo declarado no cambia). Null si no.
    /// </summary>
    public static string? ObservacionArranqueDetectado(DateTimeOffset arranquePlanta, bool dudoso, bool yaDeclarada)
    {
        if (!dudoso && !yaDeclarada)
            return null;
        var texto = $"La cámara cerró la parada: arranque detectado a las {arranquePlanta:HH:mm:ss}";
        if (dudoso)
            texto += " (DUDOSO: la cámara perdió o re-ancló el video cerca del arranque; es la última hora que la vio parada)";
        if (yaDeclarada)
            texto += ". La detención ya estaba declarada: no cambia lo declarado";
        return texto + ".";
    }

    /// <summary>
    /// T-1226 (fin cierto): la parada cerrada llegó después de que el cambio de turno cortara la detención, y terminó antes
    /// del corte. El arranque detectado pasa del corte al fin real de la parada.
    /// </summary>
    public static string ObservacionArranqueCorregido(DateTimeOffset finPlanta, DateTimeOffset cortePlanta) =>
        $"La cámara cerró la parada a las {finPlanta:HH:mm:ss}, antes del corte de las {cortePlanta:HH:mm} (la parada cerrada llegó " +
        "después del cambio de turno): el arranque detectado pasa a esa hora.";

    /// <summary>
    /// T-1226 (fin cierto): parte de una parada cortada por turno que empieza después de que la parada terminó (la cerrada
    /// llegó tarde). No se borra (insert-only): queda en 0 min, sin arranque declarado.
    /// </summary>
    public static string ObservacionParteNoCorresponde(DateTimeOffset finPlanta) =>
        $"La parada de la cámara terminó a las {finPlanta:HH:mm:ss}, antes de que empezara esta parte: no corresponde (0 min detectados).";

    /// <summary>
    /// T-1226: el arranque detectado de la detención es dudoso: es el fin de su parada de cámara y la parada terminó con
    /// <see cref="ParadaCamara.FinIncierto"/>. Una parte que terminó en el corte del turno no es dudosa.
    /// </summary>
    public static bool EsArranqueDudoso(Detencion detencion, ParadaCamara? parada) =>
        parada is { FinIncierto: true } p && detencion.FechaHoraArranqueDetectada is { } a && a == p.FechaHoraFin;

    /// <summary>
    /// Motivo por el que la declaración no se puede guardar, o null. Mismas exigencias que una detención manual
    /// (descripción obligatoria, minutos positivos) más la hora de arranque, que tiene que ser posterior a la parada
    /// y no futura.
    /// </summary>
    public static string? MotivoDeclaracionInvalida(
        Detencion detencion, string? descripcion, DateTimeOffset? arranque, int? minutosDeclarados, DateTimeOffset ahora)
    {
        if (detencion.EstadoActual != EstadoDetencion.PENDIENTE_JUSTIFICACION)
            return "La detención ya fue declarada.";
        if (string.IsNullOrWhiteSpace(descripcion))
            return "La descripción es obligatoria.";
        if (descripcion.Trim().Length > 2000)
            return "La descripción no puede exceder 2000 caracteres.";
        if (arranque is { } a)
        {
            if (detencion.FechaHoraParada is { } p && a <= p)
                return "La hora de arranque tiene que ser posterior a la hora de parada.";
            // HH:mm menor que la parada se toma como del día siguiente; más de 12 h es casi seguro un error de tipeo.
            if (detencion.FechaHoraParada is { } p2 && a - p2 > TimeSpan.FromHours(MaximoHorasDeclaradas))
                return $"La hora de arranque es anterior a la de parada o la parada duraría más de {MaximoHorasDeclaradas} h. Revisala.";
            if (a > ahora.AddMinutes(10))
                return "La hora de arranque no puede ser futura.";
            return null;
        }
        if (minutosDeclarados is not > 0)
            return "Completá la hora de arranque o los minutos de parada.";
        return null;
    }

    /// <summary>
    /// Duración DETECTADA por la cámara de una detención pendiente (o de una de sus partes, si la parada cruzó de turno),
    /// en segundos: desde la parada hasta el arranque detectado (el corte, en la parte de un turno que terminó) o, si la
    /// máquina sigue parada, hasta <paramref name="siSigueParada"/>. Null sin hora de parada. NO es MinutosEfectivos (que
    /// en una pendiente es 0 hasta que se declara): es lo que se muestra y lo que el tablero cuenta como "pendiente".
    /// ÚNICA función para eso (tablero, detalle, listado y Mis pendientes).
    /// </summary>
    public static int? SegundosDetectados(DateTimeOffset? parada, DateTimeOffset? arranqueDetectado, DateTimeOffset siSigueParada)
    {
        if (parada is not { } p)
            return null;
        var fin = arranqueDetectado ?? siSigueParada;
        return fin <= p ? 0 : (int)Math.Round((fin - p).TotalSeconds, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Segundos detectados de una detención: sólo para las PENDIENTES de declaración con hora de parada (null en el resto).
    /// Si la parada sigue, cuenta hasta ahora (turno abierto) o hasta el fin del turno (ya cerrado: lo que siguió es otra parte).
    /// </summary>
    public static int? SegundosDetectados(Detencion detencion, TurnoProduccion? turno, DateTimeOffset ahora) =>
        detencion.EsPendienteDeclaracion
            ? SegundosDetectados(detencion.FechaHoraParada, detencion.FechaHoraArranqueDetectada, HastaSiSigueParada(turno, ahora))
            : null;

    /// <summary>Hasta dónde cuenta una pendiente que sigue parada: ahora con el turno abierto; el fin del turno si ya cerró.</summary>
    public static DateTimeOffset HastaSiSigueParada(TurnoProduccion? turno, DateTimeOffset ahora) =>
        turno is { EstaCerrado: true } t ? t.FinReal ?? t.FinProgramado : ahora;

    /// <summary>Los segundos detectados redondeados al minuto (los minutos pendientes del tablero).</summary>
    public static int MinutosDetectados(int? segundos) =>
        segundos is { } s && s > 0 ? (int)Math.Round(s / 60m, MidpointRounding.AwayFromZero) : 0;

    /// <summary>Duración legible: menos de un minuto en segundos ("40 s"), si no en minutos ("30 min").</summary>
    public static string TextoDuracion(int segundos) =>
        segundos < 60 ? $"{Math.Max(0, segundos)} s" : $"{MinutosDetectados(segundos)} min";

    /// <summary>
    /// Turno automático: la parte de una parada que sigue en el turno siguiente se declara hasta el corte (el fin del
    /// turno). Motivo por el que el arranque o los minutos declarados pasan del corte, o null.
    /// </summary>
    public static string? MotivoPasaDelCorte(DateTimeOffset? parada, DateTimeOffset corte, DateTimeOffset? arranque, int? minutosDeclarados, string horaCorte)
    {
        if (arranque is { } a && a > corte)
            return $"La parada sigue en el turno siguiente (es otra detención): en esta declará el arranque hasta las {horaCorte}.";
        if (arranque == null && parada is { } p && minutosDeclarados is { } m && m > Math.Ceiling((corte - p).TotalMinutes))
            return $"La parada sigue en el turno siguiente (es otra detención): en esta declará los minutos hasta las {horaCorte}.";
        return null;
    }

    /// <summary>
    /// Minutos efectivos al declarar: con hora de arranque, la diferencia con la parada (CALCULADO, igual que una
    /// detención manual con horario); si no, los minutos que tipea el operador (DECLARADO).
    /// </summary>
    public static (OrigenTiempo Origen, int Minutos) TiempoDeclarado(DateTimeOffset? parada, DateTimeOffset? arranque, int? minutosDeclarados)
    {
        if (parada is { } p && arranque is { } a && a > p)
            return (OrigenTiempo.CALCULADO, Math.Max(1, (int)(a - p).TotalMinutes));
        return (OrigenTiempo.DECLARADO, Math.Max(1, minutosDeclarados ?? 1));
    }

    /// <summary>
    /// Minutos que faltan para el fin del turno que contiene <paramref name="horaPlanta"/>, o null si la hora no
    /// es de ese turno. Contempla turnos que cruzan medianoche.
    /// </summary>
    public static int? MinutosParaFinDeTurno(Turno turno, TimeOnly horaPlanta)
    {
        if (!turno.ContieneHora(horaPlanta))
            return null;
        var ahora = horaPlanta.ToTimeSpan();
        var fin = turno.HoraFin.ToTimeSpan();
        var falta = fin > ahora ? fin - ahora : TimeSpan.FromDays(1) - ahora + fin;
        return (int)Math.Ceiling(falta.TotalMinutes);
    }

    /// <summary>
    /// Hora de pared en que empezó el turno en curso que contiene <paramref name="ahoraPared"/>. Un nocturno
    /// (21:00 a 05:00) a las 02:00 empezó el día anterior: la fecha de inicio identifica a ESE turno (la noche
    /// siguiente es otro), igual que la eficiencia, que asigna el nocturno al día en que empieza.
    /// </summary>
    public static DateTime InicioTurnoEnCurso(Turno turno, DateTime ahoraPared)
    {
        var inicio = ahoraPared.Date.Add(turno.HoraInicio.ToTimeSpan());
        return TimeOnly.FromDateTime(ahoraPared) >= turno.HoraInicio ? inicio : inicio.AddDays(-1);
    }

    /// <summary>Hay que avisar: faltan <paramref name="minutosAntes"/> minutos o menos para el fin del turno y hay pendientes.</summary>
    public static bool CorrespondeAvisoFinTurno(int? minutosParaFin, int pendientes, int minutosAntes) =>
        pendientes > 0 && minutosParaFin is { } m && m <= minutosAntes;

    /// <summary>Quién ve la solapa "Pendiente de declaración": operario, supervisor y administrador.</summary>
    public static bool VeDeclaracion(IEnumerable<string> roles) =>
        roles.Any(r => r is Common.RolesSistema.Operario or Common.RolesSistema.Supervisor or Common.RolesSistema.Administrador);

    /// <summary>
    /// Filtro por línea de las pendientes de declaración: cada uno ve las de sus líneas asignadas; el administrador
    /// y el supervisor que no tienen líneas asignadas ven todas (el operario sin líneas no ve ninguna).
    /// </summary>
    public static bool VeTodasLasLineasParaDeclarar(IEnumerable<string> roles, int lineasAsignadas) =>
        lineasAsignadas == 0 && roles.Any(r => r is Common.RolesSistema.Administrador or Common.RolesSistema.Supervisor);

    /// <summary>
    /// T-1143 (2a) · Pendiente de declarar de OTRO turno que el obligado a turno ve (SÓLO VER, no la declara): las suyas
    /// (era el operador vigente a la hora de la parada: <c>Detencion.OperadorUsuarioId</c>) de cualquier turno o día, y las
    /// de sus líneas asignadas que quedaron SIN OPERADOR (nadie estaba en el turno a esa hora). Las de otro operador, no.
    /// </summary>
    public static bool VePendienteDeOtroTurno(string? operadorUsuarioId, int lineaId, string usuarioId, IReadOnlyCollection<int> lineasAsignadas) =>
        operadorUsuarioId == usuarioId || (operadorUsuarioId == null && lineasAsignadas.Contains(lineaId));

    /// <summary>Identificador único de la alerta: cámara + tipo + inicio (UTC), como las paradas.</summary>
    public static string IdentificadorAlerta(string codigoCamara, TipoAlertaCamara tipo, DateTimeOffset inicio) =>
        $"{codigoCamara}-{tipo}-{inicio.ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}";

    /// <summary>Texto de cada tipo de alerta para las pantallas.</summary>
    public static string DescripcionAlerta(TipoAlertaCamara tipo) => tipo switch
    {
        TipoAlertaCamara.CONGELADA => "Cámara congelada",
        TipoAlertaCamara.SIN_VIDEO => "Pérdida de conexión de cámara",
        TipoAlertaCamara.SIN_DATOS => "Cámara sin datos con el turno abierto",
        TipoAlertaCamara.SIN_CONFIGURACION => "Cámara habilitada sin calibración en el servicio",
        _ => tipo.ToString()
    };

    /// <summary>
    /// Alerta SIN_DATOS (T-798 etapa 4): con el turno ABIERTO, la cámara oficial no manda minutos desde
    /// <paramref name="referencia"/> (el último minuto recibido o, si es posterior, el inicio del turno) hace más de
    /// <paramref name="minutosSinDatos"/>. "Sin datos" no es producción cero: un minuto con cantidad 0 es un dato.
    /// </summary>
    public static bool CorrespondeAlertaSinDatos(DateTimeOffset referencia, DateTimeOffset ahora, int minutosSinDatos) =>
        ahora - referencia > TimeSpan.FromMinutes(Math.Max(1, minutosSinDatos));
}
