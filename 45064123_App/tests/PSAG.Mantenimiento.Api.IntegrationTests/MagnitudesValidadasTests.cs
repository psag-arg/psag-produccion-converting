using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.Application.Services.Implementations;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Infrastructure.Repositories;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1143 (punto 3): una cámara sólo puede ser la producción oficial si su combinación de método y magnitud está
/// validada (por defecto PASOS:MANGAS y CARRILES:ROLLOS; se agregan en Camaras:CombinacionesValidadas). Una cámara que
/// ya era oficial con otra combinación (dato existente) no se rompe: se puede seguir guardando y avisa. La configuración
/// que pide el servicio de conteo no cambia. SQLite y SQL Server.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public class MagnitudesValidadasTests : CalidadTestBase
{
    private static readonly string[] RolesAdmin = [RolesSistema.Administrador];

    private GuardarCamaraRequest Pasos(string codigo, string magnitud, bool oficial = true) => new()
    {
        Codigo = codigo, Nombre = codigo, LineaId = Tango2.LineaId, Cuenta = true, Magnitud = magnitud,
        MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1, CuentaProduccionOficial = oficial, Habilitada = true
    };

    private CamaraService ConCombinaciones(params string[] combinaciones) =>
        new(new UnitOfWork(Context), ZonaPlanta, NullLogger<CamaraService>.Instance, () => DateTimeOffset.UtcNow,
            opciones: new CamarasOpciones { CombinacionesValidadas = [.. combinaciones] });

    [Theory]
    [InlineData(MagnitudProduccion.Pallets)]
    [InlineData(MagnitudProduccion.Paquetes)]
    [InlineData(MagnitudProduccion.Bolsones)]
    public async Task Oficial_ConMagnitudNoValidadaPorPasos_SeRechaza(string magnitud)
    {
        var r = await Camaras.CrearAsync(Pasos("TEST-CAM-NV", magnitud), Admin, RolesAdmin);

        Assert.True(r.IsFailure);
        Assert.Equal("VALIDATION", r.ErrorCode);
        Assert.StartsWith($"La cámara cuenta {magnitud} con el método de mangas (PASOS): esa combinación no está validada", r.ErrorMessage);
        Assert.False(await Context.Camaras.AnyAsync(c => c.Codigo == "TEST-CAM-NV"));
    }

    [Fact]
    public async Task Oficial_MangasPorPasosYRollosPorCarriles_SeGuardan()
    {
        var mangas = await Camaras.CrearAsync(Pasos("TEST-CAM-10", MagnitudProduccion.Mangas), Admin, RolesAdmin);
        Assert.True(mangas.IsSuccess, mangas.ErrorMessage);
        Assert.True(mangas.Value!.CuentaProduccionOficial);
        Assert.Null(mangas.Value.AvisoMagnitud);

        var rollos = RequestDe(CamTango);   // ROLLOS por CARRILES
        rollos.CuentaProduccionOficial = true;
        var r = await Camaras.ActualizarAsync(CamTango.CamaraId, rollos, Admin, RolesAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.Null(r.Value!.AvisoMagnitud);
    }

    [Fact]
    public async Task NoOficial_ConMagnitudNoValidada_SeGuarda_YAvisa()
    {
        var r = await Camaras.CrearAsync(Pasos("TEST-CAM-07", MagnitudProduccion.Paquetes, oficial: false), Admin, RolesAdmin);

        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.StartsWith("Con este método, paquetes se cuenta con el algoritmo de mangas", r.Value!.AvisoMagnitud);
    }

    [Fact]
    public async Task ConBolsonesEnLaConfiguracion_SePuedeMarcarOficial()
    {
        var servicio = ConCombinaciones("PASOS:BOLSONES");

        var r = await servicio.CrearAsync(Pasos("TEST-CAM-08", MagnitudProduccion.Bolsones), Admin, RolesAdmin);

        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.Null(r.Value!.AvisoMagnitud);
        // Pallets sigue sin validar.
        Assert.True((await servicio.CrearAsync(Pasos("TEST-CAM-PAL", MagnitudProduccion.Pallets), Admin, RolesAdmin)).IsFailure);
    }

    [Fact]
    public async Task CamaraYaOficialSinValidar_NoSeRompe_AvisaYElServicioLaSigueRecibiendo()
    {
        // Como T2-CAM08 en producción: BOLSONES por PASOS y producción oficial (dato de antes de esta regla).
        var cam08 = NuevaCamara(Tango2.LineaId, "TEST-CAM-08", "Bolsones", MagnitudProduccion.Bolsones);
        cam08.CuentaProduccionOficial = true;
        Context.Add(cam08);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var listada = await Camaras.ObtenerPorIdAsync(cam08.CamaraId);
        Assert.Contains("ya era la producción oficial", listada!.AvisoMagnitud);

        // Editarla sin cambiar qué cuenta ni el método: se guarda (sigue oficial) y avisa.
        var edicion = RequestDe(cam08);
        edicion.Nombre = "Bolsones (embolsadora)";
        var r = await Camaras.ActualizarAsync(cam08.CamaraId, edicion, Admin, RolesAdmin);
        Assert.True(r.IsSuccess, r.ErrorMessage);
        Assert.True(r.Value!.CuentaProduccionOficial);
        Assert.Contains("ya era la producción oficial", r.Value.AvisoMagnitud);

        // La configuración del servicio de conteo no cambia: la sigue mandando, con su magnitud y método.
        var config = Assert.Single(await Camaras.ObtenerConfiguracionAsync(), c => c.Codigo == "TEST-CAM-08");
        Assert.Equal((MagnitudProduccion.Bolsones, MetodoDeteccionCamara.Pasos), (config.Magnitud, config.MetodoDeteccion));

        // Cambiarle la magnitud manteniéndola oficial: no.
        edicion.Magnitud = MagnitudProduccion.Pallets;
        Assert.True((await Camaras.ActualizarAsync(cam08.CamaraId, edicion, Admin, RolesAdmin)).IsFailure);

        // Sacarle el tilde: sí. Y después no se le puede volver a poner sin validarla.
        edicion.Magnitud = MagnitudProduccion.Bolsones;
        edicion.CuentaProduccionOficial = false;
        Assert.True((await Camaras.ActualizarAsync(cam08.CamaraId, edicion, Admin, RolesAdmin)).IsSuccess);
        edicion.CuentaProduccionOficial = true;
        var otraVez = await Camaras.ActualizarAsync(cam08.CamaraId, edicion, Admin, RolesAdmin);
        Assert.True(otraVez.IsFailure);
        Assert.Contains("no está validada", otraVez.ErrorMessage);
    }

    [Fact]
    public void Combinaciones_DiezConDosValidadasPorDefecto()
    {
        var todas = Camaras.ObtenerCombinaciones();

        Assert.Equal(10, todas.Count);
        Assert.Equal(["CARRILES:ROLLOS", "PASOS:MANGAS"],
            todas.Where(c => c.Validada).Select(c => $"{c.MetodoDeteccion}:{c.Magnitud}").Order(StringComparer.Ordinal));
        Assert.All(todas.Where(c => c.Validada), c => Assert.Null(c.MotivoNoOficial));
        var pallets = todas.Single(c => c.MetodoDeteccion == "PASOS" && c.Magnitud == "PALLETS");
        Assert.Equal("mangas", pallets.Algoritmo);
        Assert.NotNull(pallets.Aviso);
        Assert.NotNull(pallets.MotivoNoOficial);
    }
}

/// <summary>T-1143 (punto 3): lo mismo por HTTP, con la API entera: 400 con el motivo y la lista del appsettings.</summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class MagnitudesValidadasApiTests : IDisposable
{
    private const string Admin = "usr-admin-t1143-mag";

    private readonly BaseDePrueba _base;
    private readonly ApiDePrueba _api;
    private readonly int _lineaId;

    public MagnitudesValidadasApiTests()
    {
        _base = BaseDePrueba.Crear();
        _api = new ApiDePrueba(_base);
        _ = _api.Server;   // semilla de roles y permisos
        using var ctx = _api.NuevoContexto();
        var linea = new Linea { Codigo = "T2-MAG", Nombre = "Tango 2", CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        ctx.Lineas.Add(linea);
        ctx.SaveChanges();
        _lineaId = linea.LineaId;
    }

    public void Dispose()
    {
        _api.Dispose();
        _base.Dispose();
    }

    private object Camara(string codigo, string magnitud) => new
    {
        Codigo = codigo, Nombre = codigo, LineaId = _lineaId, Cuenta = true, Magnitud = magnitud,
        MetodoDeteccion = "PASOS", CantidadCarriles = 1, CuentaProduccionOficial = true, Habilitada = true
    };

    [Fact]
    public async Task PalletsOficialPorPasos_400ConElMotivo_MangasOk()
    {
        var admin = _api.Cliente(Admin, RolesSistema.Administrador);

        var r = await admin.PostAsJsonAsync("api/camaras", Camara("TEST-PAL", "PALLETS"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var detalle = (await r.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail;
        Assert.StartsWith("La cámara cuenta PALLETS con el método de mangas (PASOS): esa combinación no está validada", detalle);

        var mangas = await admin.PostAsJsonAsync("api/camaras", Camara("TEST-MAN", "MANGAS"));
        Assert.True(mangas.IsSuccessStatusCode, await mangas.Content.ReadAsStringAsync());

        var combinaciones = await admin.GetFromJsonAsync<List<CombinacionMagnitudDto>>("api/camaras/combinaciones");
        Assert.Equal(["CARRILES:ROLLOS", "PASOS:MANGAS"],
            combinaciones!.Where(c => c.Validada).Select(c => $"{c.MetodoDeteccion}:{c.Magnitud}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task BolsonesEnCamarasCombinacionesValidadas_SePuedeMarcarOficial()
    {
        // Aunque pise la posición 0 del appsettings (los arrays se combinan por índice), las de video quedan siempre.
        using var api = _api.WithWebHostBuilder(b => b.UseSetting("Camaras:CombinacionesValidadas:0", "PASOS:BOLSONES"));
        var admin = api.CreateClient();
        admin.DefaultRequestHeaders.Add(AutenticacionDePrueba.EncabezadoUsuario, Admin);
        admin.DefaultRequestHeaders.Add(AutenticacionDePrueba.EncabezadoRoles, RolesSistema.Administrador);
        admin.DefaultRequestHeaders.Add(AutenticacionDePrueba.EncabezadoInicioSesion, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());

        var r = await admin.PostAsJsonAsync("api/camaras", Camara("TEST-BOL", "BOLSONES"));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());

        var combinaciones = await admin.GetFromJsonAsync<List<CombinacionMagnitudDto>>("api/camaras/combinaciones");
        Assert.Equal(["CARRILES:ROLLOS", "PASOS:BOLSONES", "PASOS:MANGAS"],
            combinaciones!.Where(c => c.Validada).Select(c => $"{c.MetodoDeteccion}:{c.Magnitud}").Order(StringComparer.Ordinal));
    }
}
