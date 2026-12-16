using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Exceptions;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Infrastructure.Data;

/// <summary>
/// T-1118: código de los catálogos (<see cref="ICatalogoConCodigo"/>) al guardar, para todos los caminos de alta y edición.
/// <list type="bullet">
/// <item>Alta sin código (vacío o espacios): se genera desde el nombre con <see cref="GeneradorCodigoCatalogo"/>, mirando los
/// códigos que ya hay en la tabla (sin distinguir mayúsculas, como la collation de producción).</item>
/// <item>Edición con el código vacío: se conserva el que tenía (aunque sea vacío: los datos viejos no se tocan).</item>
/// <item>Código que viene: se recorta (las mayúsculas las pone cada catálogo, como antes); si otro registro ya lo usa,
/// <see cref="CodigoDuplicadoException"/> (409 en la API), antes de ir a la base y también si la base lo rechaza.</item>
/// <item>Concurrencia: si dos altas simultáneas eligen el mismo código, la base rechaza la segunda por el UNIQUE
/// (SQL Server 2627/2601, SQLite 19): se vuelve a elegir (el rechazado queda ocupado) y se reintenta, hasta
/// <see cref="MaximoIntentos"/> veces. Cada intento es un SaveChanges: con una transacción abierta EF usa un savepoint.</item>
/// </list>
/// </summary>
internal static class CodigosCatalogoAlGuardar
{
    public const int MaximoIntentos = 5;
    private const string PropiedadCodigo = nameof(ICatalogoConCodigo.Codigo);

    // 'UQ_Lineas_Codigo', 'UQ_Equipos_Linea_Codigo', 'IX_TiposDefectoCalidad_Codigo', 'UX_CAM_Camaras_Codigo' (no CodigoSku).
    private static readonly Regex IndiceCodigoSqlServer = new(@"'[^']*_Codigo'", RegexOptions.CultureInvariant);
    // UNIQUE constraint failed: ABM_Lineas.Codigo (o "ABM_Equipos.LineaId, ABM_Equipos.Codigo").
    private static readonly Regex IndiceCodigoSqlite = new(@"\.Codigo\b", RegexOptions.CultureInvariant);

