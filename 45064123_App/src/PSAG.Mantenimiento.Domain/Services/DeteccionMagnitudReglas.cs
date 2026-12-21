using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Services;

/// <summary>
/// T-1143 (punto 3) · Qué combinaciones de método de detección y magnitud tienen el conteo validado contra un conteo
/// manual. El servicio de conteo elige el algoritmo por el MÉTODO, no por la magnitud: con PASOS mangas, bolsones,
/// paquetes y pallets usan el mismo contador de pulsos en una zona (ProcesadorMangas); con CARRILES, el de brillo por
/// carril (ProcesadorConteo, calibrado para rollos). La magnitud es sólo la etiqueta del conteo. Por eso una cámara
/// sólo puede ser la producción oficial si su combinación está validada (docs/CONTEO_CAMARA.md, sección 13).
/// </summary>
public static class DeteccionMagnitudReglas
{
    /// <summary>
    /// Validadas con video (no se pueden sacar por configuración): mangas por pasos (cámara 10, 19/11/2026) y rollos por
    /// carriles (cámara 09, prueba de factibilidad T-610).
    /// </summary>
    public static readonly IReadOnlyList<string> ValidadasConVideo =
    [
        Clave(MetodoDeteccionCamara.Pasos, MagnitudProduccion.Mangas),
        Clave(MetodoDeteccionCamara.Carriles, MagnitudProduccion.Rollos)
    ];

    /// <summary>Clave "MÉTODO:MAGNITUD" (como se escribe en Camaras:CombinacionesValidadas del appsettings de la API).</summary>
    public static string Clave(string metodo, string magnitud) => $"{metodo}:{magnitud}";

    /// <summary>
    /// Las combinaciones validadas: las de <see cref="ValidadasConVideo"/> más las que agrega la configuración
    /// ("PASOS:BOLSONES", sin distinguir mayúsculas ni espacios). Las que no son un método y una magnitud conocidos
    /// se devuelven aparte (para loguearlas) y no se usan.
    /// </summary>
    public static (IReadOnlySet<string> Validadas, IReadOnlyList<string> Invalidas) Combinaciones(IEnumerable<string?>? configuradas)
    {
        var validadas = new HashSet<string>(ValidadasConVideo, StringComparer.Ordinal);
        var invalidas = new List<string>();
        foreach (var texto in configuradas ?? [])
        {
            if (string.IsNullOrWhiteSpace(texto))
                continue;
            var partes = texto.Split(':');
            var metodo = partes.Length == 2 ? CamaraReglas.Normalizar(partes[0]) : null;
            var magnitud = partes.Length == 2 ? CamaraReglas.Normalizar(partes[1]) : null;
            if (metodo != null && magnitud != null
                && MetodoDeteccionCamara.Todos.Contains(metodo) && MagnitudProduccion.Todas.Contains(magnitud))
                validadas.Add(Clave(metodo, magnitud));
            else
                invalidas.Add(texto);
        }
        return (validadas, invalidas);
    }

    /// <summary>Si la combinación está validada. Sin método o sin magnitud no hay nada que validar (no cuenta).</summary>
    public static bool EsValidada(string? metodo, string? magnitud, IReadOnlySet<string> validadas) =>
        metodo == null || magnitud == null || validadas.Contains(Clave(metodo, magnitud));

    /// <summary>Nombre corto del algoritmo que usa el servicio con ese método.</summary>
    public static string Algoritmo(string metodo) => metodo == MetodoDeteccionCamara.Carriles ? "carriles" : "mangas";

    /// <summary>Descripción del algoritmo para la pantalla.</summary>
    public static string DescripcionAlgoritmo(string metodo) => metodo == MetodoDeteccionCamara.Carriles
        ? "el algoritmo de carriles (brillo de cada carril, calibrado para rollos)"
        : "el algoritmo de mangas (pulsos en una zona)";

    /// <summary>
    /// Aviso para Maestros → Cámaras cuando la combinación no está validada (null si lo está o falta método o magnitud).
    /// </summary>
    public static string? Aviso(string? metodo, string? magnitud, IReadOnlySet<string> validadas) =>
        EsValidada(metodo, magnitud, validadas)
            ? null
            : $"Con este método, {EficienciaCamaraCalculador.Unidad(magnitud!)} se cuenta con {DescripcionAlgoritmo(metodo!)}. " +
              "No está validado: probalo contra un conteo manual antes de usarla como producción oficial.";

    /// <summary>
    /// Por qué la cámara no puede ser la producción oficial con esa combinación (null si puede). Es el rechazo (400) de la
    /// API y el motivo del tilde deshabilitado en la pantalla.
    /// </summary>
    public static string? MotivoNoOficial(string? metodo, string? magnitud, IReadOnlySet<string> validadas) =>
        EsValidada(metodo, magnitud, validadas)
            ? null
            : $"La cámara cuenta {magnitud} con el método de {Algoritmo(metodo!)} ({metodo}): esa combinación no está validada; " +
              "no se puede marcar como producción oficial hasta validarla contra un conteo manual " +
              $"(validada, se habilita agregando {Clave(metodo!, magnitud!)} en Camaras:CombinacionesValidadas del appsettings de la API).";

    /// <summary>
    /// Aviso al editar una cámara que YA era la producción oficial con una combinación no validada (dato de antes de
    /// esta regla): se conserva, pero hay que validarla.
    /// </summary>
    public static string? AvisoOficialExistente(string? metodo, string? magnitud, IReadOnlySet<string> validadas) =>
        EsValidada(metodo, magnitud, validadas)
            ? null
            : $"Esta cámara ya era la producción oficial contando {magnitud} con el método de {Algoritmo(metodo!)} ({metodo}), " +
              "una combinación no validada. Se conserva, pero validala contra un conteo manual (o sacale el tilde): " +
              "si se lo sacás o le cambiás qué cuenta o el método, no se puede volver a poner hasta validarla.";

    /// <summary>
    /// Si se puede guardar la cámara como producción oficial. Una cámara que ya era oficial con la MISMA combinación
    /// (dato existente) se puede seguir guardando: no se rompe lo que ya estaba.
    /// </summary>
    public static bool PuedeSerOficial(string? metodo, string? magnitud, IReadOnlySet<string> validadas,
        bool eraOficial, string? metodoAnterior, string? magnitudAnterior) =>
        EsValidada(metodo, magnitud, validadas)
        || (eraOficial && metodo == metodoAnterior && magnitud == magnitudAnterior);
}
