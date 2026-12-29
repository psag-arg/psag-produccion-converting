using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-1253 · Declaración de detención: todos los campos que siempre corresponden son obligatorios en la API (no sólo en la
/// pantalla), con la API entera (WebApplicationFactory): 400 con <c>errors: { campo: [mensaje] }</c> por cada uno que
/// falta, en la declaración de la cámara (la que usan la pantalla, Mis pendientes y el modal del tablero), en el alta manual
/// y en la edición. Con todo completo se guarda. Una detención vieja incompleta se lee sin error.
/// Equipo y detalle de falla siguen opcionales (no corresponden en todos los casos: lo decide Emiliano).
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class DeclaracionCamposObligatoriosTests : IDisposable
{
    private readonly BaseDePrueba _base;
    private readonly ApiDePrueba _api;
    private readonly HttpClient _admin;
    private readonly int _linea;
    private readonly int _tipoFalla;
    private readonly int _turnoId;

    public DeclaracionCamposObligatoriosTests()
    {
        _base = BaseDePrueba.Crear();
        _api = new ApiDePrueba(_base);
        _ = _api.Server;   // semilla: líneas, turnos y tipos de falla
        _admin = _api.Cliente("t1253-admin", RolesSistema.Administrador);

        using var ctx = _api.NuevoContexto();
        _linea = ctx.Lineas.OrderBy(l => l.Orden).Select(l => l.LineaId).First();
        _turnoId = ctx.Turnos.OrderBy(t => t.Orden).Select(t => t.TurnoId).First();
        var tipo = ctx.TiposFalla.Where(t => t.Activo).OrderBy(t => t.Orden).Select(t => (int?)t.TipoFallaId).FirstOrDefault();
        if (tipo == null)
        {
            var nuevo = new TipoFalla { Codigo = "TF-T1253", Nombre = "Mecánica", CreadoPorUsuarioId = "admin", ModificadoPorUsuarioId = "admin" };
            ctx.TiposFalla.Add(nuevo);
            ctx.SaveChanges();
            tipo = nuevo.TipoFallaId;
        }
        _tipoFalla = tipo.Value;
    }

    public void Dispose()
    {
        _api.Dispose();
        _base.Dispose();
    }

    private static DateOnly AyerPlanta => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3).AddDays(-1));

    private async Task<(long Id, string RowVersion)> PendienteDeCamaraAsync()
    {
        using var ctx = _api.NuevoContexto();
        var d = new Detencion
        {
            Codigo = $"DET-T1253-{Guid.NewGuid().ToString("N")[..6]}", LineaId = _linea,
            TurnoProduccionId = ctx.TurnoProduccionId(_linea, _turnoId, AyerPlanta),
            FechaHoraParada = DateTimeOffset.UtcNow.AddHours(-26), FechaHoraArranqueDetectada = DateTimeOffset.UtcNow.AddHours(-26).AddMinutes(10),
            OrigenTiempo = OrigenTiempo.CALCULADO, MinutosEfectivos = 0, Descripcion = string.Empty,
            EstadoActual = EstadoDetencion.PENDIENTE_JUSTIFICACION, OrigenRegistro = OrigenRegistroDetencion.CAMARA,
            CreadoPorUsuarioId = DetencionCamaraReglas.UsuarioSistemaCamara, ModificadoPorUsuarioId = DetencionCamaraReglas.UsuarioSistemaCamara
        };
        ctx.Detenciones.Add(d);
        await ctx.SaveChangesAsync();
        return (d.DetencionId, Convert.ToBase64String(d.RowVersion));
    }

    /// <summary>400 con los campos que faltan: devuelve el diccionario errors (campo → mensajes) y el detail.</summary>
    private static async Task<(Dictionary<string, string[]> Errores, string Detail)> FaltanAsync(HttpResponseMessage r)
    {
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.BadRequest, $"{(int)r.StatusCode}: {texto}");
        using var json = JsonDocument.Parse(texto);
        var errores = json.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(m => m.GetString()!).ToArray());
        return (errores, json.RootElement.GetProperty("detail").GetString()!);
    }

    private static async Task<bool> SigueSinDeclararAsync(ApiDePrueba api, long id)
    {
        using var ctx = api.NuevoContexto();
        return (await ctx.Detenciones.AsNoTracking().SingleAsync(d => d.DetencionId == id)).EstadoActual == EstadoDetencion.PENDIENTE_JUSTIFICACION;
    }

    // ===================== Declaración de la cámara (pantalla, Mis pendientes, modal del tablero) =====================

    [Fact]
    public async Task Declarar_SinCadaCampoObligatorio_400ConEseCampo_YConTodoSeDeclara()
    {
        var (id, rowVersion) = await PendienteDeCamaraAsync();
        var url = $"api/detenciones/{id}/declarar";

        var sinTipo = await FaltanAsync(await _admin.PostAsJsonAsync(url, new { descripcion = "Atasco", minutosDeclarados = 10, rowVersion }));
        Assert.Equal([DeclaracionCamposReglas.CampoTipoFalla], sinTipo.Errores.Keys);
        Assert.Equal([DeclaracionCamposReglas.MensajeTipoFalla], sinTipo.Errores[DeclaracionCamposReglas.CampoTipoFalla]);
        Assert.Equal(DeclaracionCamposReglas.MensajeTipoFalla, sinTipo.Detail);

        var sinDescripcion = await FaltanAsync(await _admin.PostAsJsonAsync(url, new { tipoFallaId = _tipoFalla, descripcion = "  ", minutosDeclarados = 10, rowVersion }));
        Assert.Equal([DeclaracionCamposReglas.CampoDescripcion], sinDescripcion.Errores.Keys);
        Assert.Equal([DeclaracionCamposReglas.MensajeDescripcion], sinDescripcion.Errores[DeclaracionCamposReglas.CampoDescripcion]);

        // Hora de arranque y minutos son alternativos: sin ninguno, se marcan los dos.
        var sinTiempo = await FaltanAsync(await _admin.PostAsJsonAsync(url, new { tipoFallaId = _tipoFalla, descripcion = "Atasco", rowVersion }));
        Assert.Equal([DeclaracionCamposReglas.CampoHoraArranque, DeclaracionCamposReglas.CampoMinutos], sinTiempo.Errores.Keys.Order().ToArray());
        Assert.Equal(DeclaracionCamposReglas.MensajeTiempoDeclaracion, sinTiempo.Detail);

        // Vacía: todos juntos, para no descubrirlos de a uno.
        var vacia = await FaltanAsync(await _admin.PostAsJsonAsync(url, new { rowVersion }));
        Assert.Equal(4, vacia.Errores.Count);
        Assert.True(await SigueSinDeclararAsync(_api, id));

        // Equipo y detalle de falla no son obligatorios (quedan como hoy).
        var ok = await _admin.PostAsJsonAsync(url, new { tipoFallaId = _tipoFalla, descripcion = "Atasco", minutosDeclarados = 10, rowVersion });
        Assert.True(ok.StatusCode == HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        Assert.False(await SigueSinDeclararAsync(_api, id));
    }

    // ===================== Alta manual (declarar-manual y alta clásica) =====================

    private object Alta(int? lineaId = null, int? tipoFallaId = -1, string? descripcion = "Corte de energía",
        TimeOnly? desde = null, TimeOnly? hasta = null, int? minutos = null, string origen = "CALCULADO") => new
    {
        lineaId = lineaId ?? _linea,
        fecha = AyerPlanta,
        tipoFallaId = tipoFallaId == -1 ? _tipoFalla : tipoFallaId,
        descripcion,
        horaInicio = desde,
        horaFin = hasta,
        minutosDeclarados = minutos,
        origenTiempo = origen
    };

    [Fact]
    public async Task AltaManual_SinCadaCampoObligatorio_400ConEseCampo_YConTodoSeCrea()
    {
        var desde = new TimeOnly(10, 0);
        var hasta = new TimeOnly(10, 20);

        var casos = new (object Pedido, string Campo, string Mensaje)[]
        {
            (Alta(lineaId: 0, desde: desde, hasta: hasta), DeclaracionCamposReglas.CampoLinea, DeclaracionCamposReglas.MensajeLinea),
            (Alta(tipoFallaId: null, desde: desde, hasta: hasta), DeclaracionCamposReglas.CampoTipoFalla, DeclaracionCamposReglas.MensajeTipoFalla),
            (Alta(descripcion: "", desde: desde, hasta: hasta), DeclaracionCamposReglas.CampoDescripcion, DeclaracionCamposReglas.MensajeDescripcion),
            (Alta(origen: "DECLARADO"), DeclaracionCamposReglas.CampoMinutos, DeclaracionCamposReglas.MensajeTiempoAlta),
        };
        foreach (var (pedido, campo, mensaje) in casos)
        {
            var (errores, _) = await FaltanAsync(await _admin.PostAsJsonAsync("api/detenciones", pedido));
            Assert.Equal([campo], errores.Keys);
            Assert.Equal([mensaje], errores[campo]);
        }
        using (var ctx = _api.NuevoContexto())
            Assert.False(await ctx.Detenciones.AnyAsync());

        // Las horas incompletas siguen con su mensaje de siempre.
        var soloDesde = await _admin.PostAsJsonAsync("api/detenciones", Alta(desde: desde));
        Assert.Equal(HttpStatusCode.BadRequest, soloDesde.StatusCode);
        Assert.Contains("la hora de inicio y la de fin", await soloDesde.Content.ReadAsStringAsync());

        // Completa (sin equipo ni detalle): se crea; con minutos en lugar de horas, también.
        var conHoras = await _admin.PostAsJsonAsync("api/detenciones", Alta(desde: desde, hasta: hasta));
        Assert.True(conHoras.StatusCode == HttpStatusCode.Created, await conHoras.Content.ReadAsStringAsync());
        var conMinutos = await _admin.PostAsJsonAsync("api/detenciones", Alta(minutos: 7, origen: "DECLARADO"));
        Assert.True(conMinutos.StatusCode == HttpStatusCode.Created, await conMinutos.Content.ReadAsStringAsync());
    }

    // ===================== Edición y detenciones viejas =====================

    [Fact]
    public async Task DetencionViejaIncompleta_SeLeeSinError_YEditarlaPideCompletarla()
    {
        long id;
        using (var ctx = _api.NuevoContexto())
        {
            var vieja = new Detencion
            {
                Codigo = "DET-T1253-VIEJA", LineaId = _linea, TurnoProduccionId = ctx.TurnoProduccionId(_linea, _turnoId, AyerPlanta),
                OrigenTiempo = OrigenTiempo.DECLARADO, MinutosDeclarados = 12, MinutosEfectivos = 12, Descripcion = "Declarada antes de T-1253",
                EstadoActual = EstadoDetencion.REGISTRADA, CreadoPorUsuarioId = "admin", ModificadoPorUsuarioId = "admin"
            };
            ctx.Detenciones.Add(vieja);
            await ctx.SaveChangesAsync();
            id = vieja.DetencionId;
        }

        // Leer: el detalle y el listado, sin exigir nada.
        var detalle = await _admin.GetAsync($"api/detenciones/{id}");
        Assert.True(detalle.StatusCode == HttpStatusCode.OK, await detalle.Content.ReadAsStringAsync());
        using (var json = JsonDocument.Parse(await detalle.Content.ReadAsStringAsync()))
        {
            Assert.True(!json.RootElement.TryGetProperty("tipoFallaId", out var tipo) || tipo.ValueKind == JsonValueKind.Null);
            var rowVersion = json.RootElement.GetProperty("rowVersion").GetString();

            var lista = await _admin.GetAsync($"api/detenciones?lineaId={_linea}");
            Assert.True(lista.StatusCode == HttpStatusCode.OK, await lista.Content.ReadAsStringAsync());
            Assert.Contains("DET-T1253-VIEJA", await lista.Content.ReadAsStringAsync());

            // Guardar sin completar el tipo de falla: 400 con ese campo; no cambia nada.
            var (errores, _) = await FaltanAsync(await _admin.PutAsJsonAsync($"api/detenciones/{id}",
                new { descripcion = "Corregida", origenTiempo = "DECLARADO", minutosDeclarados = 12, rowVersion }));
            Assert.Equal([DeclaracionCamposReglas.CampoTipoFalla], errores.Keys);

            // Es DECLARADO: sin minutos quedaría en 0.
            var (sinMinutos, _) = await FaltanAsync(await _admin.PutAsJsonAsync($"api/detenciones/{id}",
                new { tipoFallaId = _tipoFalla, descripcion = "Corregida", origenTiempo = "DECLARADO", rowVersion }));
            Assert.Equal([DeclaracionCamposReglas.CampoMinutos], sinMinutos.Keys);

            var ok = await _admin.PutAsJsonAsync($"api/detenciones/{id}",
                new { tipoFallaId = _tipoFalla, descripcion = "Corregida", origenTiempo = "DECLARADO", minutosDeclarados = 12, rowVersion });
            Assert.True(ok.StatusCode == HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        }

        using (var ctx = _api.NuevoContexto())
        {
            var guardada = await ctx.Detenciones.AsNoTracking().SingleAsync(d => d.DetencionId == id);
            Assert.Equal(_tipoFalla, guardada.TipoFallaId);
            Assert.Equal(12, guardada.MinutosEfectivos);
        }
    }
}
