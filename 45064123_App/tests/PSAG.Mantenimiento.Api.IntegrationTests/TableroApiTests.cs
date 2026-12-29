using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Domain.Common;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Api.IntegrationTests;

/// <summary>
/// T-770 · GET api/tablero/turno con la API entera (WebApplicationFactory) contra SQLite o SQL Server: el operario
/// (obligado a turno) ve SOLO su turno aunque pida otra línea; las paradas de cámara se separan en detenciones reales
/// (superan el umbral) y microcortes; pendientes de declarar y detenciones son las del turno; último dato y "sin datos"
/// de la cámara. El supervisor lo ve por línea en sólo lectura; sin permiso 403; el obligado sin turno 409.
/// Iteración 2: modo gerencial por turnoProduccionId (permiso PRODUCCION.TABLERO_GERENCIAL y alcance por línea), los 4
/// bloques de Ferretti en la respuesta, y el operador no puede pedir otro turno.
/// </summary>
[Collection(ColeccionBaseDeDatos.Nombre)]
public sealed class TableroApiTests : IDisposable
{
    private const string Oper = "oper-tab";

    private readonly BaseDePrueba _base;
    private readonly ApiDePrueba _api;
    private readonly int _linea1;
    private readonly int _linea2;
    private readonly int _linea3;

    public TableroApiTests()
    {
        _base = BaseDePrueba.Crear();
        _api = new ApiDePrueba(_base);
        _ = _api.Server;   // semilla: roles, permisos (con PRODUCCION.TABLERO), líneas y turnos

        using var ctx = _api.NuevoContexto();
        var lineas = ctx.Lineas.OrderBy(l => l.Orden).Select(l => l.LineaId).Take(3).ToList();
        (_linea1, _linea2, _linea3) = (lineas[0], lineas[1], lineas[2]);
        ctx.OperadoresLinea.AddRange(
            new OperadorLinea { UsuarioId = Oper, LineaId = _linea1, FechaAsignacion = DateTimeOffset.UtcNow.AddDays(-1), AsignadoPorUsuarioId = "admin" },
            new OperadorLinea { UsuarioId = Oper, LineaId = _linea2, FechaAsignacion = DateTimeOffset.UtcNow.AddDays(-1), AsignadoPorUsuarioId = "admin" });
        ctx.SaveChanges();
    }

    public void Dispose()
    {
        _api.Dispose();
        _base.Dispose();
    }

    private HttpClient Operario() => _api.Cliente(Oper, RolesSistema.Operario);

