using PSAG.Mantenimiento.Web.Models;

namespace PSAG.Mantenimiento.Web.Shared;

/// <summary>
/// T-1143 (punto 3) · Estado del tilde "Cuenta la producción oficial" en Maestros → Cámaras. Si la combinación de método
/// y magnitud está validada lo dice la API (<see cref="CombinacionMagnitudDto"/>, desde Camaras:CombinacionesValidadas);
/// acá sólo se busca. Igual que la API: una cámara que YA era oficial con la misma combinación la conserva (avisa).
/// </summary>
public static class ProduccionOficialUi
{
    /// <summary>Aviso bajo el selector, si el tilde está deshabilitado y por qué.</summary>
    public sealed record Estado(string? Aviso, bool Deshabilitado, string? Motivo);

    private static readonly Estado SinAviso = new(null, false, null);

    public static Estado Calcular(CamaraDto camara, CamaraDto? original, IReadOnlyList<CombinacionMagnitudDto> combinaciones)
    {
        if (!camara.Cuenta || string.IsNullOrEmpty(camara.Magnitud) || string.IsNullOrEmpty(camara.MetodoDeteccion))
            return SinAviso;
        var combinacion = combinaciones.FirstOrDefault(c => c.MetodoDeteccion == camara.MetodoDeteccion && c.Magnitud == camara.Magnitud);
        if (combinacion == null || combinacion.Validada)
            return SinAviso;

        var yaEraOficial = original is { CuentaProduccionOficial: true }
                           && original.MetodoDeteccion == camara.MetodoDeteccion && original.Magnitud == camara.Magnitud;
        return yaEraOficial
            ? new Estado(combinacion.AvisoOficialExistente ?? combinacion.Aviso, false, null)
            : new Estado(combinacion.Aviso, true, combinacion.MotivoNoOficial);
    }
}
