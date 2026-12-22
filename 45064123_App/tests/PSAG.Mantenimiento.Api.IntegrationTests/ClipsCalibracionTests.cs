using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Infrastructure.Data;
using PSAG.Mantenimiento.Infrastructure.Repositories;
using PSAG.Mantenimiento.Infrastructure.Services;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// Script 47: clip para calibrar. La Web pide → el servicio de conteo ve el pendiente con la conexión → sube el MP4 →
/// la Web lo ve. Sin permiso no se pide; un clip viejo no pisa a uno nuevo; lo que no es MP4 no entra.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class ClipsCalibracionTests : CalidadTestBase
{
    private static readonly string[] SoloAdmin = [RolesSistema.Administrador];
    private DateTimeOffset _ahora = DateTimeOffset.UtcNow;
    private readonly ClipCalibracionService _clips;
    private readonly AlmacenClipsCamaraDisco _almacen;

    /// <summary>Un MP4 mínimo (caja ftyp) para la prueba.</summary>
    private static byte[] Mp4(int tamano = 2048)
    {
        var b = new byte[tamano];
        new byte[] { 0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m' }.CopyTo(b, 0);
        return b;
    }

    public ClipsCalibracionTests()
    {
        _almacen = new AlmacenClipsCamaraDisco(Path.Combine(Carpeta, "clips"));
        _clips = new ClipCalibracionService(new UnitOfWork(Context), _almacen, ZonaPlanta,
            NullLogger<ClipCalibracionService>.Instance, () => _ahora);
    }

    private async Task<int> CamaraConGrabadorAsync()
    {
        var g = await Camaras.CrearGrabadorAsync(new GuardarGrabadorRequest { Codigo = "NVR", Nombre = "NVR", Host = "172.16.9.67", Credencial = "nvr" }, Admin, SoloAdmin);
        var c = await Camaras.CrearAsync(new GuardarCamaraRequest
        {
            Codigo = "T2-CAM08", Nombre = "Cámara 8", LineaId = Tango2.LineaId, GrabadorId = g.Value!.GrabadorId, NumeroCanalGrabador = 8,
            Cuenta = true, Magnitud = "BOLSONES", MetodoDeteccion = "PASOS", ControlaCalidad = false
        }, Admin, SoloAdmin);
        Assert.True(c.IsSuccess, c.ErrorMessage);
        return c.Value!.CamaraId;   // deshabilitada: igual se puede calibrar
    }

    [Fact]
    public async Task Flujo_PedirPendienteSubirYVer()
    {
        var id = await CamaraConGrabadorAsync();
        Assert.Equal("SIN_PEDIDO", (await _clips.ObtenerEstadoAsync(id))!.Estado);

        var pedido = await _clips.PedirAsync(id, new PedirClipRequest { Segundos = 20 }, Admin, SoloAdmin);
        Assert.True(pedido.IsSuccess, pedido.ErrorMessage);
        Assert.Equal(EstadoClipCalibracion.Pedido, pedido.Value!.Estado);

        var pendiente = Assert.Single(await _clips.ObtenerPendientesAsync());
        Assert.Equal("T2-CAM08", pendiente.Codigo);
        Assert.Equal("/Streaming/Channels/801", pendiente.RutaRtsp);
        Assert.Equal("172.16.9.67", pendiente.Grabador!.Host);
        Assert.Equal(20, pendiente.Segundos);
        Assert.True(pendiente.EnVivo);

        var subida = await _clips.RecibirAsync("t2-cam08", pendiente.PedidoId, 2560, 1440, new MemoryStream(Mp4()));
        Assert.True(subida.IsSuccess, subida.ErrorMessage);

        var estado = (await _clips.ObtenerEstadoAsync(id))!;
        Assert.Equal(EstadoClipCalibracion.Listo, estado.Estado);
        Assert.True(estado.TieneClip);
        Assert.Equal(2560, estado.AnchoOriginal);
        Assert.Empty(await _clips.ObtenerPendientesAsync());
        await using var video = await _clips.AbrirAsync(id);
        Assert.Equal(2048, video!.Length);
    }

    [Fact]
    public async Task Grabado_LaRutaEsLaDeLaGrabacion()
    {
        var id = await CamaraConGrabadorAsync();
        var desde = new DateTimeOffset(2026, 11, 30, 22, 44, 0, TimeSpan.FromHours(-3));
        _ahora = desde.AddDays(1);
        Assert.True((await _clips.PedirAsync(id, new PedirClipRequest { Desde = desde, Segundos = 30 }, Admin, SoloAdmin)).IsSuccess);

        var pendiente = Assert.Single(await _clips.ObtenerPendientesAsync());
        Assert.Equal("/Streaming/tracks/801/?starttime=20261130T224400Z&endtime=20261130T224430Z", pendiente.RutaRtsp);
        Assert.False(pendiente.EnVivo);
    }

    [Fact]
    public async Task ClipViejo_NoPisaAlNuevo_YNoMp4NoEntra()
    {
        var id = await CamaraConGrabadorAsync();
        await _clips.PedirAsync(id, new PedirClipRequest(), Admin, SoloAdmin);
        var viejo = Assert.Single(await _clips.ObtenerPendientesAsync()).PedidoId;

        Assert.Contains("no es un MP4", (await _clips.RecibirAsync("T2-CAM08", viejo, null, null, new MemoryStream("<script>x</script>"u8.ToArray()))).ErrorMessage);
        Assert.Contains("pedido", (await _clips.RecibirAsync("T2-CAM08", Guid.NewGuid(), null, null, new MemoryStream(Mp4()))).ErrorMessage);

        // El servicio no respondió: a los 4 min se puede pedir otro, y el del pedido viejo ya no entra.
        _ahora = _ahora.AddMinutes(5);
        Assert.Equal(EstadoClipCalibracion.Error, (await _clips.ObtenerEstadoAsync(id))!.Estado);
        Assert.True((await _clips.PedirAsync(id, new PedirClipRequest(), Admin, SoloAdmin)).IsSuccess);
        Assert.True((await _clips.RecibirAsync("T2-CAM08", viejo, null, null, new MemoryStream(Mp4()))).IsFailure);
    }

    [Fact]
    public async Task ClipNuevo_BorraElArchivoAnterior()
    {
        var id = await CamaraConGrabadorAsync();
        await _clips.PedirAsync(id, new PedirClipRequest(), Admin, SoloAdmin);
        await _clips.RecibirAsync("T2-CAM08", (await _clips.ObtenerPendientesAsync())[0].PedidoId, null, null, new MemoryStream(Mp4()));
        _ahora = _ahora.AddMinutes(1);
        await _clips.PedirAsync(id, new PedirClipRequest(), Admin, SoloAdmin);
        await _clips.RecibirAsync("T2-CAM08", (await _clips.ObtenerPendientesAsync())[0].PedidoId, null, null, new MemoryStream(Mp4(4096)));

        Assert.Single(Directory.GetFiles(_almacen.Carpeta));
        await using var video = await _clips.AbrirAsync(id);
        Assert.Equal(4096, video!.Length);
    }

    [Fact]
    public async Task ClipMuyGrande_SeRechaza()
    {
        var id = await CamaraConGrabadorAsync();
        await _clips.PedirAsync(id, new PedirClipRequest(), Admin, SoloAdmin);
        var r = await _clips.RecibirAsync("T2-CAM08", (await _clips.ObtenerPendientesAsync())[0].PedidoId, null, null,
            new MemoryStream(Mp4(Domain.Services.ClipCalibracionReglas.BytesMaximo + 1)));
        Assert.Contains("supera", r.ErrorMessage);
        Assert.Empty(Directory.Exists(_almacen.Carpeta) ? Directory.GetFiles(_almacen.Carpeta) : []);
    }

    [Fact]
    public async Task Error_DelServicio_SeGuardaLimpio()
    {
        var id = await CamaraConGrabadorAsync();
        await _clips.PedirAsync(id, new PedirClipRequest(), Admin, SoloAdmin);
        var pedido = (await _clips.ObtenerPendientesAsync())[0].PedidoId;
        Assert.True((await _clips.RegistrarErrorAsync("T2-CAM08", new ErrorClipRequest { PedidoId = pedido, Mensaje = "401 rtsp://u:clave@h/x" })).IsSuccess);

        var estado = (await _clips.ObtenerEstadoAsync(id))!;
        Assert.Equal(EstadoClipCalibracion.Error, estado.Estado);
        Assert.DoesNotContain("clave", estado.Error);
    }

    [Fact]
    public async Task EnVivo_StreamSecundario_FotoJpeg_YSoloMientrasSeMira()
    {
        var id = await CamaraConGrabadorAsync();
        Assert.Empty(await _clips.ObtenerVistasEnVivoAsync());

        var primera = await _clips.MirarEnVivoAsync(id);
        Assert.True(primera.IsSuccess, primera.ErrorMessage);
        Assert.Null(primera.Value!.Foto);

        var vista = Assert.Single(await _clips.ObtenerVistasEnVivoAsync());
        Assert.Equal("/Streaming/Channels/802", vista.RutaRtsp);   // el stream liviano
        Assert.Equal("nvr", vista.Grabador!.Credencial);

        Assert.Contains("JPEG", (await _clips.GuardarFotoEnVivoAsync("T2-CAM08", new MemoryStream("<html>"u8.ToArray()))).ErrorMessage);
        Assert.True((await _clips.GuardarFotoEnVivoAsync("t2-cam08", new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 0, 0xFF, 0xD9]))).IsSuccess);
        var conFoto = (await _clips.MirarEnVivoAsync(id)).Value!;
        Assert.Equal(7, conFoto.Foto!.Length);
        // El navegador ya la tiene: no se la manda de nuevo.
        var repetida = (await _clips.MirarEnVivoAsync(id, conFoto.Version)).Value!;
        Assert.Null(repetida.Foto);
        Assert.Equal(conFoto.Version, repetida.Version);
        Assert.True((await _clips.RegistrarErrorEnVivoAsync("T2-CAM08", "No llega imagen de la cámara.")).IsSuccess);
        Assert.Equal("No llega imagen de la cámara.", (await _clips.MirarEnVivoAsync(id)).Value!.Error);

        // Nadie la mira más: se descarta y el servicio deja de recibirla en la lista.
        _ahora = _ahora.AddSeconds(16);
        Assert.Empty(await _clips.ObtenerVistasEnVivoAsync());
        Assert.True((await _clips.GuardarFotoEnVivoAsync("T2-CAM08", new MemoryStream([0xFF, 0xD8, 0xFF, 0xD9]))).IsFailure);
        Assert.Equal("NOT_FOUND", (await _clips.MirarEnVivoAsync(99999)).ErrorCode);
    }

    /// <summary>
    /// T-1218 (prod: T3-CAM28 → T3-CAM29): renombrar la cámara mientras alguien la mira. El servicio recibe el código
    /// NUEVO de la base y postea vivo/{nuevo}: tiene que entrar (antes daba 400 NADIE_MIRA hasta que nadie mirara 15 s).
    /// </summary>
    [Fact]
    public async Task EnVivo_RenombrarMientrasSeMira_SigueRecibiendoFotos()
    {
        var id = await CamaraConGrabadorAsync();
        Assert.True((await _clips.MirarEnVivoAsync(id)).IsSuccess);
        Assert.True((await _clips.GuardarFotoEnVivoAsync("T2-CAM08", new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 0, 0xFF, 0xD9]))).IsSuccess);

        var r = await Camaras.ActualizarAsync(id, new GuardarCamaraRequest
        {
            Codigo = "T2-CAM09", Nombre = "Cámara 8", LineaId = Tango2.LineaId, GrabadorId = (await Context.Camaras.FindAsync(id))!.GrabadorId,
            NumeroCanalGrabador = 8, Cuenta = true, Magnitud = "BOLSONES", MetodoDeteccion = "PASOS", ControlaCalidad = false
        }, Admin, SoloAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Context.ChangeTracker.Clear();

        // La Web sigue consultando cada segundo (la vista nunca expira); el servicio pide la lista y recibe el código nuevo.
        Assert.True((await _clips.MirarEnVivoAsync(id)).IsSuccess);
        var vista = Assert.Single(await _clips.ObtenerVistasEnVivoAsync());
        Assert.Equal("T2-CAM09", vista.Codigo);
        var foto = await _clips.GuardarFotoEnVivoAsync("T2-CAM09", new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 0xFF, 0xD9]));
        Assert.True(foto.IsSuccess, foto.ErrorMessage);
        Assert.Equal(8, (await _clips.MirarEnVivoAsync(id)).Value!.Foto!.Length);
        Assert.True((await _clips.RegistrarErrorEnVivoAsync("T2-CAM09", "No llega imagen de la cámara.")).IsSuccess);
        // Un envío en vuelo con el código viejo tampoco se pierde.
        Assert.True((await _clips.GuardarFotoEnVivoAsync("T2-CAM08", new MemoryStream([0xFF, 0xD8, 0xFF, 0xD9]))).IsSuccess);
    }

    /// <summary>
    /// T-1218, recuperación sin instalar nada (API vieja): cerrar TODAS las pantallas que miran la cámara, esperar más de
    /// 15 s y volver a abrir. La vista vieja (con el código viejo) se descarta y la nueva se arma con el código de la base.
    /// </summary>
    [Fact]
    public async Task EnVivo_Recuperacion_CerrarTodoMasDe15s_YVolverAAbrir_TomaElCodigoNuevo()
    {
        var id = await CamaraConGrabadorAsync();
        Assert.True((await _clips.MirarEnVivoAsync(id)).IsSuccess);
        var camara = await Context.Camaras.FindAsync(id);
        camara!.Codigo = "T2-CAM09";
        await Context.SaveChangesAsync();

        _ahora = _ahora.AddSeconds(VistasEnVivo.SegundosSinMirar + 1);   // nadie mira: la vista vieja expira
        Assert.Empty(await _clips.ObtenerVistasEnVivoAsync());              // el servicio (cada 2 s) ya no la pide
        Assert.True((await _clips.MirarEnVivoAsync(id)).IsSuccess);        // se vuelve a abrir: lee la base
        Assert.True((await _clips.GuardarFotoEnVivoAsync("T2-CAM09", new MemoryStream([0xFF, 0xD8, 0xFF, 0xD9]))).IsSuccess);
    }

    [Fact]
    public async Task SinPermiso_NoPide_YSeguidoTampoco()
    {
        var id = await CamaraConGrabadorAsync();
        Assert.Equal("FORBIDDEN", (await _clips.PedirAsync(id, new PedirClipRequest(), Supervisor, [RolesSistema.Supervisor])).ErrorCode);
        Assert.Equal("NOT_FOUND", (await _clips.PedirAsync(99999, new PedirClipRequest(), Admin, SoloAdmin)).ErrorCode);

        Assert.True((await _clips.PedirAsync(id, new PedirClipRequest(), Admin, SoloAdmin)).IsSuccess);
        Assert.Contains("se está bajando", (await _clips.PedirAsync(id, new PedirClipRequest(), Admin, SoloAdmin)).ErrorMessage);
    }
}

