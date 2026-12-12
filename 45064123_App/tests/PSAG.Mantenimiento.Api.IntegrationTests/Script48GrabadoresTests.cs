using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Infrastructure.Data;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1150, script 48: agrega a CAM_Grabadores Tipo, Usuario, ClaveCifrada y PlantillaRutaRtsp con sus CHECK (los mismos
/// del modelo de EF), deja Credencial opcional, es idempotente, y el rollback saca sólo lo nuevo sin borrar grabadores.
/// El de SQL Server corre los scripts de verdad; el otro compara el texto con el modelo (en los dos motores).
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class Script48GrabadoresTests
{
    private static readonly string[] Nuevas = ["Tipo", "Usuario", "ClaveCifrada", "PlantillaRutaRtsp"];

    [Fact]
    public void Script48_TieneLasColumnasYLosCheckDelModelo_YElRollbackLosSaca()
    {
        using var conexion = new SqliteConnection("DataSource=:memory:");
        conexion.Open();
        using var context = new MantenimientoDbContext(new DbContextOptionsBuilder<MantenimientoDbContext>().UseSqlite(conexion).Options);
        var script = ScriptSql.Texto("48_t1150_grabadores_credenciales.sql");
        var rollback = ScriptSql.Texto("48_t1150_grabadores_credenciales_rollback.sql");
        var entidad = context.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model.FindEntityType(typeof(Grabador))!;
        static string N(string s) => new(s.Where(c => !char.IsWhiteSpace(c)).ToArray());

        foreach (var columna in Nuevas)
        {
            Assert.NotNull(entidad.FindProperty(columna));
            Assert.Contains($"ADD [{columna}]", script);
            Assert.Contains($"DROP COLUMN [{columna}]", rollback);
        }
        foreach (var check in entidad.GetCheckConstraints().Where(c => c.Name != "CK_CAM_Grabadores_Puerto"))
        {
            Assert.Contains(N($"CONSTRAINT [{check.Name}] CHECK ({check.Sql})"), N(script));
            Assert.Contains($"DROP CONSTRAINT [{check.Name}]", rollback);
        }
        Assert.Contains("ALTER COLUMN [Credencial] NVARCHAR(40) NULL", script);
        Assert.Contains("ALTER COLUMN [Credencial] NVARCHAR(40) NOT NULL", rollback);
        Assert.DoesNotContain("DROP TABLE", rollback);
        Assert.DoesNotContain("DELETE", rollback, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Script48_EnSqlServer_EsIdempotente_YElRollbackNoBorraGrabadores()
    {
        if (!BaseDePrueba.EsSqlServer)
            return;

        using var b = BaseDePrueba.Crear();
        var db = b.Context.Database;
        db.ExecuteSqlRaw("""
            INSERT INTO mnt.CAM_Grabadores (Codigo, Nombre, Host, PuertoRtsp, Credencial, CreadoPorUsuarioId, ModificadoPorUsuarioId)
            VALUES (N'NVR-46', N'Del 46', N'172.16.9.67', 554, N'nvr', N'test', N'test');
            INSERT INTO mnt.CAM_Grabadores (Codigo, Nombre, Tipo, Host, PuertoRtsp, Usuario, ClaveCifrada, PlantillaRutaRtsp, CreadoPorUsuarioId, ModificadoPorUsuarioId)
            VALUES (N'DVR-48', N'Del 48', N'DVR', N'172.16.9.68', 554, N'usuario_prueba', N'texto-cifrado-ficticio', N'/cam/realmonitor', N'test', N'test');
            """);
        try
        {
            // Ya está aplicado (lo corrió el armado): otra vez no cambia nada.
            EsquemaSqlServer.CorrerScript("48_t1150_grabadores_credenciales.sql");
            EsquemaSqlServer.CorrerScript("48_t1150_grabadores_credenciales.sql");
            Assert.All(Nuevas, c => Assert.True(Existe(db, c), c));
            Assert.True(Nula(db, "Credencial"));
            Assert.Equal("NVR", Escalar(db, "SELECT Tipo FROM mnt.CAM_Grabadores WHERE Codigo = N'NVR-46'"));

            // Los CHECK: usuario sin clave, nada de credenciales, plantilla en un NVR, tipo desconocido.
            Assert.Throws<SqlException>(() => db.ExecuteSqlRaw("UPDATE mnt.CAM_Grabadores SET ClaveCifrada = NULL WHERE Codigo = N'DVR-48'"));
            Assert.Throws<SqlException>(() => db.ExecuteSqlRaw("UPDATE mnt.CAM_Grabadores SET Credencial = NULL WHERE Codigo = N'NVR-46'"));
            Assert.Throws<SqlException>(() => db.ExecuteSqlRaw("UPDATE mnt.CAM_Grabadores SET Tipo = N'NVR' WHERE Codigo = N'DVR-48'"));
            Assert.Throws<SqlException>(() => db.ExecuteSqlRaw("UPDATE mnt.CAM_Grabadores SET Tipo = N'IP' WHERE Codigo = N'NVR-46'"));

            // Rollback (dos veces): se van las columnas nuevas, Credencial vuelve a NOT NULL y los grabadores siguen.
            EsquemaSqlServer.CorrerScript("48_t1150_grabadores_credenciales_rollback.sql");
            EsquemaSqlServer.CorrerScript("48_t1150_grabadores_credenciales_rollback.sql");
            Assert.All(Nuevas, c => Assert.False(Existe(db, c), c));
            Assert.False(Nula(db, "Credencial"));
            Assert.Equal("2", Escalar(db, "SELECT CAST(COUNT(*) AS NVARCHAR(10)) FROM mnt.CAM_Grabadores"));
            Assert.Equal("nvr", Escalar(db, "SELECT Credencial FROM mnt.CAM_Grabadores WHERE Codigo = N'DVR-48'"));
            Assert.Equal("172.16.9.68", Escalar(db, "SELECT Host FROM mnt.CAM_Grabadores WHERE Codigo = N'DVR-48'"));

            // Y de nuevo el 48: los de antes quedan NVR, con su archivo.
            EsquemaSqlServer.CorrerScript("48_t1150_grabadores_credenciales.sql");
            Assert.All(Nuevas, c => Assert.True(Existe(db, c), c));
            Assert.Equal("NVR", Escalar(db, "SELECT Tipo FROM mnt.CAM_Grabadores WHERE Codigo = N'DVR-48'"));
        }
        finally
        {
            EsquemaSqlServer.CorrerScript("48_t1150_grabadores_credenciales.sql");
        }
    }

    private static bool Existe(DatabaseFacade db, string columna) =>
        Escalar(db, $"SELECT CASE WHEN COL_LENGTH(N'mnt.CAM_Grabadores', N'{columna}') IS NULL THEN N'no' ELSE N'si' END") == "si";

    private static bool Nula(DatabaseFacade db, string columna) =>
        Escalar(db, $"SELECT CASE is_nullable WHEN 1 THEN N'si' ELSE N'no' END FROM sys.columns WHERE object_id = OBJECT_ID(N'mnt.CAM_Grabadores') AND name = N'{columna}'") == "si";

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