    private async Task<TurnoProduccionDto> AbrirAsync()
    {
        var r = await Operario().PostAsJsonAsync("api/turnos-produccion/abrir", new { lineaId = _linea1 });
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<AperturaTurnoProduccionDto>())!.Turno!;
    }

    /// <summary>Cámara oficial de mangas de la línea 1, con paradas, minutos y detenciones del turno (y de otro turno).</summary>
    private void CargarDatos(long turnoProduccionId)
    {
        using var ctx = _api.NuevoContexto();
        var tp = ctx.TurnosProduccion.Single(t => t.TurnoProduccionId == turnoProduccionId);
        var ahora = DateTimeOffset.UtcNow;
        var camara = new Camara
        {
            LineaId = _linea1, Codigo = "TAB-CAM10", Nombre = "Cámara tablero", Cuenta = true,
            Magnitud = MagnitudProduccion.Mangas, MetodoDeteccion = MetodoDeteccionCamara.Pasos, CantidadCarriles = 1,
            DetectaParadas = true, CreaDetenciones = true, UmbralDetencionSegundos = 300, CuentaProduccionOficial = true,
            Habilitada = true, UltimoDatoRecibido = ahora.AddMinutes(-10), CreadoPorUsuarioId = "admin", ModificadoPorUsuarioId = "admin"
        };
        ctx.Camaras.Add(camara);
        ctx.SaveChanges();

        var minuto = new DateTimeOffset(ahora.Year, ahora.Month, ahora.Day, ahora.Hour, ahora.Minute, 0, TimeSpan.Zero);
        if (minuto < tp.InicioProgramado)
            minuto = tp.InicioProgramado;
        ctx.ConteosCamaraMinuto.Add(new ConteoCamaraMinuto
        {
            Minuto = minuto, CamaraId = camara.CamaraId, TurnoProduccionId = turnoProduccionId, Carril = 1, Cantidad = 42,
            SegundosMarcha = 60, Estado = EstadoCarrilCamara.MARCHA, FechaHoraCreacion = ahora
        });

        var inicio = ahora.AddMinutes(-30);
        ctx.ParadasCamara.AddRange(
            Parada(camara.CamaraId, turnoProduccionId, inicio, 6 * 60, "TAB-1", supera: true),
            Parada(camara.CamaraId, turnoProduccionId, inicio.AddMinutes(10), 40, "TAB-2", supera: false),
            Parada(camara.CamaraId, turnoProduccionId, inicio.AddMinutes(12), 70, "TAB-3", supera: false));

        var otroTurno = ctx.TurnoProduccionId(_linea2, tp.TurnoId, tp.FechaProduccion.AddDays(-1));
        ctx.Detenciones.AddRange(
            new Detencion
            {
                Codigo = "DET-TAB-PEND", LineaId = _linea1, TurnoProduccionId = turnoProduccionId, FechaHoraParada = inicio,
                OrigenTiempo = OrigenTiempo.CALCULADO, MinutosEfectivos = 0, Descripcion = string.Empty,
                EstadoActual = EstadoDetencion.PENDIENTE_JUSTIFICACION, OrigenRegistro = OrigenRegistroDetencion.CAMARA,
                IdentificadorParadaCamara = "TAB-1", CamaraId = camara.CamaraId, CreadoPorUsuarioId = "SISTEMA", ModificadoPorUsuarioId = "SISTEMA"
            },
            Registrada("DET-TAB-REG", _linea1, turnoProduccionId, 12),
            Registrada("DET-TAB-OTRO", _linea2, otroTurno, 30));
        ctx.SaveChanges();
    }

    private static ParadaCamara Parada(int camaraId, long turno, DateTimeOffset inicio, int segundos, string id, bool supera) => new()
    {
        CamaraId = camaraId, TurnoProduccionId = turno, FechaHoraInicio = inicio, FechaHoraFin = inicio.AddSeconds(segundos),
        DuracionSegundos = segundos, Tipo = TipoParadaCamara.PARADA, Carriles = "1", IdentificadorExterno = id,
        UmbralSegundos = 300, SuperaUmbral = supera, FechaHoraCreacion = DateTimeOffset.UtcNow
    };

    private static Detencion Registrada(string codigo, int lineaId, long turno, int minutos) => new()
    {
        Codigo = codigo, LineaId = lineaId, TurnoProduccionId = turno, MinutosDeclarados = minutos, MinutosEfectivos = minutos,
        OrigenTiempo = OrigenTiempo.DECLARADO, Descripcion = "Prueba T-770", EstadoActual = EstadoDetencion.REGISTRADA,
        CreadoPorUsuarioId = "admin", ModificadoPorUsuarioId = "admin"
    };

    [Fact]
    public async Task Operario_VeSoloSuTurno_ConRealesSeparadasDeMicrocortes_YPendientes()
    {
        var turno = await AbrirAsync();
        CargarDatos(turno.TurnoProduccionId);

        // Aunque pida otra línea, el filtro de turno obligatorio lo deja en la suya
        foreach (var url in new[] { "api/tablero/turno", $"api/tablero/turno?lineaId={_linea2}" })
        {
            var r = await Operario().GetAsync(url);
            Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
            var t = (await r.Content.ReadFromJsonAsync<TableroTurnoDto>())!;

            Assert.Equal(turno.TurnoProduccionId, t.TurnoProduccionId);
            Assert.Equal(_linea1, t.LineaId);
            Assert.False(t.SoloLectura);
            Assert.True(t.Abierto);
            Assert.Equal(turno.TurnoProduccionId, t.Indicadores.TurnoProduccionId);
            Assert.Equal(Oper, t.OperadorUsuarioId);

            // Reales (superan el umbral) vs. microcortes
            Assert.Equal(1, t.DetencionesReales.Cantidad);
            Assert.Equal(360, t.DetencionesReales.Segundos);
            Assert.Equal(6, t.DetencionesReales.Minutos);
            Assert.All(t.DetencionesReales.Items, p => Assert.True(p.SuperaUmbral));
            Assert.Equal(2, t.Microcortes.Cantidad);
            Assert.Equal(110, t.Microcortes.Segundos);
            Assert.All(t.Microcortes.Items, p => Assert.False(p.SuperaUmbral));
            Assert.Contains("DET-TAB-PEND", t.DetencionesReales.Items.Single().CodigosDetencion);

            // Detenciones y pendientes: sólo las del turno
            Assert.Equal(["DET-TAB-PEND", "DET-TAB-REG"], t.Detenciones.Select(d => d.Codigo).OrderBy(c => c));
            var pendiente = Assert.Single(t.PendientesDeclarar);
            Assert.Equal("DET-TAB-PEND", pendiente.Codigo);
            Assert.Equal("TAB-CAM10", pendiente.CamaraCodigo);
            Assert.Equal(12, t.Indicadores.MinutosParadaQueCuentan);   // la pendiente cuenta con 0 hasta declararla

            // Cámara: último dato hace 10 min con el turno abierto = sin datos
            Assert.True(t.Camara.TieneCamara);
            Assert.NotNull(t.Camara.UltimoDato);
            Assert.True(t.Camara.SinDatos);
            Assert.InRange(t.Camara.MinutosDesdeUltimoDato!.Value, 9, 11);

            // Mangas por hora: la hora en curso tiene el minuto de la cámara
            Assert.NotEmpty(t.MangasPorHora);
            Assert.Equal(42, t.MangasPorHora.Sum(h => h.Real));
            Assert.Single(t.MangasPorHora, h => h.EnCurso);
        }
    }

    [Fact]
    public async Task Supervisor_LoVePorLineaEnSoloLectura_SinPermisoNo_YElObligadoSinTurno409()
    {
        // Obligado sin turno: 409 (como todo lo de negocio)
        var sinTurno = await Operario().GetAsync("api/tablero/turno");
        Assert.Equal(HttpStatusCode.Conflict, sinTurno.StatusCode);
        Assert.Contains("TURNO_REQUERIDO", await sinTurno.Content.ReadAsStringAsync());

        var turno = await AbrirAsync();
        var sup = _api.Cliente("sup-tab", RolesSistema.Supervisor);

        Assert.Equal(HttpStatusCode.BadRequest, (await sup.GetAsync("api/tablero/turno")).StatusCode);
        var r = await sup.GetAsync($"api/tablero/turno?lineaId={_linea1}");
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        var t = (await r.Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.Equal(turno.TurnoProduccionId, t.TurnoProduccionId);
        Assert.True(t.SoloLectura);
        Assert.False(t.Camara.TieneCamara);
        Assert.False(t.Camara.SinDatos);

        // Línea sin turno en curso: 204
        Assert.Equal(HttpStatusCode.NoContent, (await sup.GetAsync($"api/tablero/turno?lineaId={_linea3}")).StatusCode);

        // Mantenimiento no tiene VER del tablero ni del gerencial en la matriz migrada: 403 "Sin permiso".
        // (Gerencia y administrador tienen el gerencial desde la iteración 2: ver Gerencial_*.)
        var prohibido = await _api.Cliente("usr-mant", RolesSistema.Mantenimiento).GetAsync($"api/tablero/turno?lineaId={_linea1}");
        Assert.Equal(HttpStatusCode.Forbidden, prohibido.StatusCode);
        Assert.Contains("Sin permiso", await prohibido.Content.ReadAsStringAsync());
    }

    private void AsignarLineas(string usuario, params int[] lineas)
    {
        using var ctx = _api.NuevoContexto();
        foreach (var l in lineas)
            ctx.OperadoresLinea.Add(new OperadorLinea { UsuarioId = usuario, LineaId = l, FechaAsignacion = DateTimeOffset.UtcNow.AddDays(-1), AsignadoPorUsuarioId = "admin" });
        ctx.SaveChanges();
    }

    [Fact]
    public async Task Gerencial_CualquierTurnoPorId_SoloLectura_ConPermisoYAlcance_YLosCuatroBloques()
    {
        var turno = await AbrirAsync();
        CargarDatos(turno.TurnoProduccionId);
        long cerrado;
        using (var ctx = _api.NuevoContexto())
        {
            var tp = ctx.TurnosProduccion.Single(t => t.TurnoProduccionId == turno.TurnoProduccionId);
            cerrado = ctx.TurnoProduccionId(_linea2, tp.TurnoId, tp.FechaProduccion.AddDays(-1));   // CERRADO, del día anterior
        }

        // Gerencia y administrador: cualquier turno (en curso o cerrado), sólo lectura, con los 4 indicadores
        foreach (var rol in new[] { RolesSistema.Gerencia, RolesSistema.Administrador })
        {
            var cliente = _api.Cliente("ger-" + rol, rol);
            var r = await cliente.GetAsync($"api/tablero/turno?turnoProduccionId={turno.TurnoProduccionId}");
            Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
            var t = (await r.Content.ReadFromJsonAsync<TableroTurnoDto>())!;
            Assert.Equal(turno.TurnoProduccionId, t.TurnoProduccionId);
            Assert.True(t.SoloLectura);
            Assert.True(t.Abierto);
            Assert.Equal(65m, t.Eficiencia.UmbralRojo);
            Assert.Equal("SIN_DATOS", t.Produccion.Bolsones.Estado);          // sin cámara de bolsones: nunca 0 %
            Assert.NotEmpty(t.Velocidad.MetrosPorMinuto);
            // T-1143 (P4): el turno se abrió sin producto: la velocidad va en mangas/min de corrida, sin referencia.
            // T-1216: sin producto no hay velocidad esperada (ni raya): Referencia 0 y dice por qué.
            Assert.True(t.Velocidad.SinProducto);
            Assert.Equal((0m, VelocidadTableroDto.UnidadMangas), (t.Velocidad.Referencia, t.Velocidad.Unidad));
            Assert.Equal(("sin producto", (string?)null), (t.Velocidad.ReferenciaFalta, t.Velocidad.ReferenciaCuenta));
            Assert.Empty(t.Velocidad.Tramos);
            Assert.True(t.Eficiencia.SinProducto);
            var sinDeclarar = t.DetencionesPorTipo.Barras.Single(b => b.SinDeclarar);
            Assert.Equal(1, sinDeclarar.Cantidad);
            Assert.InRange(t.DetencionesPorTipo.MinutosPendientes, 29, 31); // parada de cámara hace 30 min, sigue parada
            Assert.Equal(t.DetencionesPorTipo.MinutosPendientes + 12, t.DetencionesPorTipo.MinutosTotal);

            var c = await cliente.GetAsync($"api/tablero/turno?turnoProduccionId={cerrado}");
            Assert.True(c.StatusCode == HttpStatusCode.OK, await c.Content.ReadAsStringAsync());
            var tc = (await c.Content.ReadFromJsonAsync<TableroTurnoDto>())!;
            Assert.False(tc.Abierto);
            Assert.Equal(_linea2, tc.LineaId);
            Assert.Equal(30, tc.DetencionesPorTipo.MinutosTotal);

            Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync("api/tablero/turno?turnoProduccionId=999999")).StatusCode);
        }

        // Supervisor: alcance de T-802. Con la línea 2 asignada no ve la 1; sin líneas asignadas, todas.
        AsignarLineas("sup-l2", _linea2);
        var supL2 = _api.Cliente("sup-l2", RolesSistema.Supervisor);
        Assert.Equal(HttpStatusCode.Forbidden, (await supL2.GetAsync($"api/tablero/turno?turnoProduccionId={turno.TurnoProduccionId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await supL2.GetAsync($"api/tablero/turno?lineaId={_linea1}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await supL2.GetAsync($"api/tablero/turno?turnoProduccionId={cerrado}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _api.Cliente("sup-todas", RolesSistema.Supervisor)
            .GetAsync($"api/tablero/turno?turnoProduccionId={turno.TurnoProduccionId}")).StatusCode);

        // Mantenimiento: sin el permiso gerencial
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Cliente("mant-ger", RolesSistema.Mantenimiento)
            .GetAsync($"api/tablero/turno?turnoProduccionId={turno.TurnoProduccionId}")).StatusCode);
    }

    /// <summary>
    /// T-1143 · N2: en el gerencial (sólo lectura) el administrador y el supervisor pueden declarar las pendientes desde el
    /// modal (PuedeDeclarar); gerencia no (no tiene Alta de detenciones). El operador en su turno, siempre. Y el admin
    /// declara de verdad una pendiente de otro turno (no está obligado a turno).
    /// </summary>
    [Fact]
    public async Task T1143_N2_Gerencial_AdminYSupervisorPuedenDeclarar_GerenciaNo_YElAdminDeclara()
    {
        var turno = await AbrirAsync();
        CargarDatos(turno.TurnoProduccionId);

        foreach (var (rol, puede) in new[] { (RolesSistema.Administrador, true), (RolesSistema.Supervisor, true), (RolesSistema.Gerencia, false) })
        {
            var r = await _api.Cliente("n2-" + rol, rol).GetAsync($"api/tablero/turno?turnoProduccionId={turno.TurnoProduccionId}");
            Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
            var t = (await r.Content.ReadFromJsonAsync<TableroTurnoDto>())!;
            Assert.True(t.SoloLectura);
            Assert.True(puede == t.PuedeDeclarar, $"{rol}: PuedeDeclarar = {t.PuedeDeclarar}");
        }
        // Supervisor por línea (tablero de línea, sólo lectura): también puede.
        var porLinea = (await (await _api.Cliente("n2-sup-linea", RolesSistema.Supervisor).GetAsync($"api/tablero/turno?lineaId={_linea1}"))
            .Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.True(porLinea.SoloLectura && porLinea.PuedeDeclarar);
        // El operador en su turno: carga habilitada.
        var propio = (await (await Operario().GetAsync("api/tablero/turno")).Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.True(!propio.SoloLectura && propio.PuedeDeclarar);

        // El admin declara la pendiente desde el gerencial (el mismo endpoint que usa el modal).
        var admin = _api.Cliente("n2-admin-decl", RolesSistema.Administrador);
        var pendiente = Assert.Single(propio.PendientesDeclarar);
        var dec = await admin.GetFromJsonAsync<System.Text.Json.Nodes.JsonObject>($"api/detenciones/{pendiente.DetencionId}/declaracion");
        var rowVersion = dec!["rowVersion"]!.GetValue<string>();
        int tipo;
        using (var ctx = _api.NuevoContexto())
            tipo = ctx.TiposFalla.Where(x => x.Activo).OrderBy(x => x.Orden).Select(x => x.TipoFallaId).First();
        var post = await admin.PostAsJsonAsync($"api/detenciones/{pendiente.DetencionId}/declarar", new
        {
            tipoFallaId = tipo, descripcion = "Declarada por el admin desde el gerencial (T-1143 N2)", minutosDeclarados = 6, rowVersion
        });
        Assert.True(post.IsSuccessStatusCode, await post.Content.ReadAsStringAsync());
        var despues = (await (await admin.GetAsync($"api/tablero/turno?turnoProduccionId={turno.TurnoProduccionId}"))
            .Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.Empty(despues.PendientesDeclarar);
    }

    /// <summary>
    /// T-1143 (2d rehecho): turno de la línea 1 abierto por el operario; ayer, un turno CERRADO de la línea 2 (suya) y de la
    /// línea 3 (no suya).
    /// </summary>
    private async Task<(TurnoProduccionDto Turno, DateOnly Fecha, long AyerL2, long AyerL3)> SuTurnoYLosDeAyerAsync()
    {
        var turno = await AbrirAsync();
        using var ctx = _api.NuevoContexto();
        var tp = ctx.TurnosProduccion.Single(t => t.TurnoProduccionId == turno.TurnoProduccionId);
        var ayerL2 = ctx.TurnoProduccionId(_linea2, tp.TurnoId, tp.FechaProduccion.AddDays(-1));
        var ayerL3 = ctx.TurnoProduccionId(_linea3, tp.TurnoId, tp.FechaProduccion.AddDays(-1));
        return (turno, tp.FechaProduccion, ayerL2, ayerL3);
    }

    /// <summary>
    /// T-1143 (2d rehecho): el obligado (OPERARIO, ObligadoATurno = 1) con SÓLO VER del tablero del turno (la matriz
    /// migrada: sin el gerencial) usa "Ver otro turno": lista los turnos de una fecha anterior de SUS líneas y abre un turno
    /// cerrado en sólo lectura y sin declarar; otra línea 403; su turno, editable. El filtro de turno obligatorio no le pisa
    /// fecha, línea ni turno.
    /// </summary>
    [Fact]
    public async Task T1143_2d_ObligadoConSoloElTablero_VeOtrosTurnosDeSusLineas_SoloLectura()
    {
        var (turno, fecha, ayerL2, ayerL3) = await SuTurnoYLosDeAyerAsync();
        var op = Operario();

        // Lista: la fecha que pide (no la de su turno) y SÓLO sus líneas
        var r = await op.GetAsync($"api/tablero/turnos?fecha={fecha.AddDays(-1):yyyy-MM-dd}");
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        var lista = (await r.Content.ReadFromJsonAsync<TurnosTableroDto>())!;
        Assert.Equal(fecha.AddDays(-1), lista.Fecha);
        Assert.Equal([_linea1, _linea2], lista.Lineas.Select(l => l.LineaId).OrderBy(x => x).ToArray());
        Assert.Contains(lista.Turnos, t => t.TurnoProduccionId == ayerL2 && !t.Abierto);
        Assert.DoesNotContain(lista.Turnos, t => t.TurnoProduccionId == ayerL3);

        // Turno cerrado de su línea: sólo lectura, sin declarar (el filtro no le cambia el turnoProduccionId por el suyo)
        var o = await op.GetAsync($"api/tablero/turno?turnoProduccionId={ayerL2}");
        Assert.True(o.StatusCode == HttpStatusCode.OK, await o.Content.ReadAsStringAsync());
        var otro = (await o.Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.Equal(ayerL2, otro.TurnoProduccionId);
        Assert.Equal(_linea2, otro.LineaId);
        Assert.Equal(fecha.AddDays(-1), otro.FechaProduccion);
        Assert.False(otro.Abierto);
        Assert.True(otro.SoloLectura);
        Assert.False(otro.PuedeDeclarar);

        // Otra línea: 403; inexistente: 404
        var ajeno = await op.GetAsync($"api/tablero/turno?turnoProduccionId={ayerL3}");
        Assert.Equal(HttpStatusCode.Forbidden, ajeno.StatusCode);
        Assert.Contains("Línea no asignada", await ajeno.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await op.GetAsync("api/tablero/turno?turnoProduccionId=999999")).StatusCode);

        // Su turno ("Volver a mi turno"), editable; pedir otra línea por lineaId no le cambia nada
        foreach (var url in new[] { "api/tablero/turno", $"api/tablero/turno?turnoProduccionId={turno.TurnoProduccionId}", $"api/tablero/turno?lineaId={_linea3}" })
        {
            var propio = (await (await op.GetAsync(url)).Content.ReadFromJsonAsync<TableroTurnoDto>())!;
            Assert.Equal(turno.TurnoProduccionId, propio.TurnoProduccionId);
            Assert.False(propio.SoloLectura);
            Assert.True(propio.PuedeDeclarar);
        }

        // El resto sigue atado a su turno (el filtro le fija la línea): no se abrió nada más
        Assert.Equal(HttpStatusCode.Forbidden, (await op.PostAsJsonAsync($"api/turnos-produccion/{ayerL2}/cerrar", new { })).StatusCode);
    }

    /// <summary>
    /// T-1143 (2d rehecho) · Decisión: en la TOLERANCIA de su turno (el turno de máquina cerró, todavía puede declarar) el
    /// obligado también ve en sólo lectura los turnos de sus líneas ([PermitidoEnTolerancia(SoloLectura)]); sin pedir otro,
    /// el turno que terminó. Vencida la tolerancia (sin turno), 409 como siempre.
    /// </summary>
    [Fact]
    public async Task T1143_2d_ObligadoEnLaTolerancia_VeSusLineasEnSoloLectura_SinTurno409()
    {
        var (turno, fecha, ayerL2, ayerL3) = await SuTurnoYLosDeAyerAsync();
        using (var ctx = _api.NuevoContexto())
        {
            var t = await ctx.TurnosProduccion.SingleAsync(x => x.TurnoProduccionId == turno.TurnoProduccionId);
            t.Estado = EstadoTurnoProduccion.CERRADO_AUTOMATICO;
            t.FinReal = DateTimeOffset.UtcNow.AddMinutes(-10);   // tolerancia de la semilla: 30
            await ctx.SaveChangesAsync();
        }
        var op = Operario();
        Assert.Equal(HttpStatusCode.NoContent, (await op.GetAsync("api/turnos-produccion/mio")).StatusCode);

        var r = await op.GetAsync($"api/tablero/turnos?fecha={fecha.AddDays(-1):yyyy-MM-dd}");
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        var lista = (await r.Content.ReadFromJsonAsync<TurnosTableroDto>())!;
        Assert.Equal(fecha.AddDays(-1), lista.Fecha);
        Assert.Equal([_linea1, _linea2], lista.Lineas.Select(l => l.LineaId).OrderBy(x => x).ToArray());

        var o = await op.GetAsync($"api/tablero/turno?turnoProduccionId={ayerL2}");
        Assert.True(o.StatusCode == HttpStatusCode.OK, await o.Content.ReadAsStringAsync());
        var otro = (await o.Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.Equal(ayerL2, otro.TurnoProduccionId);
        Assert.True(otro.SoloLectura);
        Assert.False(otro.PuedeDeclarar);
        Assert.Equal(HttpStatusCode.Forbidden, (await op.GetAsync($"api/tablero/turno?turnoProduccionId={ayerL3}")).StatusCode);

        // Sin pedir otro: el turno que terminó (el de su tolerancia, donde todavía declara)
        var suyo = (await (await op.GetAsync("api/tablero/turno")).Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.Equal(turno.TurnoProduccionId, suyo.TurnoProduccionId);
        Assert.False(suyo.Abierto);

        // Vencida la tolerancia: sin turno → 409 (sólo Inicio de turno)
        using (var ctx = _api.NuevoContexto())
        {
            var t = await ctx.TurnosProduccion.SingleAsync(x => x.TurnoProduccionId == turno.TurnoProduccionId);
            t.FinReal = DateTimeOffset.UtcNow.AddMinutes(-40);
            await ctx.SaveChangesAsync();
        }
        foreach (var url in new[] { "api/tablero/turnos", $"api/tablero/turno?turnoProduccionId={ayerL2}", "api/tablero/turno" })
        {
            var sinTurno = await op.GetAsync(url);
            Assert.Equal(HttpStatusCode.Conflict, sinTurno.StatusCode);
            Assert.Contains("TURNO_REQUERIDO", await sinTurno.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task T1143_2d_ObligadoSinTurno_409EnLaListaYEnOtroTurno()
    {
        long ayerL2;
        using (var ctx = _api.NuevoContexto())
        {
            var turnoId = ctx.Turnos.OrderBy(t => t.TurnoId).Select(t => t.TurnoId).First();
            ayerL2 = ctx.TurnoProduccionId(_linea2, turnoId, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1));
        }
        foreach (var url in new[] { "api/tablero/turnos", $"api/tablero/turno?turnoProduccionId={ayerL2}" })
        {
            var r = await Operario().GetAsync(url);
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Contains("TURNO_REQUERIDO", await r.Content.ReadAsStringAsync());
        }
    }

    /// <summary>Cambia VER de una opción para un rol (Configuración → Roles y permisos, como en producción).</summary>
    private async Task CambiarVerAsync(string rol, string opcion, bool ver)
    {
        var admin = _api.Cliente("admin-2d", RolesSistema.Administrador);
        var config = await admin.GetFromJsonAsync<PSAG.Mantenimiento.Application.DTOs.Permisos.ConfiguracionPermisosDto>("api/permisos/roles");
        var dto = config!.Roles.Single(r => r.Nombre == rol);
        var permisos = dto.Permisos.Where(p => p.Codigo != opcion).ToList();
        if (ver)
            permisos.Add(PSAG.Mantenimiento.Application.DTOs.Permisos.PermisoOpcionDto.De(opcion, PSAG.Mantenimiento.Domain.Permisos.AccionPermiso.Ver));
        var r = await admin.PutAsJsonAsync($"api/permisos/roles/{dto.RoleId}", new PSAG.Mantenimiento.Application.DTOs.Permisos.GuardarPermisosRolRequest
        {
            ObligadoATurno = dto.ObligadoATurno, Descripcion = dto.Descripcion, Permisos = permisos
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// T-1143 (2d rehecho): el supervisor con el gerencial, sin cambios (regla de T-802: sin líneas asignadas, todas). Decisión:
    /// quien no es obligado y tiene SÓLO el tablero del turno (sin el gerencial), ve otros turnos de SUS líneas asignadas.
    /// </summary>
    [Fact]
    public async Task T1143_2d_SupervisorConGerencialSinCambios_ConSoloElTablero_SusLineas()
    {
        var (_, fecha, ayerL2, ayerL3) = await SuTurnoYLosDeAyerAsync();
        var dia = $"api/tablero/turnos?fecha={fecha.AddDays(-1):yyyy-MM-dd}";

        var sup = _api.Cliente("sup-2d", RolesSistema.Supervisor);
        var todas = (await sup.GetFromJsonAsync<TurnosTableroDto>(dia))!;
        Assert.Contains(todas.Lineas, l => l.LineaId == _linea3);
        Assert.Contains(todas.Turnos, t => t.TurnoProduccionId == ayerL3);
        Assert.Equal(HttpStatusCode.OK, (await sup.GetAsync($"api/tablero/turno?turnoProduccionId={ayerL3}")).StatusCode);

        // Sin el gerencial (sólo "Tablero del turno"): sus líneas asignadas
        await CambiarVerAsync(RolesSistema.Supervisor, PSAG.Mantenimiento.Domain.Permisos.Opciones.ProduccionTableroGerencial, ver: false);
        AsignarLineas("sup-2d-l2", _linea2);
        var supL2 = _api.Cliente("sup-2d-l2", RolesSistema.Supervisor);
        var suyas = (await supL2.GetFromJsonAsync<TurnosTableroDto>(dia))!;
        Assert.Equal([_linea2], suyas.Lineas.Select(l => l.LineaId).ToArray());
        var otro = (await (await supL2.GetAsync($"api/tablero/turno?turnoProduccionId={ayerL2}")).Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.Equal(ayerL2, otro.TurnoProduccionId);
        Assert.True(otro.SoloLectura);
        Assert.Equal(HttpStatusCode.Forbidden, (await supL2.GetAsync($"api/tablero/turno?turnoProduccionId={ayerL3}")).StatusCode);
        // Sin líneas asignadas y sin el gerencial: ninguna
        Assert.Empty((await sup.GetFromJsonAsync<TurnosTableroDto>(dia))!.Lineas);

        // Mantenimiento (sin ninguno de los dos tableros): 403
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Cliente("mant-2d", RolesSistema.Mantenimiento).GetAsync(dia)).StatusCode);
    }

    /// <summary>T-1143 (2d): da VER del tablero gerencial al rol OPERARIO (en producción es configuración, no script).</summary>
    private Task DarGerencialAlOperarioAsync() =>
        CambiarVerAsync(RolesSistema.Operario, PSAG.Mantenimiento.Domain.Permisos.Opciones.ProduccionTableroGerencial, ver: true);

    [Fact]
    public async Task T1143_2d_ElOperarioConElGerencial_VeLosTurnosDeSusLineas_SoloLectura_SinDeclarar()
    {
        var turno = await AbrirAsync();   // su turno, en la línea 1 (tiene la 1 y la 2)
        CargarDatos(turno.TurnoProduccionId);
        long ayerL2, ayerL3;
        DateOnly fecha;
        using (var ctx = _api.NuevoContexto())
        {
            var tp = ctx.TurnosProduccion.Single(t => t.TurnoProduccionId == turno.TurnoProduccionId);
            fecha = tp.FechaProduccion;
            ayerL2 = ctx.TurnoProduccionId(_linea2, tp.TurnoId, fecha.AddDays(-1));
            ayerL3 = ctx.TurnoProduccionId(_linea3, tp.TurnoId, fecha.AddDays(-1));
        }
        await DarGerencialAlOperarioAsync();
        var op = Operario();

        // Lista del gerencial: SÓLO sus líneas (la fecha que pide, no la de su turno)
        var lista = await op.GetFromJsonAsync<TurnosTableroDto>($"api/tablero/turnos?fecha={fecha.AddDays(-1):yyyy-MM-dd}");
        Assert.Equal(fecha.AddDays(-1), lista!.Fecha);
        Assert.Equal([_linea1, _linea2], lista.Lineas.Select(l => l.LineaId).OrderBy(x => x).ToArray());
        Assert.Contains(lista.Turnos, t => t.TurnoProduccionId == ayerL2);
        Assert.DoesNotContain(lista.Turnos, t => t.TurnoProduccionId == ayerL3);

        // Otro turno de su línea: sólo lectura, sin declarar
        var r = await op.GetAsync($"api/tablero/turno?turnoProduccionId={ayerL2}");
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        var otro = (await r.Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.Equal(ayerL2, otro.TurnoProduccionId);
        Assert.True(otro.SoloLectura);
        Assert.False(otro.PuedeDeclarar);

        // Turno de una línea que no es suya: 403; inexistente: 404
        var ajeno = await op.GetAsync($"api/tablero/turno?turnoProduccionId={ayerL3}");
        Assert.Equal(HttpStatusCode.Forbidden, ajeno.StatusCode);
        Assert.Contains("Línea no asignada", await ajeno.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await op.GetAsync("api/tablero/turno?turnoProduccionId=999999")).StatusCode);

        // Su propio turno, como siempre (editable, declara)
        var propio = (await (await op.GetAsync($"api/tablero/turno?turnoProduccionId={turno.TurnoProduccionId}")).Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.False(propio.SoloLectura);
        Assert.True(propio.PuedeDeclarar);
        var sinPedir = (await (await op.GetAsync("api/tablero/turno")).Content.ReadFromJsonAsync<TableroTurnoDto>())!;
        Assert.Equal(turno.TurnoProduccionId, sinPedir.TurnoProduccionId);

        // Las detenciones de ese turno se ven (modal de sólo lectura) pero no se declaran
        long det;
        using (var ctx = _api.NuevoContexto())
        {
            var d = new Detencion
            {
                Codigo = "DET-2D-L2", LineaId = _linea2, TurnoProduccionId = ayerL2, OrigenTiempo = OrigenTiempo.CALCULADO,
                Descripcion = string.Empty, EstadoActual = EstadoDetencion.PENDIENTE_JUSTIFICACION, OrigenRegistro = OrigenRegistroDetencion.CAMARA,
                FechaHoraParada = DateTimeOffset.UtcNow.AddDays(-1), CreadoPorUsuarioId = "SISTEMA-CAMARA", ModificadoPorUsuarioId = "SISTEMA-CAMARA"
            };
            ctx.Detenciones.Add(d);
            await ctx.SaveChangesAsync();
            det = d.DetencionId;
        }
        Assert.Equal(HttpStatusCode.OK, (await op.GetAsync($"api/detenciones/{det}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await op.GetAsync($"api/detenciones/{det}/declaracion")).StatusCode);
    }

    [Fact]
    public async Task T1143_2d_SinLineasAsignadas_NoVeNinguna_ComoAlAbrirUnTurno()
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var tablero = scope.ServiceProvider.GetRequiredService<PSAG.Mantenimiento.Application.Services.Interfaces.ITableroService>();
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3));

        var operario = await tablero.ListarTurnosAsync(hoy, [RolesSistema.Operario], [], soloSusLineas: true);
        Assert.Empty(operario.Lineas);
        var operarioNoObligado = await tablero.ListarTurnosAsync(hoy, [RolesSistema.Operario], []);
        Assert.Empty(operarioNoObligado.Lineas);
        // Supervisor y gerencia sin líneas: todas (regla de T-802, sin cambios)
        Assert.NotEmpty((await tablero.ListarTurnosAsync(hoy, [RolesSistema.Supervisor], [])).Lineas);
        Assert.NotEmpty((await tablero.ListarTurnosAsync(hoy, [RolesSistema.Gerencia], [])).Lineas);
    }

    [Fact]
    public async Task Gerencial_ListaDeTurnosDelDia_PorAlcance()
    {
        var turno = await AbrirAsync();
        DateOnly fecha;
        using (var ctx = _api.NuevoContexto())
            fecha = ctx.TurnosProduccion.Single(t => t.TurnoProduccionId == turno.TurnoProduccionId).FechaProduccion;

        var ger = await _api.Cliente("ger-lista", RolesSistema.Gerencia).GetFromJsonAsync<TurnosTableroDto>($"api/tablero/turnos?fecha={fecha:yyyy-MM-dd}");
        Assert.Equal(fecha, ger!.Fecha);
        Assert.Contains(ger.Lineas, l => l.LineaId == _linea1);
        var item = Assert.Single(ger.Turnos, t => t.TurnoProduccionId == turno.TurnoProduccionId);
        Assert.True(item.Abierto);
        Assert.Equal(_linea1, item.LineaId);

        AsignarLineas("sup-lista", _linea2);
        var sup = await _api.Cliente("sup-lista", RolesSistema.Supervisor).GetFromJsonAsync<TurnosTableroDto>($"api/tablero/turnos?fecha={fecha:yyyy-MM-dd}");
        Assert.Equal([_linea2], sup!.Lineas.Select(l => l.LineaId));
        Assert.DoesNotContain(sup.Turnos, t => t.TurnoProduccionId == turno.TurnoProduccionId);
    }
}