/// <summary>El script 47 deja CAM_ClipsCalibracion como el modelo de EF.</summary>
public class ClipsScriptTests
{
    [Fact]
    public void Script47_TablaDelModelo_YRollback()
    {
        using var conexion = new SqliteConnection("DataSource=:memory:");
        conexion.Open();
        using var context = new MantenimientoDbContext(new DbContextOptionsBuilder<MantenimientoDbContext>().UseSqlite(conexion).Options);
        var script = ScriptSql.Texto("47_clips_calibracion.sql");
        var rollback = ScriptSql.Texto("47_clips_calibracion_rollback.sql");
        var entidad = context.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model.FindEntityType(typeof(ClipCalibracion))!;
        static string N(string s) => new(s.Where(c => !char.IsWhiteSpace(c)).ToArray());

        Assert.Contains($"CREATE TABLE [mnt].[{entidad.GetTableName()}]", script);
        foreach (var p in entidad.GetProperties())
            Assert.Contains($"[{p.GetColumnName()}]", script);
        foreach (var check in entidad.GetCheckConstraints())
            Assert.Contains(N($"CONSTRAINT [{check.Name}] CHECK ({check.Sql})"), N(script));
        foreach (var fk in entidad.GetForeignKeys())
            Assert.Contains(fk.GetConstraintName()!, script);
        Assert.Contains("DROP TABLE [mnt].[CAM_ClipsCalibracion]", rollback);
    }
}
