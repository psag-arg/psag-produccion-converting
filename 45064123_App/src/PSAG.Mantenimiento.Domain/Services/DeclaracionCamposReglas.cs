namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// T-1253: campos obligatorios al declarar una detención (la de la cámara, el alta manual y la edición). Funciones puras:
/// devuelven, por campo, el mensaje de lo que falta (vacío = está todo). La API responde 400 con <c>errors: { campo:
/// [mensaje] }</c> y la Web marca los mismos campos con los mismos mensajes.
/// <para>
/// Obligatorios SIEMPRE: tipo de falla, descripción y el tiempo (hora de arranque o minutos; en el alta, minutos u horas
/// desde/hasta). NO están acá, porque no corresponden en todos los casos y lo decide Emiliano: el equipo (hay líneas sin
/// equipos y paradas que son de toda la máquina) y el detalle de falla (depende de que el catálogo tenga detalles para
/// ese tipo y equipo). Siguen opcionales como antes.
/// </para>
/// Sólo se valida al guardar (declarar, crear, editar): leer una detención vieja incompleta no exige nada.
/// </summary>
public static class DeclaracionCamposReglas
{
    public const string CampoLinea = "LineaId";
    public const string CampoTipoFalla = "TipoFallaId";
    public const string CampoDescripcion = "Descripcion";
    public const string CampoHoraArranque = "HoraArranque";
    public const string CampoMinutos = "MinutosDeclarados";

    public const string MensajeLinea = "Elegí la línea.";
    public const string MensajeTipoFalla = "Elegí el tipo de falla.";
    public const string MensajeDescripcion = "Escribí la descripción.";
    public const string MensajeTiempoDeclaracion = "Completá la hora de arranque o los minutos de parada.";
    public const string MensajeTiempoAlta = "Completá los minutos de parada o la hora de inicio y fin.";

    public const string TituloFaltanDatos = "Faltan datos obligatorios";

    /// <summary>
    /// Declaración de una detención de la cámara (<c>DeclararDetencionRequest</c>). La hora de arranque y los minutos son
    /// alternativos: falta el tiempo si no viene ninguno de los dos (se marcan los dos campos).
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> FaltantesDeclaracion(
        int? tipoFallaId, string? descripcion, TimeOnly? horaArranque, int? minutosDeclarados)
    {
        var faltan = Comunes(tipoFallaId, descripcion);
        if (horaArranque == null && minutosDeclarados is not > 0)
        {
            faltan[CampoHoraArranque] = [MensajeTiempoDeclaracion];
            faltan[CampoMinutos] = [MensajeTiempoDeclaracion];
        }
        return faltan;
    }

    /// <summary>
    /// Alta de una detención (manual o clásica, <c>CrearDetencionRequest</c>). <paramref name="minutosEfectivos"/> es el
    /// tiempo calculado con la misma regla que el alta (minutos declarados u horas desde/hasta).
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> FaltantesAlta(
        int lineaId, int? tipoFallaId, string? descripcion, int minutosEfectivos)
    {
        var faltan = new Dictionary<string, string[]>();
        if (lineaId <= 0)
            faltan[CampoLinea] = [MensajeLinea];
        foreach (var (campo, mensajes) in Comunes(tipoFallaId, descripcion))
            faltan[campo] = mensajes;
        if (minutosEfectivos <= 0)
            faltan[CampoMinutos] = [MensajeTiempoAlta];
        return faltan;
    }

    /// <summary>
    /// Edición (o corrección en tolerancia) de una detención ya registrada. <paramref name="minutosEfectivos"/> es el
    /// tiempo como quedaría (TiempoDetencionCalculador.Editar conserva lo que el usuario no cargó): sólo falta si queda
    /// en 0. Una detención vieja sin tipo de falla o sin descripción se puede leer, pero para guardar un cambio hay que
    /// completarla.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> FaltantesEdicion(int? tipoFallaId, string? descripcion, int minutosEfectivos)
    {
        var faltan = Comunes(tipoFallaId, descripcion);
        if (minutosEfectivos <= 0)
            faltan[CampoMinutos] = [MensajeTiempoAlta];
        return faltan;
    }

    /// <summary>Texto único para el detail del 400 (la Web lo muestra arriba del formulario): cada mensaje una vez.</summary>
    public static string Resumen(IReadOnlyDictionary<string, string[]> faltan) =>
        string.Join(" ", faltan.Values.SelectMany(m => m).Distinct());

    private static Dictionary<string, string[]> Comunes(int? tipoFallaId, string? descripcion)
    {
        var faltan = new Dictionary<string, string[]>();
        if (tipoFallaId is not > 0)
            faltan[CampoTipoFalla] = [MensajeTipoFalla];
        if (string.IsNullOrWhiteSpace(descripcion))
            faltan[CampoDescripcion] = [MensajeDescripcion];
        return faltan;
    }
}
