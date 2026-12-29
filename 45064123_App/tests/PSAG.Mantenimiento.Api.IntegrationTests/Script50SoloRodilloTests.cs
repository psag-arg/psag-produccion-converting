using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Infrastructure.Data;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1253, script 50: agrega ABM_Lineas.DetencionSoloRodilloDesde y CAM_Paradas.NoCuentaSoloRodillo (NULL, sin tocar datos), es
/// idempotente y el rollback saca sólo eso sin borrar filas. El de SQL Server corre los scripts; el otro compara texto y modelo.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class Script50SoloRodilloTests
{
    private const string Script = "50_t1253_detencion_solo_rodillo.sql";
    private const string Rollback = "50_t1253_detencion_solo_rodillo_rollback.sql";

    [Fact]
    public void Script50_TieneLasColumnasDelModelo_YElRollbackLasSaca_SinTocarDatos()
    {
        using var conexion = new SqliteConnection("DataSource=:memory:");
        conexion.Open();
        using var context = new MantenimientoDbContext(new DbContextOptionsBuilder<MantenimientoDbContext>().UseSqlite(conexion).Options);
        var modelo = context.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model;
        var script = ScriptSql.Texto(Script);
        var rollback = ScriptSql.Texto(Rollback);

        Assert.True(modelo.FindEntityType(typeof(Linea))!.FindProperty(nameof(Linea.DetencionSoloRodilloDesde))!.IsNullable);
        Assert.True(modelo.FindEntityType(typeof(ParadaCamara))!.FindProperty(nameof(ParadaCamara.NoCuentaSoloRodillo))!.IsNullable);
        Assert.Contains("ADD [DetencionSoloRodilloDesde] DATETIMEOFFSET NULL", script);
        Assert.Contains("ADD [NoCuentaSoloRodillo] BIT NULL", script);
        Assert.Contains("DROP COLUMN [DetencionSoloRodilloDesde]", rollback);
        Assert.Contains("DROP COLUMN [NoCuentaSoloRodillo]", rollback);
        foreach (var texto in new[] { script, rollback })
        {
            Assert.DoesNotContain("UPDATE ", texto, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DELETE", texto, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("INSERT", texto, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DROP TABLE", texto, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Script50_EnSqlServer_EsIdempotente_YElRollbackNoBorraFilas()
    {
        if (!BaseDePrueba.EsSqlServer)
            return;

        using var b = BaseDePrueba.Crear();
        var db = b.Context.Database;
        db.ExecuteSqlRaw("""
            INSERT INTO mnt.ABM_Lineas (Codigo, Nombre, Orden, Activo, CreadoPorUsuarioId, ModificadoPorUsuarioId)
            VALUES (N'T50', N'Linea script 50', 50, 1, N'test', N'test');
            """);
        try
        {
            EsquemaSqlServer.CorrerScript(Script);   // ya aplicado por el armado: otra vez no cambia nada
            EsquemaSqlServer.CorrerScript(Script);
            Assert.True(Existe(db, "ABM_Lineas", "DetencionSoloRodilloDesde"));
            Assert.True(Existe(db, "CAM_Paradas", "NoCuentaSoloRodillo"));
            Assert.Equal("1", Escalar(db, "SELECT CAST(COUNT(*) AS NVARCHAR(10)) FROM mnt.ABM_Lineas WHERE Codigo = N'T50' AND DetencionSoloRodilloDesde IS NULL"));
            db.ExecuteSqlRaw("UPDATE mnt.ABM_Lineas SET DetencionSoloRodilloDesde = SYSDATETIMEOFFSET() WHERE Codigo = N'T50'");

            EsquemaSqlServer.CorrerScript(Rollback);
            EsquemaSqlServer.CorrerScript(Rollback);
            Assert.False(Existe(db, "ABM_Lineas", "DetencionSoloRodilloDesde"));
            Assert.False(Existe(db, "CAM_Paradas", "NoCuentaSoloRodillo"));
            Assert.Equal("1", Escalar(db, "SELECT CAST(COUNT(*) AS NVARCHAR(10)) FROM mnt.ABM_Lineas WHERE Codigo = N'T50'"));

            EsquemaSqlServer.CorrerScript(Script);
            Assert.True(Existe(db, "ABM_Lineas", "DetencionSoloRodilloDesde"));
            Assert.Equal("1", Escalar(db, "SELECT CAST(COUNT(*) AS NVARCHAR(10)) FROM mnt.ABM_Lineas WHERE Codigo = N'T50' AND DetencionSoloRodilloDesde IS NULL"));
        }
        finally
        {
            EsquemaSqlServer.CorrerScript(Script);
            db.ExecuteSqlRaw("DELETE FROM mnt.ABM_Lineas WHERE Codigo = N'T50'");
        }
    }

    private static bool Existe(DatabaseFacade db, string tabla, string columna) =>
        Escalar(db, $"SELECT CASE WHEN COL_LENGTH(N'mnt.{tabla}', N'{columna}') IS NULL THEN N'no' ELSE N'si' END") == "si";

    private static string? Escalar(DatabaseFacade db, string sql)
    {
        var conexion = db.GetDbConnection();
        var abierta = conexion.State == System.Data.ConnectionState.Open;
        if (!abierta) conexion.Open();
        try
        {
            using var cmd = conexion.CreateCommand();
            cmd.CommandText = sql;
            return cmd.ExecuteScalar()?.ToString();
        }
        finally
        {
            if (!abierta) conexion.Close();
        }
    }
}
