using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Infrastructure.Data;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1217, script 49: agrega PRD_ParametrosLineaProducto.SegundosMinimosEntreMangas (DECIMAL(4,2) NULL) con su CHECK (el
/// mismo del modelo de EF), sin cargar valores; es idempotente y el rollback saca sólo eso sin borrar parámetros.
/// El de SQL Server corre los scripts de verdad; el otro compara el texto con el modelo (en los dos motores).
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class Script49MinimoEntreMangasTests
{
    private const string Script = "49_t1217_minimo_entre_mangas.sql";
    private const string Rollback = "49_t1217_minimo_entre_mangas_rollback.sql";

    [Fact]
    public void Script49_TieneLaColumnaYElCheckDelModelo_YElRollbackLosSaca()
    {
        using var conexion = new SqliteConnection("DataSource=:memory:");
        conexion.Open();
        using var context = new MantenimientoDbContext(new DbContextOptionsBuilder<MantenimientoDbContext>().UseSqlite(conexion).Options);
        var script = ScriptSql.Texto(Script);
        var rollback = ScriptSql.Texto(Rollback);
        var entidad = context.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model.FindEntityType(typeof(ParametroLineaProducto))!;
        static string N(string s) => new(s.Where(c => !char.IsWhiteSpace(c)).ToArray());

        var propiedad = entidad.FindProperty(nameof(ParametroLineaProducto.SegundosMinimosEntreMangas))!;
        Assert.True(propiedad.IsNullable);
        Assert.Equal((4, 2), (propiedad.GetPrecision(), propiedad.GetScale()));
        Assert.Contains("ADD [SegundosMinimosEntreMangas] DECIMAL(4,2) NULL", script);
        Assert.Contains("DROP COLUMN [SegundosMinimosEntreMangas]", rollback);

        var check = entidad.GetCheckConstraints().Single(c => c.Name == "CK_PRD_ParametrosLineaProducto_MinimoEntreMangas");
        Assert.Contains(N($"CONSTRAINT [{check.Name}] CHECK ({check.Sql})"), N(script));
        Assert.Contains($"DROP CONSTRAINT [{check.Name}]", rollback);

        // No carga valores por línea + producto (quedan "a definir") ni borra nada.
        Assert.DoesNotContain("UPDATE", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("INSERT", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE", rollback, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP TABLE", rollback);
    }

    [Fact]
    public void Script49_EnSqlServer_EsIdempotente_ElCheckValida_YElRollbackNoBorraParametros()
    {
        if (!BaseDePrueba.EsSqlServer)
            return;

        using var b = BaseDePrueba.Crear();
        var db = b.Context.Database;
        var linea = new Linea { Codigo = "S49", Nombre = "Línea script 49", CreadoPorUsuarioId = "test", ModificadoPorUsuarioId = "test" };
        var producto = new ProductoMaestro { Codigo = "S49-P", Nombre = "Producto script 49", CreadoPorUsuarioId = "test", ModificadoPorUsuarioId = "test" };
        b.Context.AddRange(linea, producto);
        b.Context.SaveChanges();
        b.Context.Add(new ParametroLineaProducto { LineaId = linea.LineaId, ProductoMaestroId = producto.ProductoMaestroId, VigenteDesde = new DateOnly(2026, 12, 1) });
        b.Context.SaveChanges();
        try
        {
            // Ya está aplicado (lo corrió el armado): otra vez no cambia nada.
            EsquemaSqlServer.CorrerScript(Script);
            EsquemaSqlServer.CorrerScript(Script);
            Assert.True(Existe(db));
            Assert.Null(Escalar(db, Fila("SegundosMinimosEntreMangas")));   // sin valores cargados

            // El CHECK: vacío, 0, 1,1, 9,5 y 60 sí; 0,05 y 61 no.
            foreach (var ok in new[] { "NULL", "0", "1.1", "9.5", "60" })
                db.ExecuteSqlRaw(Actualizar(ok));
            Assert.Throws<SqlException>(() => db.ExecuteSqlRaw(Actualizar("0.05")));
            Assert.Throws<SqlException>(() => db.ExecuteSqlRaw(Actualizar("61")));
            db.ExecuteSqlRaw(Actualizar("1.1"));

            // Rollback (dos veces): se va la columna y el parámetro sigue.
            EsquemaSqlServer.CorrerScript(Rollback);
            EsquemaSqlServer.CorrerScript(Rollback);
            Assert.False(Existe(db));
            Assert.Equal("480", Escalar(db, Fila("MinutosTurnoReferencia")));

            // Y de nuevo el 49: la columna vuelve vacía.
            EsquemaSqlServer.CorrerScript(Script);
            Assert.True(Existe(db));
            Assert.Null(Escalar(db, Fila("SegundosMinimosEntreMangas")));
        }
        finally
        {
            EsquemaSqlServer.CorrerScript(Script);
        }
    }

    private static string Fila(string columna) =>
        $"SELECT CAST(p.{columna} AS NVARCHAR(20)) FROM mnt.PRD_ParametrosLineaProducto p JOIN mnt.ABM_Lineas l ON l.LineaId = p.LineaId WHERE l.Codigo = N'S49'";

    private static string Actualizar(string valor) =>
        $"UPDATE p SET SegundosMinimosEntreMangas = {valor} FROM mnt.PRD_ParametrosLineaProducto p JOIN mnt.ABM_Lineas l ON l.LineaId = p.LineaId WHERE l.Codigo = N'S49'";

    private static bool Existe(DatabaseFacade db) =>
        Escalar(db, "SELECT CASE WHEN COL_LENGTH(N'mnt.PRD_ParametrosLineaProducto', N'SegundosMinimosEntreMangas') IS NULL THEN N'no' ELSE N'si' END") == "si";

    private static string? Escalar(DatabaseFacade db, string sql)
    {
        var conexion = db.GetDbConnection();
        var abierta = conexion.State == System.Data.ConnectionState.Open;
        if (!abierta) conexion.Open();
        try
        {
            using var cmd = conexion.CreateCommand();
            cmd.CommandText = sql;
            var valor = cmd.ExecuteScalar();
            return valor is null or DBNull ? null : valor.ToString();
        }
        finally
        {
            if (!abierta) conexion.Close();
        }
    }
}
