using Blazored.LocalStorage;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PSAG.Mantenimiento.Web.Models;
using PSAG.Mantenimiento.Web.Pages.Produccion;
using PSAG.Mantenimiento.Web.Services;
using PSAG.Mantenimiento.Web.Shared;

namespace PSAG.Mantenimiento.Web.Tests.Componentes;

/// <summary>
/// T-1143 · bUnit: arma TableroOperador (tablero del turno / gerencial) con servicios de prueba. Sin SignalR (HttpClient
/// sin BaseAddress) y con JS en modo "loose".
/// </summary>
public abstract class TableroBunit : TestContext
{
    protected readonly Falso<ITableroService> Tablero;
    protected readonly Falso<ITurnoPropioService> TurnoPropio;
    protected readonly Falso<IPermisosService> Permisos;
    protected readonly Falso<IDeclaracionDetencionService> Declaracion;
    protected readonly DetencionesServiceFalso Detenciones = new();

    protected TableroBunit()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        ITableroService tablero; ITurnoPropioService turnoPropio; IPermisosService permisos; IDeclaracionDetencionService declaracion;
        (tablero, Tablero) = Falso<ITableroService>.Crear();
        (turnoPropio, TurnoPropio) = Falso<ITurnoPropioService>.Crear();
        (permisos, Permisos) = Falso<IPermisosService>.Crear();
        (declaracion, Declaracion) = Falso<IDeclaracionDetencionService>.Crear();
        Services.AddSingleton(tablero);
        Services.AddSingleton(turnoPropio);
        Services.AddSingleton(permisos);
        Services.AddSingleton(declaracion);
        Services.AddSingleton(Falso<ICatalogosService>.Crear().Servicio);
        Services.AddSingleton(Falso<IAuthService>.Crear().Servicio);
        Services.AddSingleton(Falso<ILocalStorageService>.Crear().Servicio);
        Services.AddSingleton(Falso<IConteoCamaraService>.Crear().Servicio);
        Services.AddSingleton<IDetencionesService>(Detenciones);
        Services.AddSingleton(new HttpClient());
        Services.AddSingleton(new IndicadoresEnPantalla());
        TurnoPropio.Responder(nameof(ITurnoPropioService.ObtenerAsync), _ => EstadoTurnoPropio.Libre);
        Permisos.Responder(nameof(IPermisosService.ObtenerAsync), _ => new PermisosUsuario(new PermisosMiosDto
        {
            Opciones = [new OpcionPermitidaDto { Codigo = Opciones.ProduccionTableroGerencial, Ver = true }]
        }));
    }

    /// <summary>Tablero gerencial de un turno (un solo turno T2 de la línea 1, el que se elige por defecto).</summary>
    protected IRenderedComponent<TableroOperador> Gerencial(TableroTurnoDto t)
    {
        t.TurnoProduccionId = t.TurnoProduccionId == 0 ? 50 : t.TurnoProduccionId;
        t.LineaId = t.LineaId == 0 ? 1 : t.LineaId;
        Tablero.Responder(nameof(ITableroService.GetTurnosAsync), _ => new TurnosTableroDto
        {
            Lineas = [new LineaTableroDto { LineaId = t.LineaId, Nombre = "TANGO 2" }],
            Turnos = [new TurnoTableroItemDto { TurnoProduccionId = t.TurnoProduccionId, LineaId = t.LineaId, TurnoCodigo = "T2", Abierto = t.Abierto }]
        });
        Tablero.Responder(nameof(ITableroService.GetTurnoGerencialAsync), _ => t);
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo("produccion/tablero/gerencial");
        // T-1143 (2d rehecho): el gerencial es su propia página, que usa TableroOperador con Gerencial = true.
        return RenderComponent<TableroGerencial>().FindComponent<TableroOperador>();
    }

    /// <summary>Tablero del operador obligado (su turno, carga habilitada).</summary>
    protected IRenderedComponent<TableroOperador> DelOperador(TableroTurnoDto t)
    {
        TurnoPropio.Responder(nameof(ITurnoPropioService.ObtenerAsync), _ => new EstadoTurnoPropio(true, new TurnoProduccionDto()));
        Tablero.Responder(nameof(ITableroService.GetTurnoAsync), _ => t);
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo("produccion/tablero");
        return RenderComponent<TableroOperador>();
    }

    protected static TableroTurnoDto ConPendiente(bool soloLectura, bool puedeDeclarar) => new()
    {
        LineaNombre = "TANGO 2", TurnoCodigo = "T2", Abierto = true, SoloLectura = soloLectura, PuedeDeclarar = puedeDeclarar,
        PendientesDeclarar = [new PendienteDeclaracionDto { DetencionId = 11, Codigo = "DET-20261215-000011", FechaHoraParada = DateTimeOffset.Now }],
        CifrasDetenciones = new CifrasDetencionesTableroDto { Pendientes = new CifraDetencionesDto { Cantidad = 1 } }
    };
}
