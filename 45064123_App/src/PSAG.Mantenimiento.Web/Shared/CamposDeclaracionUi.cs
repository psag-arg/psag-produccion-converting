namespace PSAG.Mantenimiento.Web.Shared;

/// <summary>
/// T-1253: campos obligatorios de una declaración de detención en la Web. Misma regla y mismos mensajes que la API
/// (Domain/Services/DeclaracionCamposReglas): tipo de falla, descripción y el tiempo. Equipo y detalle de falla siguen
/// opcionales (no corresponden en todos los casos). Los formularios marcan en rojo el campo, muestran el mensaje abajo y
/// no envían; el aviso de arriba dice todo lo que falta junto.
/// </summary>
public static class CamposDeclaracionUi
{
    public const string Linea = "LineaId";
    public const string TipoFalla = "TipoFallaId";
    public const string Descripcion = "Descripcion";
    public const string HoraArranque = "HoraArranque";
    public const string Minutos = "MinutosDeclarados";
    public const string Horas = "Horas";

    public const string MensajeLinea = "Elegí la línea.";
    public const string MensajeMaquina = "Elegí la máquina.";
    public const string MensajeTipoFalla = "Elegí el tipo de falla.";
    public const string MensajeDescripcion = "Escribí la descripción.";
    public const string MensajeMotivo = "Escribí el motivo.";
    public const string MensajeTiempoDeclaracion = "Completá la hora de arranque o los minutos de parada.";
    public const string MensajeTiempoAlta = "Completá los minutos de parada o la hora de inicio y fin.";
    public const string MensajeHoras = "Completá la hora desde y hasta.";

    public static readonly IReadOnlyDictionary<string, string> Ninguno = new Dictionary<string, string>();

    /// <summary>Declaración de una detención de la cámara: hora de arranque o minutos (si falta, se marcan los dos).</summary>
    public static IReadOnlyDictionary<string, string> Declaracion(int? tipoFallaId, string? descripcion, TimeOnly? horaArranque, int? minutos)
    {
        var faltan = Comunes(tipoFallaId, descripcion, MensajeDescripcion);
        if (horaArranque == null && minutos is not > 0)
        {
            faltan[HoraArranque] = MensajeTiempoDeclaracion;
            faltan[Minutos] = MensajeTiempoDeclaracion;
        }
        return faltan;
    }

    /// <summary>Alta o edición de una detención (listado de detenciones): línea, tipo, descripción y minutos u horas.</summary>
    public static IReadOnlyDictionary<string, string> Alta(int lineaId, int? tipoFallaId, string? descripcion, bool tieneTiempo)
    {
        var faltan = new Dictionary<string, string>();
        if (lineaId <= 0)
            faltan[Linea] = MensajeLinea;
        foreach (var (campo, mensaje) in Comunes(tipoFallaId, descripcion, MensajeDescripcion))
            faltan[campo] = mensaje;
        if (!tieneTiempo)
            faltan[Minutos] = MensajeTiempoAlta;
        return faltan;
    }

    /// <summary>Declaración manual del supervisor (/detenciones/declarar-manual): máquina, desde y hasta, tipo y motivo.</summary>
    public static IReadOnlyDictionary<string, string> Manual(int lineaId, TimeOnly? desde, TimeOnly? hasta, int? tipoFallaId, string? motivo)
    {
        var faltan = new Dictionary<string, string>();
        if (lineaId <= 0)
            faltan[Linea] = MensajeMaquina;
        if (desde == null || hasta == null)
            faltan[Horas] = MensajeHoras;
        foreach (var (campo, mensaje) in Comunes(tipoFallaId, motivo, MensajeMotivo))
            faltan[campo] = mensaje;
        return faltan;
    }

    /// <summary>Aviso de arriba del formulario: todo lo que falta, cada mensaje una vez.</summary>
    public static string Aviso(IReadOnlyDictionary<string, string> faltan) =>
        "Faltan datos obligatorios: " + string.Join(" ", faltan.Values.Distinct());

    /// <summary>Clase de Bootstrap para el campo: roja si falta.</summary>
    public static string Clase(IReadOnlyDictionary<string, string> faltan, string campo) =>
        faltan.ContainsKey(campo) ? "is-invalid" : string.Empty;

    private static Dictionary<string, string> Comunes(int? tipoFallaId, string? descripcion, string mensajeDescripcion)
    {
        var faltan = new Dictionary<string, string>();
        if (tipoFallaId is not > 0)
            faltan[TipoFalla] = MensajeTipoFalla;
        if (string.IsNullOrWhiteSpace(descripcion))
            faltan[Descripcion] = mensajeDescripcion;
        return faltan;
    }
}
