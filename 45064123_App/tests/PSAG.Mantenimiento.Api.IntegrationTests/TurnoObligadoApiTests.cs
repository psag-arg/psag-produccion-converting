using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PSAG.Mantenimiento.Application.DTOs.Permisos;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-802 parte 2 · Obligado a turno, con la API entera (WebApplicationFactory) contra SQLite o SQL Server: sin turno el
/// operario (rol obligado) no puede usar nada de negocio (409), con turno todo se ajusta a su línea / turno / fecha, al
/// terminar su turno o ser relevado vuelve a quedar bloqueado, un operario no puede tener dos turnos abiertos, y el alta de usuario
/// pide líneas habilitadas para los roles obligados. Reloj real: la semilla de la API carga T1 05–13, T2 13–21 y T3 21–05,
/// así que siempre hay un turno en curso.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class TurnoObligadoApiTests : IDisposable
{
    private const string OperA = "oper-a";
    private const string OperB = "oper-b";

    private readonly BaseDePrueba _base;
    private readonly ApiDePrueba _api;
    private readonly int _linea1;
    private readonly int _linea2;

    public TurnoObligadoApiTests()
    {
        _base = BaseDePrueba.Crear();
        _api = new ApiDePrueba(_base);
        _ = _api.Server;   // semilla: roles, permisos, líneas L01–L06 y turnos

        using var ctx = _api.NuevoContexto();
        var lineas = ctx.Lineas.OrderBy(l => l.Orden).Select(l => l.LineaId).Take(2).ToList();
        _linea1 = lineas[0];
        _linea2 = lineas[1];
        var asignada = DateTimeOffset.UtcNow.AddDays(-1);
        ctx.OperadoresLinea.AddRange(
            new OperadorLinea { UsuarioId = OperA, LineaId = _linea1, FechaAsignacion = asignada, AsignadoPorUsuarioId = "admin" },
            new OperadorLinea { UsuarioId = OperA, LineaId = _linea2, FechaAsignacion = asignada, AsignadoPorUsuarioId = "admin" },
            new OperadorLinea { UsuarioId = OperB, LineaId = _linea1, FechaAsignacion = asignada, AsignadoPorUsuarioId = "admin" });
        ctx.SaveChanges();
    }

    public void Dispose()
    {
        _api.Dispose();
        _base.Dispose();
    }

    private HttpClient Operario(string id) => _api.Cliente(id, RolesSistema.Operario);

    private static DateOnly HoyPlanta => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3));

    private static async Task TurnoRequerido(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var texto = await r.Content.ReadAsStringAsync();
        Assert.Contains("TURNO_REQUERIDO", texto);
        Assert.Contains("Abrí o tomá un turno para empezar", texto);
    }

    private static async Task FueraDelTurno(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("Fuera de tu turno", await r.Content.ReadAsStringAsync());
    }

    private async Task<AperturaTurnoProduccionDto> AbrirAsync(string operario, int lineaId, bool relevar = false)
    {
        var r = await Operario(operario).PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId, relevar });
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        var dto = (await r.Content.ReadFromJsonAsync<AperturaTurnoProduccionDto>())!;
        Assert.False(dto.RequiereConfirmarRelevo);
        return dto;
    }

    private object Detencion(int lineaId) => new
    {
        lineaId,
        tipoFallaId = TipoFalla(),   // T-1253: obligatorio
        fecha = HoyPlanta.ToString("yyyy-MM-dd"),
        origenTiempo = "DECLARADO",
        minutosDeclarados = 5,
        descripcion = "Prueba T-802"
    };

    [Fact]
    public async Task SinTurno_ElObligadoNoPuedeUsarNadaDeNegocio_SalvoInicioDeTurno()
    {
        var op = Operario(OperA);
        await TurnoRequerido(await op.GetAsync("api/detenciones"));
        await TurnoRequerido(await op.PostAsJsonAsync("api/detenciones", Detencion(_linea1)));
        await TurnoRequerido(await op.GetAsync($"api/indicadores/produccion?desde={HoyPlanta:yyyy-MM-dd}&hasta={HoyPlanta:yyyy-MM-dd}"));
        await TurnoRequerido(await op.GetAsync("api/analisis/pendientes"));
        await TurnoRequerido(await op.GetAsync("api/dashboard/resumen"));

        // Permitidos: menú, inicio de turno y las listas que usa esa pantalla
        var mios = await op.GetFromJsonAsync<PermisosMiosDto>("api/permisos/mios");
        Assert.True(mios!.ObligadoATurno);
        var propuesta = await op.GetFromJsonAsync<PropuestaTurnoProduccionDto>("api/turnos-produccion/propuesta");
        Assert.True(propuesta!.ObligadoATurno);
        Assert.True(propuesta.Preguntar);
        Assert.Equal(2, propuesta.Lineas.Count);
        Assert.Equal(HttpStatusCode.NoContent, (await op.GetAsync("api/turnos-produccion/mio")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync("api/catalogos/lineas")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync("api/catalogos/maquinistas/mis-asignaciones")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await op.GetAsync($"api/turnos-produccion/actual?lineaId={_linea1}")).StatusCode);
    }

    [Fact]
    public async Task RolNoObligado_NoQuedaBloqueado()
    {
        var sup = _api.Cliente("sup-1", RolesSistema.Supervisor);
        Assert.Equal(HttpStatusCode.OK, (await sup.GetAsync("api/detenciones")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sup.GetAsync("api/analisis/pendientes")).StatusCode);
        var mios = await sup.GetFromJsonAsync<PermisosMiosDto>("api/permisos/mios");
        Assert.False(mios!.ObligadoATurno);
    }

    [Fact]
    public async Task ConTurno_TodoSeAjustaAlTurno_YAlCerrarVuelveABloquearse()
    {
        var apertura = await AbrirAsync(OperA, _linea1);
        var turno = apertura.Turno!;
        var op = Operario(OperA);

        // Detenciones de otros turnos (otra línea y otro día) que no tiene que ver
        long otraLinea, otroDia;
        using (var ctx = _api.NuevoContexto())
        {
            var turnoId = ctx.TurnosProduccion.Single(t => t.TurnoProduccionId == turno.TurnoProduccionId).TurnoId;
            otraLinea = AgregarDetencion(ctx, _linea2, ctx.TurnoProduccionId(_linea2, turnoId, turno.FechaProduccion), "DET-OTRA-LINEA");
            otroDia = AgregarDetencion(ctx, _linea1, ctx.TurnoProduccionId(_linea1, turnoId, turno.FechaProduccion.AddDays(-1)), "DET-OTRO-DIA");
        }

        // Alta en otra línea: rechazada; en la suya (sin horas = ahora): ok
        await FueraDelTurno(await op.PostAsJsonAsync("api/detenciones", Detencion(_linea2)));
        var alta = await op.PostAsJsonAsync("api/detenciones", Detencion(_linea1));
        Assert.True(alta.StatusCode == HttpStatusCode.Created, await alta.Content.ReadAsStringAsync());

        // Listado: aunque pida otra línea o no filtre, ve sólo lo de su turno
        foreach (var url in new[] { "api/detenciones", $"api/detenciones?lineaId={_linea2}", "api/detenciones?fechaDesde=2020-01-01" })
        {
            using var json = JsonDocument.Parse(await op.GetStringAsync(url));
            var items = json.RootElement.GetProperty("items").EnumerateArray().ToList();
            Assert.Single(items);
            Assert.Equal(turno.TurnoProduccionId, items[0].GetProperty("turnoProduccionId").GetInt64());
        }

        // Por id: lo de otro turno, no (T-1143: VER la detención de otro turno de sus líneas, sí: el modal de sólo lectura;
        // el análisis y cualquier escritura, no)
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync($"api/detenciones/{otraLinea}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync($"api/detenciones/{otroDia}")).StatusCode);
        await FueraDelTurno(await op.GetAsync($"api/analisis/{otroDia}"));

        // Combos: sólo la línea del turno
        using (var json = JsonDocument.Parse(await op.GetStringAsync("api/catalogos/lineas")))
            Assert.Equal([_linea1], json.RootElement.EnumerateArray().Select(l => l.GetProperty("lineaId").GetInt32()).ToArray());

        // El turno propio
        var mio = await op.GetFromJsonAsync<TurnoProduccionDto>("api/turnos-produccion/mio");
        Assert.Equal(turno.TurnoProduccionId, mio!.TurnoProduccionId);

        // Turno automático: el operario no cierra el turno de máquina antes de hora (400)...
        var cerrar = await op.PostAsJsonAsync($"api/turnos-produccion/{turno.TurnoProduccionId}/cerrar", new { observacion = "fin" });
        Assert.Equal(HttpStatusCode.BadRequest, cerrar.StatusCode);
        // ...termina SU turno: vuelve a quedar bloqueado (el turno de máquina sigue abierto sin operador)
        var cierre = await op.PostAsync($"api/turnos-produccion/{turno.TurnoProduccionId}/terminar", null);
        Assert.True(cierre.StatusCode == HttpStatusCode.OK, await cierre.Content.ReadAsStringAsync());
        await TurnoRequerido(await op.GetAsync("api/detenciones"));
        Assert.Equal(HttpStatusCode.NoContent, (await op.GetAsync("api/turnos-produccion/mio")).StatusCode);
    }

    /// <summary>Detención de cámara pendiente de declarar en ese turno (como la crea la ingesta).</summary>
    private static Detencion PendienteDeCamara(string codigo, int lineaId, long turnoProduccionId) => new()
    {
        Codigo = codigo, LineaId = lineaId, TurnoProduccionId = turnoProduccionId, FechaHoraParada = DateTimeOffset.UtcNow.AddMinutes(-60),
        FechaHoraArranqueDetectada = DateTimeOffset.UtcNow.AddMinutes(-50), OrigenTiempo = OrigenTiempo.CALCULADO, MinutosEfectivos = 0,
        Descripcion = string.Empty, EstadoActual = EstadoDetencion.PENDIENTE_JUSTIFICACION, OrigenRegistro = OrigenRegistroDetencion.CAMARA,
        CreadoPorUsuarioId = "SISTEMA-CAMARA", ModificadoPorUsuarioId = "SISTEMA-CAMARA"
    };

    private int TipoFalla()
    {
        using var ctx = _api.NuevoContexto();
        return ctx.TipoFallaDePrueba();
    }

    private async Task<HttpResponseMessage> DeclararAsync(HttpClient op, long detencionId)
    {
        byte[] rowVersion;
        int tipoFallaId;
        using (var ctx = _api.NuevoContexto())
        {
            rowVersion = (await ctx.Detenciones.SingleAsync(d => d.DetencionId == detencionId)).RowVersion;
            tipoFallaId = ctx.TipoFallaDePrueba();   // T-1253: obligatorio
        }
        return await op.PostAsJsonAsync($"api/detenciones/{detencionId}/declarar",
            new { tipoFallaId, descripcion = "Atasco", minutosDeclarados = 10, rowVersion });
    }

    [Fact]
    public async Task Tolerancia_ElOperarioDelTurnoQueCerroDeclaraSusDetenciones_SoloDuranteLaTolerancia()
    {
        var turno = (await AbrirAsync(OperA, _linea1)).Turno!;
        long propia, propia2, ajena;
        using (var ctx = _api.NuevoContexto())
        {
            // El turno de máquina cerró hace 10 min (la tolerancia del turno es de 30): el tramo de A sigue vigente.
            var t = await ctx.TurnosProduccion.SingleAsync(x => x.TurnoProduccionId == turno.TurnoProduccionId);
            t.Estado = EstadoTurnoProduccion.CERRADO_AUTOMATICO;
            t.FinReal = DateTimeOffset.UtcNow.AddMinutes(-10);
            var otro = new TurnoProduccion
            {
                LineaId = _linea2, TurnoId = t.TurnoId, FechaProduccion = t.FechaProduccion, InicioProgramado = t.InicioProgramado,
                FinProgramado = t.FinProgramado, Estado = EstadoTurnoProduccion.ABIERTO, OrigenApertura = OrigenAperturaTurno.SISTEMA,
                CreadoPorUsuarioId = "SISTEMA", ModificadoPorUsuarioId = "SISTEMA"
            };
            ctx.TurnosProduccion.Add(otro);
            await ctx.SaveChangesAsync();
            var p1 = PendienteDeCamara("DET-TOL-0001", _linea1, t.TurnoProduccionId);
            var p2 = PendienteDeCamara("DET-TOL-0002", _linea1, t.TurnoProduccionId);
            var p3 = PendienteDeCamara("DET-TOL-0003", _linea2, otro.TurnoProduccionId);
            ctx.Detenciones.AddRange(p1, p2, p3);
            await ctx.SaveChangesAsync();
            (propia, propia2, ajena) = (p1.DetencionId, p2.DetencionId, p3.DetencionId);
        }

        var op = Operario(OperA);
        Assert.Equal(HttpStatusCode.NoContent, (await op.GetAsync("api/turnos-produccion/mio")).StatusCode);
        var sesion = await op.GetFromJsonAsync<SesionToleranciaDto>("api/turnos-produccion/mio/tolerancia");
        Assert.Equal(turno.TurnoProduccionId, sesion!.TurnoProduccionId);
        Assert.Equal(2, sesion.PendientesDeclarar);

        // En la tolerancia: ve sus pendientes (sólo las de su turno), abre la declaración y declara
        using (var json = JsonDocument.Parse(await op.GetStringAsync("api/analisis/pendientes")))
            Assert.Equal([propia, propia2], json.RootElement.GetProperty("paraDeclarar").EnumerateArray()
                .Select(p => p.GetProperty("detencionId").GetInt64()).OrderBy(x => x).ToArray());
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync($"api/detenciones/{propia}/declaracion")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync($"api/catalogos/tipos-falla")).StatusCode);
        // T-1143 (2c): en la tolerancia también ve las declaraciones de la línea de otros turnos (sólo lectura)
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync("api/analisis/declaradas-linea")).StatusCode);
        var declarada = await DeclararAsync(op, propia);
        Assert.True(declarada.StatusCode == HttpStatusCode.OK, await declarada.Content.ReadAsStringAsync());
        // Nada más: lo de otro turno (403) ni lo que no es de su turno (409, a inicio de turno)
        await FueraDelTurno(await DeclararAsync(op, ajena));
        await TurnoRequerido(await op.GetAsync("api/detenciones"));
        await TurnoRequerido(await op.PostAsJsonAsync("api/detenciones", Detencion(_linea1)));

        // Vencida la tolerancia (cerró hace 40 min): ya no declara
        using (var ctx = _api.NuevoContexto())
        {
            var t = await ctx.TurnosProduccion.SingleAsync(x => x.TurnoProduccionId == turno.TurnoProduccionId);
            t.FinReal = DateTimeOffset.UtcNow.AddMinutes(-40);
            await ctx.SaveChangesAsync();
        }
        await TurnoRequerido(await DeclararAsync(op, propia2));
        Assert.Equal(HttpStatusCode.NoContent, (await op.GetAsync("api/turnos-produccion/mio/tolerancia")).StatusCode);
    }

    [Fact]
    public async Task T1143_2a_ElObligadoVeSusPendientesDeOtrosTurnosYLasSinOperadorDeSusLineas_SoloVer()
    {
        var turno = (await AbrirAsync(OperA, _linea1)).Turno!;
        long delTurno, suyaAyer, sinOperador, sinOperadorOtraLinea, deOtro, noAsignada;
        int linea3;
        using (var ctx = _api.NuevoContexto())
        {
            linea3 = ctx.Lineas.OrderBy(l => l.Orden).Select(l => l.LineaId).Skip(2).First();
            var turnoId = ctx.TurnosProduccion.Single(t => t.TurnoProduccionId == turno.TurnoProduccionId).TurnoId;
            var ayer1 = ctx.TurnoProduccionId(_linea1, turnoId, turno.FechaProduccion.AddDays(-1));
            var ayer2 = ctx.TurnoProduccionId(_linea2, turnoId, turno.FechaProduccion.AddDays(-3));
            var ayer3 = ctx.TurnoProduccionId(linea3, turnoId, turno.FechaProduccion.AddDays(-1));
            var p0 = PendienteDeCamara("DET-2A-TURNO", _linea1, turno.TurnoProduccionId);
            var p1 = PendienteDeCamara("DET-2A-SUYA", _linea1, ayer1);
            p1.OperadorUsuarioId = OperA;
            var p2 = PendienteDeCamara("DET-2A-SINOP", _linea1, ayer1);
            var p3 = PendienteDeCamara("DET-2A-SINOP2", _linea2, ayer2);
            var p4 = PendienteDeCamara("DET-2A-OTRO", _linea1, ayer1);
            p4.OperadorUsuarioId = OperB;
            var p5 = PendienteDeCamara("DET-2A-L3", linea3, ayer3);
            ctx.Detenciones.AddRange(p0, p1, p2, p3, p4, p5);
            await ctx.SaveChangesAsync();
            (delTurno, suyaAyer, sinOperador, sinOperadorOtraLinea, deOtro, noAsignada) =
                (p0.DetencionId, p1.DetencionId, p2.DetencionId, p3.DetencionId, p4.DetencionId, p5.DetencionId);
        }

        var op = Operario(OperA);
        using (var json = JsonDocument.Parse(await op.GetStringAsync("api/analisis/pendientes")))
        {
            var raiz = json.RootElement;
            Assert.True(raiz.GetProperty("obligadoATurno").GetBoolean());
            // Las de su turno, como siempre (las declara)
            Assert.Equal([delTurno], raiz.GetProperty("paraDeclarar").EnumerateArray().Select(p => p.GetProperty("detencionId").GetInt64()).ToArray());
            // Las de otros turnos: las suyas y las sin operador de sus líneas (de la más vieja a la más nueva); ni la de otro
            // operador ni la de una línea que no es suya
            var otras = raiz.GetProperty("paraDeclararOtrosTurnos").EnumerateArray().ToList();
            Assert.Equal([sinOperadorOtraLinea, suyaAyer, sinOperador], otras.Select(p => p.GetProperty("detencionId").GetInt64()).ToArray());
            Assert.Equal([true, false, true], otras.Select(p => p.GetProperty("sinOperador").GetBoolean()).ToArray());
        }
        // El contador sigue siendo el de su turno
        using (var json = JsonDocument.Parse(await op.GetStringAsync("api/analisis/pendientes/conteo")))
            Assert.Equal(1, json.RootElement.GetProperty("total").GetInt32());

        // Sólo ver: abre la detención (modal de sólo lectura) pero no la declara
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync($"api/detenciones/{suyaAyer}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync($"api/detenciones/{sinOperador}")).StatusCode);
        await FueraDelTurno(await DeclararAsync(op, suyaAyer));
        await FueraDelTurno(await DeclararAsync(op, sinOperador));
        await FueraDelTurno(await op.GetAsync($"api/detenciones/{noAsignada}"));
        _ = deOtro;

        // Supervisor: sin cambios (no es obligado; ve todas las de sus líneas en la lista de siempre)
        using (var json = JsonDocument.Parse(await _api.Cliente("sup-2a", RolesSistema.Supervisor).GetStringAsync("api/analisis/pendientes")))
        {
            Assert.False(json.RootElement.GetProperty("obligadoATurno").GetBoolean());
            Assert.Empty(json.RootElement.GetProperty("paraDeclararOtrosTurnos").EnumerateArray());
            Assert.Equal(6, json.RootElement.GetProperty("paraDeclarar").GetArrayLength());
        }
    }

    [Fact]
    public async Task T1143_2c_DeclaracionesDeLaLineaDeOtrosTurnos_SoloLectura_SinQueElFiltroPiseLasFechas()
    {
        var turno = (await AbrirAsync(OperA, _linea1)).Turno!;
        long ayerL1, ayerL2, haceCuarenta, delTurno, pendienteAyer, otraLineaAjena;
        using (var ctx = _api.NuevoContexto())
        {
            var linea3 = ctx.Lineas.OrderBy(l => l.Orden).Select(l => l.LineaId).Skip(2).First();
            var turnoId = ctx.TurnosProduccion.Single(t => t.TurnoProduccionId == turno.TurnoProduccionId).TurnoId;
            var f = turno.FechaProduccion;
            ayerL1 = AgregarDetencion(ctx, _linea1, ctx.TurnoProduccionId(_linea1, turnoId, f.AddDays(-1)), "DET-2C-AYER-L1");
            ayerL2 = AgregarDetencion(ctx, _linea2, ctx.TurnoProduccionId(_linea2, turnoId, f.AddDays(-2)), "DET-2C-L2");
            haceCuarenta = AgregarDetencion(ctx, _linea1, ctx.TurnoProduccionId(_linea1, turnoId, f.AddDays(-40)), "DET-2C-VIEJA");
            delTurno = AgregarDetencion(ctx, _linea1, turno.TurnoProduccionId, "DET-2C-TURNO");
            otraLineaAjena = AgregarDetencion(ctx, linea3, ctx.TurnoProduccionId(linea3, turnoId, f.AddDays(-1)), "DET-2C-L3");
            var p = PendienteDeCamara("DET-2C-PEND", _linea1, ctx.TurnoProduccionId(_linea1, turnoId, f.AddDays(-1)));
            ctx.Detenciones.Add(p);
            var conOperador = await ctx.Detenciones.SingleAsync(d => d.DetencionId == ayerL1);
            conOperador.OperadorUsuarioId = OperB;
            conOperador.Descripcion = "Se cortó el film";
            await ctx.SaveChangesAsync();
            pendienteAyer = p.DetencionId;
        }
        var op = Operario(OperA);

        // Por defecto: últimos 30 días, declaradas, de sus líneas, sin las de su turno ni las pendientes
        using (var json = JsonDocument.Parse(await op.GetStringAsync("api/analisis/declaradas-linea")))
        {
            var raiz = json.RootElement;
            Assert.Equal(turno.FechaProduccion.AddDays(-30).ToString("yyyy-MM-dd"), raiz.GetProperty("desde").GetString());
            var items = raiz.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal([ayerL1, ayerL2], items.Select(i => i.GetProperty("detencionId").GetInt64()).ToArray());
            Assert.Equal("Se cortó el film", items[0].GetProperty("descripcion").GetString());
            Assert.Equal(OperB, items[0].GetProperty("operadorNombre").GetString());   // sin usuario en Identity: el id
            Assert.False(raiz.GetProperty("hayMas").GetBoolean());
        }

        // Con fechas más viejas: el filtro de turno obligatorio no las pisa (no se llaman fechaDesde/fechaHasta y la acción
        // no se ajusta al turno)
        var desde = turno.FechaProduccion.AddDays(-60).ToString("yyyy-MM-dd");
        var hasta = turno.FechaProduccion.AddDays(-35).ToString("yyyy-MM-dd");
        using (var json = JsonDocument.Parse(await op.GetStringAsync($"api/analisis/declaradas-linea?fechaInicio={desde}&fechaFin={hasta}")))
            Assert.Equal([haceCuarenta], json.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("detencionId").GetInt64()).ToArray());

        // Rango inválido: 400
        Assert.Equal(HttpStatusCode.BadRequest, (await op.GetAsync($"api/analisis/declaradas-linea?fechaInicio={hasta}&fechaFin={desde}")).StatusCode);

        // El código abre la detención (sólo lectura); no la puede tocar
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync($"api/detenciones/{ayerL1}")).StatusCode);
        await FueraDelTurno(await op.PutAsJsonAsync($"api/detenciones/{ayerL1}", new { descripcion = "x" }));
        _ = (delTurno, pendienteAyer, otraLineaAjena);
    }

    [Fact]
    public async Task PendienteDeCamara_DetalleListadoYPendientes_MuestranLosSegundosDetectados_SinTocarLosMinutosEfectivos()
    {
        var turno = (await AbrirAsync(OperA, _linea1)).Turno!;
        long id;
        using (var ctx = _api.NuevoContexto())
        {
            var p = PendienteDeCamara("DET-SEG-0001", _linea1, turno.TurnoProduccionId);
            p.FechaHoraArranqueDetectada = p.FechaHoraParada!.Value.AddMinutes(30);   // 18:30 → 19:00 = 30 min
            ctx.Detenciones.Add(p);
            await ctx.SaveChangesAsync();
            id = p.DetencionId;
        }
        var sup = _api.Cliente("sup-seg", RolesSistema.Supervisor);

        using (var json = JsonDocument.Parse(await sup.GetStringAsync($"api/detenciones/{id}")))
        {
            Assert.Equal(1800, json.RootElement.GetProperty("segundosDetectados").GetInt32());
            Assert.Equal(0, json.RootElement.GetProperty("minutosEfectivos").GetInt32());
            Assert.False(json.RootElement.GetProperty("paradaEnCurso").GetBoolean());
            Assert.Equal(JsonValueKind.String, json.RootElement.GetProperty("fechaHoraArranqueDetectada").ValueKind);
        }
        using (var json = JsonDocument.Parse(await sup.GetStringAsync($"api/detenciones?lineaId={_linea1}")))
        {
            var item = json.RootElement.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("detencionId").GetInt64() == id);
            Assert.Equal(1800, item.GetProperty("segundosDetectados").GetInt32());
        }
        using (var json = JsonDocument.Parse(await sup.GetStringAsync("api/analisis/pendientes")))
        {
            var item = json.RootElement.GetProperty("paraDeclarar").EnumerateArray().Single(i => i.GetProperty("detencionId").GetInt64() == id);
            Assert.Equal(1800, item.GetProperty("segundosDetectados").GetInt32());
            Assert.Equal(0, item.GetProperty("minutosEfectivos").GetInt32());
        }
        using (var json = JsonDocument.Parse(await sup.GetStringAsync($"api/detenciones/{id}/declaracion")))
            Assert.Equal(1800, json.RootElement.GetProperty("segundosDetectados").GetInt32());
    }

    [Fact]
    public async Task T1114_EntrarConOtroProducto_ValidaDesdeCuandoCorre_EnLaApi()
    {
        int a, b;
        using (var ctx = _api.NuevoContexto())
        {
            var pa = new ProductoMaestro { Codigo = "SH-A", Nombre = "SH A", CreadoPorUsuarioId = "admin", ModificadoPorUsuarioId = "admin" };
            var pb = new ProductoMaestro { Codigo = "SH-B", Nombre = "SH B", CreadoPorUsuarioId = "admin", ModificadoPorUsuarioId = "admin" };
            ctx.AddRange(pa, pb);
            await ctx.SaveChangesAsync();
            ctx.AddRange(
                new ParametroLineaProducto { LineaId = _linea1, ProductoMaestroId = pa.ProductoMaestroId, VigenteDesde = new DateOnly(2026, 1, 1), MangasObjetivoTurno = 1000 },
                new ParametroLineaProducto { LineaId = _linea1, ProductoMaestroId = pb.ProductoMaestroId, VigenteDesde = new DateOnly(2026, 1, 1), MangasObjetivoTurno = 2000 });
            await ctx.SaveChangesAsync();
            (a, b) = (pa.ProductoMaestroId, pb.ProductoMaestroId);
        }
        var cliente = Operario(OperA);
        Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId = _linea1, productoMaestroId = a })).StatusCode);

        var invalida = await cliente.PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId = _linea1, productoMaestroId = b, desdeProducto = "AYER" });
        Assert.Equal(HttpStatusCode.BadRequest, invalida.StatusCode);
        var texto = await invalida.Content.ReadAsStringAsync();
        Assert.Contains("DESDE_INVALIDA", texto);
        Assert.Contains("Hora del producto no válida", texto);

        var sinHora = await cliente.PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId = _linea1, productoMaestroId = b, desdeProducto = "HORA" });
        Assert.Contains("DESDE_HORA_REQUERIDA", await sinHora.Content.ReadAsStringAsync());

        var ok = await cliente.PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId = _linea1, productoMaestroId = b, desdeProducto = "AHORA" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var dto = (await ok.Content.ReadFromJsonAsync<AperturaTurnoProduccionDto>())!;
        Assert.Contains("Declarado al entrar", dto.ProductoDeclarado);
        Assert.Equal(b, dto.Turno!.ProductoActual!.ProductoMaestroId);
    }

    [Fact]
    public async Task EntrarSinProducto_400ProductoRequerido_SiLaLineaTieneProductosConObjetivo()
    {
        using (var ctx = _api.NuevoContexto())
        {
            var producto = new ProductoMaestro { Codigo = "SH-API", Nombre = "SH API", CreadoPorUsuarioId = "admin", ModificadoPorUsuarioId = "admin" };
            ctx.Add(producto);
            await ctx.SaveChangesAsync();
            ctx.Add(new ParametroLineaProducto { LineaId = _linea1, ProductoMaestroId = producto.ProductoMaestroId, VigenteDesde = new DateOnly(2026, 1, 1), MangasObjetivoTurno = 1000 });
            await ctx.SaveChangesAsync();
        }
        var r = await Operario(OperA).PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId = _linea1 });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var texto = await r.Content.ReadAsStringAsync();
        Assert.Contains("PRODUCTO_REQUERIDO", texto);
        Assert.Contains("Producto requerido", texto);
        // La línea 2 no tiene productos con objetivo: entra igual, con la alerta
        var sinObjetivos = await AbrirAsync(OperA, _linea2);
        Assert.Contains("no tiene objetivos cargados", sinObjetivos.Alerta);
    }

    [Fact]
    public async Task UnOperarioNoTieneDosTurnosAbiertos_YElRelevoNoSuperpone()
    {
        await AbrirAsync(OperA, _linea1);

        // Con el turno de la línea 1 abierto, no puede abrir el de la línea 2
        var otro = await Operario(OperA).PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId = _linea2 });
        Assert.Equal(HttpStatusCode.Conflict, otro.StatusCode);
        Assert.Contains("Ya tenés abierto", await otro.Content.ReadAsStringAsync());
        var propuesta = await Operario(OperA).GetFromJsonAsync<PropuestaTurnoProduccionDto>("api/turnos-produccion/propuesta");
        Assert.False(propuesta!.Lineas.Single(l => l.LineaId == _linea2).PuedeTomar);

        // B lo releva: A queda sin turno (bloqueado) y un solo operador vigente, sin superposición
        var relevo = await AbrirAsync(OperB, _linea1, relevar: true);
        Assert.Equal(OperA, relevo.ReemplazadoUsuarioId);
        await TurnoRequerido(await Operario(OperA).GetAsync("api/detenciones"));
        Assert.Equal(HttpStatusCode.OK, (await Operario(OperB).GetAsync("api/detenciones")).StatusCode);
        using (var ctx = _api.NuevoContexto())
        {
            var tramos = await ctx.Set<TurnoProduccionOperador>()
                .Where(o => o.TurnoProduccionId == relevo.Turno!.TurnoProduccionId && o.AnuladoPorId == null)
                .OrderBy(o => o.TurnoProduccionOperadorId).ToListAsync();
            Assert.Equal(2, tramos.Count);
            Assert.Single(tramos, t => t.Hasta == null);
            Assert.Equal(tramos[1].Desde, tramos[0].Hasta);
        }

        // Relevado en la línea 1, ya puede abrir la línea 2
        await AbrirAsync(OperA, _linea2);

        // B no está habilitado en la línea 2: no la puede abrir
        var b2 = await Operario(OperB).PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId = _linea2 });
        Assert.Equal(HttpStatusCode.Forbidden, b2.StatusCode);
    }

    [Fact]
    public async Task AltaDeUsuario_RolObligadoPideLineas_LasCreaComoHabilitacion_YElNoObligadoNo()
    {
        var admin = _api.Cliente("usr-admin", RolesSistema.Administrador);

        var sinLineas = await admin.PostAsJsonAsync("api/usuarios", Usuario("op.nuevo", RolesSistema.Operario, []));
        Assert.Equal(HttpStatusCode.BadRequest, sinLineas.StatusCode);
        Assert.Contains("obligado a turno", await sinLineas.Content.ReadAsStringAsync());

        var inexistente = await admin.PostAsJsonAsync("api/usuarios", Usuario("op.nuevo", RolesSistema.Operario, [999_999]));
        Assert.Equal(HttpStatusCode.BadRequest, inexistente.StatusCode);

        var conLineas = await admin.PostAsJsonAsync("api/usuarios", Usuario("op.nuevo", RolesSistema.Operario, [_linea1, _linea2, _linea1]));
        Assert.True(conLineas.StatusCode == HttpStatusCode.Created, await conLineas.Content.ReadAsStringAsync());
        using (var ctx = _api.NuevoContexto())
        {
            var id = ctx.Users.Single(u => u.UserName == "op.nuevo").Id;
            Assert.Equal(new[] { _linea1, _linea2 }.OrderBy(x => x), ctx.OperadoresLinea.Where(o => o.UsuarioId == id).Select(o => o.LineaId).OrderBy(x => x).ToList());
        }

        var supervisor = await admin.PostAsJsonAsync("api/usuarios", Usuario("sup.nuevo", RolesSistema.Supervisor, []));
        Assert.True(supervisor.StatusCode == HttpStatusCode.Created, await supervisor.Content.ReadAsStringAsync());

        var obligados = await admin.GetFromJsonAsync<List<string>>("api/usuarios/roles-obligados-turno");
        Assert.Equal([RolesSistema.Operario], obligados);
    }

    private static object Usuario(string nombre, string rol, int[] lineas) => new
    {
        userName = nombre,
        email = nombre + "@psag.test",
        nombreCompleto = nombre,
        password = "Clave123!",
        roles = new[] { rol },
        lineasAsignadas = lineas
    };

    private static long AgregarDetencion(Infrastructure.Data.MantenimientoDbContext ctx, int lineaId, long turnoProduccionId, string codigo)
    {
        var d = new Detencion
        {
            Codigo = codigo,
            LineaId = lineaId,
            TurnoProduccionId = turnoProduccionId,
            MinutosDeclarados = 5,
            MinutosEfectivos = 5,
            OrigenTiempo = OrigenTiempo.DECLARADO,
            Descripcion = "Otro turno",
            EstadoActual = EstadoDetencion.REGISTRADA,
            CreadoPorUsuarioId = "admin",
            ModificadoPorUsuarioId = "admin"
        };
        ctx.Detenciones.Add(d);
        ctx.SaveChanges();
        return d.DetencionId;
    }
}