    private static readonly MethodInfo CodigosDeTablaMetodo =
        typeof(CodigosCatalogoAlGuardar).GetMethod(nameof(CodigosDeTablaAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private sealed class Generado(EntityEntry entry, string baseCodigo, int largo)
    {
        public EntityEntry Entry { get; } = entry;
        public ICatalogoConCodigo Entidad => (ICatalogoConCodigo)Entry.Entity;
        public string Base { get; } = baseCodigo;
        public int Largo { get; } = largo;
        public HashSet<string> Rechazados { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Prepara los códigos de los catálogos pendientes y guarda con <paramref name="guardar"/> (el SaveChanges de EF),
    /// reintentando si la base rechaza un código generado por duplicado.
    /// </summary>
    public static async Task<int> GuardarAsync(DbContext context, Func<Task<int>> guardar, CancellationToken ct)
    {
        var catalogos = context.ChangeTracker.Entries()
            .Where(e => e.Entity is ICatalogoConCodigo && e.State is EntityState.Added or EntityState.Modified)
            .ToList();
        if (catalogos.Count == 0)
            return await guardar();

        var generados = new List<Generado>();
        foreach (var entry in catalogos)
        {
            var entidad = (ICatalogoConCodigo)entry.Entity;
            var codigo = (entidad.Codigo ?? string.Empty).Trim();
            var original = entry.State == EntityState.Modified ? Original(entry) : null;

            if (codigo.Length == 0 && entry.State == EntityState.Modified)
            {
                // Edición sin código: se conserva el que tenía. Un registro viejo que ya estaba vacío (TANGO 2 en producción)
                // queda como está: no se tocan datos existentes, la corrección es aparte.
                entidad.Codigo = original ?? string.Empty;
                continue;
            }

            if (codigo.Length == 0)
            {
                var largo = Largo(entry);
                var baseCodigo = GeneradorCodigoCatalogo.Base(entidad.Nombre, largo, Atributo(entry).SinEspacios);
                if (baseCodigo.Length == 0)
                    throw new DomainException("VALIDATION", "Completá el nombre: el código se arma a partir de él.");
                generados.Add(new Generado(entry, baseCodigo, largo));
                continue;
            }

            // Los validadores de FluentValidation no corren en los controllers: el largo se controla acá (si no, SQL Server
            // rechaza el INSERT por truncado y la API devuelve 500).
            if (codigo.Length > Largo(entry))
                throw new DomainException("VALIDATION", $"El código no puede tener más de {Largo(entry)} caracteres.");

            entidad.Codigo = codigo;
            var cambio = entry.State == EntityState.Added || !string.Equals(codigo, original?.Trim(), StringComparison.OrdinalIgnoreCase);
            if (cambio && (await OcupadosAsync(context, entry, catalogos, soloElAlcance: true, ct)).Contains(codigo))
                throw new CodigoDuplicadoException(Atributo(entry).Descripcion, codigo);
        }

        for (var intento = 1; ; intento++)
        {
            foreach (var g in generados)
            {
                var ocupados = await OcupadosAsync(context, g.Entry, catalogos, soloElAlcance: false, ct);
                ocupados.UnionWith(g.Rechazados);
                g.Entidad.Codigo = GeneradorCodigoCatalogo.Elegir(g.Base, g.Largo, ocupados);
            }

            try
            {
                return await guardar();
            }
            catch (DbUpdateException ex) when (EsDuplicadoDeCodigo(ex))
            {
                var culpables = ex.Entries.Where(e => e.Entity is ICatalogoConCodigo).ToList();
                var generadosCulpables = generados
                    .Where(g => culpables.Count == 0 || culpables.Any(c => ReferenceEquals(c.Entity, g.Entry.Entity)))
                    .ToList();

                if (generadosCulpables.Count == 0 || intento >= MaximoIntentos)
                {
                    var entry = culpables.FirstOrDefault() ?? generados.FirstOrDefault()?.Entry;
                    if (entry == null)
                        throw;
                    throw new CodigoDuplicadoException(Atributo(entry).Descripcion, ((ICatalogoConCodigo)entry.Entity).Codigo, ex);
                }

                foreach (var g in generadosCulpables)
                    g.Rechazados.Add(g.Entidad.Codigo);
            }
        }
    }

    /// <summary>Violación de un índice único sobre Codigo (no de otro: el nombre duplicado sigue como antes).</summary>
    internal static bool EsDuplicadoDeCodigo(DbUpdateException ex) => ex.InnerException switch
    {
        SqlException sql => sql.Number is 2627 or 2601 && IndiceCodigoSqlServer.IsMatch(sql.Message),
        SqliteException sqlite => sqlite.SqliteErrorCode == 19 && sqlite.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase)
                                  && IndiceCodigoSqlite.IsMatch(sqlite.Message),
        _ => false
    };

    /// <summary>
    /// Códigos que ya usan los demás registros del catálogo: los de la base (menos el valor guardado del propio registro,
    /// que se reemplaza) y los de los otros pendientes del mismo tipo en este guardado.
    /// <para><paramref name="soloElAlcance"/>: un código escrito a mano choca sólo dentro del alcance del UNIQUE (Equipos:
    /// LineaId + Codigo, como UQ_Equipos_Linea_Codigo en producción; "REB-1" puede estar en dos líneas). Los generados miran
    /// toda la tabla, así no se repiten entre líneas.</para>
    /// </summary>
    private static async Task<HashSet<string>> OcupadosAsync(DbContext context, EntityEntry entry, List<EntityEntry> pendientes,
        bool soloElAlcance, CancellationToken ct)
    {
        var tipo = entry.Metadata.ClrType;
        var alcance = soloElAlcance ? Alcance(entry) : [];
        var enBase = await (Task<List<string>>)CodigosDeTablaMetodo.MakeGenericMethod(tipo).Invoke(null, [context, alcance, ct])!;

        if (entry.State == EntityState.Modified && Original(entry) is { } propio)
        {
            var i = enBase.FindIndex(c => string.Equals(c?.Trim(), propio.Trim(), StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
                enBase.RemoveAt(i);
        }

        var ocupados = new HashSet<string>(enBase.Where(c => c != null).Select(c => c.Trim()), StringComparer.OrdinalIgnoreCase);
        foreach (var otro in pendientes.Where(p => p != entry && p.Metadata.ClrType == tipo && MismoAlcance(p, alcance)))
        {
            var codigo = ((ICatalogoConCodigo)otro.Entity).Codigo?.Trim();
            if (!string.IsNullOrEmpty(codigo))
                ocupados.Add(codigo);
        }
        return ocupados;
    }

    private static Task<List<string>> CodigosDeTablaAsync<T>(DbContext context, IReadOnlyList<(string Propiedad, object? Valor)> alcance,
        CancellationToken ct) where T : class
    {
        IQueryable<T> consulta = context.Set<T>().AsNoTracking();
        foreach (var (propiedad, valor) in alcance)
        {
            var e = Expression.Parameter(typeof(T), "e");
            var miembro = Expression.Property(e, propiedad);
            var filtro = Expression.Lambda<Func<T, bool>>(Expression.Equal(miembro, Expression.Constant(valor, miembro.Type)), e);
            consulta = consulta.Where(filtro);
        }
        return consulta.Select(e => EF.Property<string>(e, PropiedadCodigo)).ToListAsync(ct);
    }

    /// <summary>Las otras columnas del índice único que incluye Codigo, con el valor que tiene el registro que se guarda.</summary>
    private static IReadOnlyList<(string Propiedad, object? Valor)> Alcance(EntityEntry entry)
    {
        var indice = entry.Metadata.GetIndexes()
            .FirstOrDefault(i => i.IsUnique && i.Properties.Any(p => p.Name == PropiedadCodigo));
        return indice == null
            ? []
            : indice.Properties.Where(p => p.Name != PropiedadCodigo).Select(p => (p.Name, entry.Property(p.Name).CurrentValue)).ToList();
    }

    private static bool MismoAlcance(EntityEntry otro, IReadOnlyList<(string Propiedad, object? Valor)> alcance) =>
        alcance.All(a => Equals(otro.Property(a.Propiedad).CurrentValue, a.Valor));

    private static string? Original(EntityEntry entry) => entry.OriginalValues[PropiedadCodigo] as string;

    private static int Largo(EntityEntry entry) =>
        entry.Metadata.FindProperty(PropiedadCodigo)?.GetMaxLength()
        ?? throw new InvalidOperationException($"{entry.Metadata.ClrType.Name}.Codigo no tiene largo en la configuración de EF.");

    private static CodigoCatalogoAttribute Atributo(EntityEntry entry) =>
        entry.Metadata.ClrType.GetCustomAttribute<CodigoCatalogoAttribute>() ?? new CodigoCatalogoAttribute("un registro");
}
