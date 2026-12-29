using System.Text.Json;

namespace PSAG.Mantenimiento.ConteoCamara.Salida;

/// <summary>
/// T-1218 · Renombrar una cámara en Maestros (prod: T3-CAM28 → T3-CAM29) sin perder minutos.
/// <para>
/// Hasta el próximo refresco de la configuración (Api:MinutosRefrescoConfiguracion, 5 min) el servicio sigue mandando con
/// el código viejo y la API rechaza esos lotes (400 "No existe la cámara"): quedan en la carpeta de pendientes del código
/// viejo (todos con el mismo motivo, así que no se apartan a rechazados\). Al refrescar, la cámara vieja se detiene (deja
/// también el minuto en curso en minuto-en-curso.json) y la nueva arranca con OTRA carpeta (pendientes\&lt;código&gt;): sin
/// esto, esos lotes quedaban huérfanos. El servicio reconoce el cambio por el CamaraId que manda la API y, antes de
/// arrancar la cámara con el código nuevo, mueve acá sus lotes con "camara" = código nuevo.
/// </para>
/// No duplica: la ingesta es idempotente por cámara + minuto + carril y por identificador de parada (los identificadores
/// de parada quedan como estaban: son únicos, no hace falta que lleven el código nuevo).
/// </summary>
public static class PendientesRenombrados
{
    /// <summary>
    /// Mueve de <paramref name="carpetaVieja"/> a <paramref name="carpetaNueva"/> los lote-*.json (también los de
    /// rechazados\, a rechazados\ de la nueva) y minuto-en-curso.json, con "camara" = <paramref name="codigoNuevo"/>.
    /// Sólo los lotes del código viejo (la carpeta de la sección común es compartida con otros archivos). Devuelve cuántos
    /// lotes movió.
    /// </summary>
    public static int Mover(string carpetaVieja, string carpetaNueva, string codigoViejo, string codigoNuevo)
    {
        if (!Directory.Exists(carpetaVieja)
            || string.Equals(Path.GetFullPath(carpetaVieja), Path.GetFullPath(carpetaNueva), StringComparison.OrdinalIgnoreCase))
            return 0;
        var movidos = MoverLotes(carpetaVieja, carpetaNueva, codigoViejo, codigoNuevo);
        var rechazadosViejos = Path.Combine(carpetaVieja, PublicadorApi.CarpetaRechazados);
        if (Directory.Exists(rechazadosViejos))
            movidos += MoverLotes(rechazadosViejos, Path.Combine(carpetaNueva, PublicadorApi.CarpetaRechazados), codigoViejo, codigoNuevo);
        MoverMinutoEnCurso(carpetaVieja, carpetaNueva);
        return movidos;
    }

    private static int MoverLotes(string origen, string destino, string codigoViejo, string codigoNuevo)
    {
        var movidos = 0;
        foreach (var archivo in Directory.GetFiles(origen, "lote-*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            LoteConteo? lote;
            try { lote = JsonSerializer.Deserialize<LoteConteo>(File.ReadAllText(archivo), LoteConteo.Json); }
            catch (JsonException) { continue; }   // ilegible: queda donde está para revisarlo a mano
            if (lote == null || !string.Equals(lote.Camara, codigoViejo, StringComparison.OrdinalIgnoreCase))
                continue;
            lote.Camara = codigoNuevo;
            Directory.CreateDirectory(destino);
            // Mismo nombre (lleva la hora): conserva el orden de envío entre los lotes viejos y los nuevos.
            var nuevo = Path.Combine(destino, Path.GetFileName(archivo));
            File.WriteAllText(nuevo + ".tmp", JsonSerializer.Serialize(lote, LoteConteo.Json));
            File.Move(nuevo + ".tmp", nuevo, overwrite: true);
            File.Delete(archivo);
            movidos++;
        }
        return movidos;
    }

    /// <summary>El minuto que quedó a medias al detener la cámara vieja: la nueva lo completa (o lo manda como quedó).</summary>
    private static void MoverMinutoEnCurso(string origen, string destino)
    {
        var viejo = Path.Combine(origen, PublicadorApi.ArchivoMinutoEnCurso);
        if (!File.Exists(viejo)) return;
        var nuevo = Path.Combine(destino, PublicadorApi.ArchivoMinutoEnCurso);
        Directory.CreateDirectory(destino);
        try
        {
            var minutos = JsonSerializer.Deserialize<List<MinutoLote>>(File.ReadAllText(viejo), LoteConteo.Json) ?? [];
            if (File.Exists(nuevo))
                minutos.AddRange((JsonSerializer.Deserialize<List<MinutoLote>>(File.ReadAllText(nuevo), LoteConteo.Json) ?? [])
                    .Where(n => !minutos.Any(m => m.Minuto == n.Minuto && m.Carril == n.Carril)));
            File.WriteAllText(nuevo + ".tmp", JsonSerializer.Serialize(minutos, LoteConteo.Json));
            File.Move(nuevo + ".tmp", nuevo, overwrite: true);
            File.Delete(viejo);
        }
        catch (JsonException) { }   // ilegible: queda donde está
    }
}
