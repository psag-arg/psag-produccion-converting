using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Infrastructure.Data;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1118: el alta de un catálogo sin código fallaba por el UNIQUE de Codigo (ya había una línea con '' en producción).
/// Ahora el guardado genera el código desde el nombre en todos los catálogos con Codigo, reintenta si dos altas eligen
/// el mismo y un código explícito repetido es 409 con mensaje claro. API entera (WebApplicationFactory), SQLite y SQL Server.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class CodigosCatalogoTests : IDisposable
{
    private const string Admin = "usr-admin-t1118";

    private readonly BaseDePrueba _base;
    private readonly ApiDePrueba _api;
    private readonly HttpClient _admin;

    public CodigosCatalogoTests()
    {
        _base = BaseDePrueba.Crear();
        _api = new ApiDePrueba(_base);
        _ = _api.Server;   // semilla de roles y permisos
        _admin = _api.Cliente(Admin, RolesSistema.Administrador);
    }

    public void Dispose()
    {
        _api.Dispose();
        _base.Dispose();
    }

    private sealed record ConCodigo(string Codigo, string Nombre);

    private sealed record LineaCreada(int LineaId, string Codigo, string Nombre);

    private async Task<T> CrearAsync<T>(string url, object cuerpo, HttpStatusCode esperado = HttpStatusCode.Created)
    {
        var r = await _admin.PostAsJsonAsync(url, cuerpo);
        Assert.True(r.StatusCode == esperado, $"{url}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<string> ConflictoAsync(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.Conflict, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail!;
    }

    /// <summary>Un registro viejo con código vacío, como TANGO 2 en producción (ExecuteUpdate no pasa por SaveChanges).</summary>
    private async Task<int> LineaConCodigoVacioAsync(string nombre)
    {
        await using var ctx = _api.NuevoContexto();
        var linea = new Linea { Codigo = "TMP-" + nombre, Nombre = nombre, CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        ctx.Lineas.Add(linea);
        await ctx.SaveChangesAsync();
        await ctx.Lineas.Where(l => l.LineaId == linea.LineaId).ExecuteUpdateAsync(s => s.SetProperty(l => l.Codigo, string.Empty));
        return linea.LineaId;
    }

    private async Task<string> CodigoLineaAsync(int id)
    {
        await using var ctx = _api.NuevoContexto();
        return (await ctx.Lineas.AsNoTracking().SingleAsync(l => l.LineaId == id)).Codigo;
    }

    // ===================== Líneas =====================

    [Fact]
    public async Task Linea_SinCodigo_ConOtraYaVacia_SeGeneraDesdeElNombre()
    {
        var tango2 = await LineaConCodigoVacioAsync("TANGO 2");

        var futura = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "FUTURA 3", orden = 3 });
        Assert.Equal("FUTURA 3", futura.Codigo);
        Assert.Equal("FUTURA 3", await CodigoLineaAsync(futura.LineaId));

        // El dato viejo no se toca: sigue vacío (la corrección de producción es aparte), aunque se edite la línea.
        Assert.Equal(string.Empty, await CodigoLineaAsync(tango2));
        var editada = await _admin.PutAsJsonAsync($"api/catalogos/lineas/{tango2}", new { nombre = "TANGO 2", orden = 2, activo = true });
        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        Assert.Equal(string.Empty, await CodigoLineaAsync(tango2));
    }

    [Fact]
    public async Task Linea_NombresQueDanElMismoCodigo_LlevanSufijo()
    {
        // El nombre de la línea es único: "Fútura 9" y "Futura 9" son distintos (con acento) pero dan el mismo código.
        var primera = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "Futura 9" });
        var segunda = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "Fútura 9" });
        var tercera = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "futura   9", codigo = "   " });

        Assert.Equal("FUTURA 9", primera.Codigo);
        Assert.Equal("FUTURA 9-2", segunda.Codigo);
        Assert.Equal("FUTURA 9-3", tercera.Codigo);
    }

    [Fact]
    public async Task Linea_AcentosYEspacios_SeNormalizan()
    {
        var linea = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "  Línea   Ñandú " });
        Assert.Equal("LINEA NANDU", linea.Codigo);
    }

    [Fact]
    public async Task Linea_NombreLargo_SeTruncaAlLargoDeLaColumnaYElSufijoEntra()
    {
        var largo = _base.Context.Model.FindEntityType(typeof(Linea))!.FindProperty(nameof(Linea.Codigo))!.GetMaxLength()!.Value;
        var primera = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = new string('x', largo + 20) + " uno" });
        var segunda = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = new string('x', largo + 20) + " dos" });

        Assert.Equal(new string('X', largo), primera.Codigo);
        Assert.Equal(new string('X', largo - 2) + "-2", segunda.Codigo);
    }

    [Fact]
    public async Task Linea_CodigoExplicitoRepetido_409ConMensaje()
    {
        var linea = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "Futura 3", codigo = "  F3 " });
        Assert.Equal("F3", linea.Codigo);   // se recorta; las mayúsculas las decide cada catálogo (líneas: como viene)

        var detalle = await ConflictoAsync(await _admin.PostAsJsonAsync("api/catalogos/lineas", new { nombre = "Otra", codigo = "f3" }));
        Assert.Equal("Ya existe una línea con el código f3.", detalle);

        // Edición: sin código conserva el que tiene; con el de otra, 409.
        var otra = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "Tango 1" });
        Assert.Equal(HttpStatusCode.OK, (await _admin.PutAsJsonAsync($"api/catalogos/lineas/{otra.LineaId}", new { nombre = "Tango 1 bis", activo = true })).StatusCode);
        Assert.Equal("TANGO 1", await CodigoLineaAsync(otra.LineaId));
        detalle = await ConflictoAsync(await _admin.PutAsJsonAsync($"api/catalogos/lineas/{otra.LineaId}", new { nombre = "Tango 1", codigo = "F3", activo = true }));
        Assert.Equal("Ya existe una línea con el código F3.", detalle);
        Assert.Equal("TANGO 1", await CodigoLineaAsync(otra.LineaId));
    }

    [Fact]
    public async Task Linea_SinNombre_400SinInventarCodigo()
    {
        await using var ctx = _api.NuevoContexto();
        var antes = await ctx.Lineas.CountAsync();   // en SQLite la API siembra líneas de ejemplo al arrancar
        var r = await _admin.PostAsJsonAsync("api/catalogos/lineas", new { nombre = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(antes, await ctx.Lineas.CountAsync());
    }

    // ===================== Otros catálogos (el mismo mecanismo) =====================

    [Fact]
    public async Task DetallesFalla_SinCodigoConUnoVacio_SeGenera_YRepetido409()
    {
        await using (var ctx = _api.NuevoContexto())
        {
            var viejo = new DetalleFalla { Codigo = "TMP", Nombre = "Viejo", CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
            ctx.DetallesFalla.Add(viejo);
            await ctx.SaveChangesAsync();
            await ctx.DetallesFalla.Where(d => d.DetalleFallaId == viejo.DetalleFallaId).ExecuteUpdateAsync(s => s.SetProperty(d => d.Codigo, string.Empty));
        }

        var uno = await CrearAsync<ConCodigo>("api/catalogos/detalles-falla", new { nombre = "Rotura de cuchilla", codigo = "" });
        var dos = await CrearAsync<ConCodigo>("api/catalogos/detalles-falla", new { nombre = "Rotura de cuchilla" });
        Assert.Equal("ROTURA DE CUCHILLA", uno.Codigo);
        Assert.Equal("ROTURA DE CUCHILLA-2", dos.Codigo);

        var detalle = await ConflictoAsync(await _admin.PostAsJsonAsync("api/catalogos/detalles-falla", new { nombre = "Otra", codigo = "rotura de cuchilla" }));
        Assert.Equal("Ya existe un detalle de falla con el código rotura de cuchilla.", detalle);
    }

    [Fact]
    public async Task TiposDefecto_SinCodigo_SeGeneraSinEspacios_YRepetido409()
    {
        var uno = await CrearAsync<ConCodigo>("api/calidad/tipos-defecto", new { nombre = "Mancha de tinta", codigo = "" }, HttpStatusCode.OK);
        var dos = await CrearAsync<ConCodigo>("api/calidad/tipos-defecto", new { nombre = "Mancha  de  tinta" }, HttpStatusCode.OK);
        Assert.Equal("MANCHA-DE-TINTA", uno.Codigo);   // calidad no admite espacios en el código
        Assert.Equal("MANCHA-DE-TINTA-2", dos.Codigo);

        var detalle = await ConflictoAsync(await _admin.PostAsJsonAsync("api/calidad/tipos-defecto", new { nombre = "Otra", codigo = "mancha-de-tinta" }));
        Assert.Contains("Ya hay un tipo de defecto con el código MANCHA-DE-TINTA", detalle);
    }

    [Fact]
    public async Task TiposFalla_Equipos_Productos_SinCodigo_SeGenera()
    {
        var tipo = await CrearAsync<ConCodigo>("api/catalogos/tipos-falla", new { nombre = "Falla Neumática", codigo = "" });
        Assert.Equal("FALLA NEUMATICA", tipo.Codigo);
        var detalle = await ConflictoAsync(await _admin.PostAsJsonAsync("api/catalogos/tipos-falla", new { nombre = "Otra", codigo = "FALLA NEUMATICA" }));
        Assert.Equal("Ya existe un tipo de falla con el código FALLA NEUMATICA.", detalle);

        // Mismo nombre de equipo en dos líneas: el código es único en toda la tabla.
        var l1 = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "Futura 1" });
        var l2 = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "Futura 2" });
        var e1 = await CrearAsync<ConCodigo>("api/catalogos/equipos", new { lineaId = l1.LineaId, nombre = "Rebobinadora" });
        var e2 = await CrearAsync<ConCodigo>("api/catalogos/equipos", new { lineaId = l2.LineaId, nombre = "Rebobinadora", codigo = "" });
        Assert.Equal("REBOBINADORA", e1.Codigo);
        Assert.Equal("REBOBINADORA-2", e2.Codigo);

        var producto = await CrearAsync<ConCodigo>("api/productos-maestro", new { nombre = "Higiénico Doble Hoja 30 m", codigo = "" }, HttpStatusCode.OK);
        Assert.Equal("HIGIENICO DOBLE HOJA 30 M", producto.Codigo);
        detalle = await ConflictoAsync(await _admin.PostAsJsonAsync("api/productos-maestro", new { nombre = "Otro", codigo = "HIGIENICO DOBLE HOJA 30 M" }));
        Assert.Contains("Ya existe un producto con el código", detalle);
    }

    [Fact]
    public async Task Equipos_CodigoEscritoAMano_EsUnicoDentroDeLaLinea()
    {
        // Producción: UQ_Equipos_Linea_Codigo (LineaId, Codigo). El mismo código en otra línea vale; en la misma, 409.
        var l1 = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "Linea A T1118" });
        var l2 = await CrearAsync<LineaCreada>("api/catalogos/lineas", new { nombre = "Linea B T1118" });
        Assert.Equal("REB-1", (await CrearAsync<ConCodigo>("api/catalogos/equipos", new { lineaId = l1.LineaId, nombre = "Rebobinadora", codigo = "REB-1" })).Codigo);
        Assert.Equal("REB-1", (await CrearAsync<ConCodigo>("api/catalogos/equipos", new { lineaId = l2.LineaId, nombre = "Rebobinadora", codigo = "REB-1" })).Codigo);
        var detalle = await ConflictoAsync(await _admin.PostAsJsonAsync("api/catalogos/equipos", new { lineaId = l1.LineaId, nombre = "Otra", codigo = "reb-1" }));
        Assert.Contains("REB-1", detalle, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CodigoMasLargoQueLaColumna_400()
    {
        var r = await _admin.PostAsJsonAsync("api/catalogos/lineas", new { nombre = "Larga T1118", codigo = new string('X', 51) });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("50 caracteres", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Edicion_CodigoVacio_ConservaElQueTenia()
    {
        var tipo = await CrearAsync<ConCodigo>("api/catalogos/tipos-falla", new { nombre = "Eléctrica T-1118", codigo = "TF-T1118" });
        Assert.Equal("TF-T1118", tipo.Codigo);
        await using var ctx = _api.NuevoContexto();
        var id = (await ctx.TiposFalla.SingleAsync(t => t.Codigo == "TF-T1118")).TipoFallaId;

        var r = await _admin.PutAsJsonAsync($"api/catalogos/tipos-falla/{id}", new { nombre = "Eléctrica T-1118 (tablero)", codigo = " ", activo = true });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("TF-T1118", (await r.Content.ReadFromJsonAsync<ConCodigo>())!.Codigo);
    }

    // ===================== Concurrencia =====================

    /// <summary>
    /// Simula otra alta simultánea: justo antes del primer INSERT (ya elegido el código) otra conexión guarda una línea
    /// con ese mismo código. La base rechaza el INSERT por el UNIQUE y el guardado vuelve a elegir y reintenta.
    /// </summary>
    private sealed class AltaSimultanea(BaseDePrueba baseDePrueba, string codigo) : SaveChangesInterceptor
    {
        public int Guardados { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Guardados++ == 0)
            {
                var opciones = new DbContextOptionsBuilder<MantenimientoDbContext>();
                baseDePrueba.ConfigurarOpciones(opciones);
                await using var otro = new MantenimientoDbContext(opciones.Options);
                otro.Lineas.Add(new Linea { Codigo = codigo, Nombre = "La otra alta", CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin });
                await otro.SaveChangesAsync(cancellationToken);
            }
            return result;
        }
    }

    private MantenimientoDbContext ContextoCon(AltaSimultanea interceptor)
    {
        var opciones = new DbContextOptionsBuilder<MantenimientoDbContext>();
        _base.ConfigurarOpciones(opciones);
        opciones.AddInterceptors(interceptor);
        return new MantenimientoDbContext(opciones.Options);
    }

    [Fact]
    public async Task Concurrencia_ElCodigoGeneradoLoTomaOtraAlta_SeReintentaConElSiguiente()
    {
        var interceptor = new AltaSimultanea(_base, "FUTURA 3");
        await using var ctx = ContextoCon(interceptor);
        var linea = new Linea { Nombre = "Futura 3", CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin };
        ctx.Lineas.Add(linea);

        await ctx.SaveChangesAsync();

        Assert.Equal(2, interceptor.Guardados);   // el primer INSERT falló por el UNIQUE; el segundo entró
        Assert.Equal("FUTURA 3-2", linea.Codigo);
        Assert.Equal("FUTURA 3-2", await CodigoLineaAsync(linea.LineaId));
    }

    [Fact]
    public async Task Concurrencia_CodigoExplicitoQueOtraAltaGuardoAntes_CodigoDuplicado()
    {
        var interceptor = new AltaSimultanea(_base, "F3");
        await using var ctx = ContextoCon(interceptor);
        ctx.Lineas.Add(new Linea { Codigo = "F3", Nombre = "Futura 3", CreadoPorUsuarioId = Admin, ModificadoPorUsuarioId = Admin });

        var ex = await Assert.ThrowsAsync<CodigoDuplicadoException>(() => ctx.SaveChangesAsync());
        Assert.Equal("Ya existe una línea con el código F3.", ex.Message);
        Assert.Equal(1, interceptor.Guardados);   // un código explícito no se cambia ni se reintenta
    }
}
