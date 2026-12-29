using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Infrastructure.Data;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1253: el tipo de falla es obligatorio al declarar. Los tests que declaran sin importarles la clasificación piden
/// acá un tipo de falla de prueba (se crea la primera vez).
/// </summary>
internal static class TiposFallaDePrueba
{
    public const string Codigo = "TF-PRUEBA";

    public static int TipoFallaDePrueba(this MantenimientoDbContext context)
    {
        var existente = context.TiposFalla.Local.FirstOrDefault(t => t.Codigo == Codigo)
                        ?? context.TiposFalla.FirstOrDefault(t => t.Codigo == Codigo);
        if (existente != null)
            return existente.TipoFallaId;

        var nuevo = new TipoFalla { Codigo = Codigo, Nombre = "Falla de prueba", CreadoPorUsuarioId = "SISTEMA", ModificadoPorUsuarioId = "SISTEMA" };
        context.TiposFalla.Add(nuevo);
        context.SaveChanges();
        return nuevo.TipoFallaId;
    }
}
