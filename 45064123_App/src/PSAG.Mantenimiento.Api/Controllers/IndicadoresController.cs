using PSAG.Mantenimiento.Api.Autorizacion;
using PSAG.Mantenimiento.Domain.Permisos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Api.Controllers;

/// <summary>
/// Indicadores de producción (T-798 2.10, etapa 5): presupuesto (parámetro línea + producto, snapshot en el tramo) vs.
/// real (producción oficial del turno), eficiencia, velocidad e indisponibilidad. Sólo lectura, para todos los usuarios
/// con sesión (como el dashboard). Reemplaza GET api/conteo-camara/eficiencia (un solo cálculo).
/// </summary>
[Route("api/indicadores")]
[ApiController]
[Authorize]
public class IndicadoresController : ApiControllerBase
{
    private readonly IIndicadoresService _servicio;

    private readonly TimeZoneInfo _zonaPlanta;

    public IndicadoresController(IIndicadoresService servicio, TimeZoneInfo zonaPlanta)
    {
        _servicio = servicio;
        _zonaPlanta = zonaPlanta;
    }

    /// <summary>Detalle de un turno de producción: tramos, objetivo, real, eficiencia, velocidad y minutos de parada que cuentan.</summary>
    [HttpGet("turno/{turnoProduccionId:long}")]
    [ProducesResponseType(typeof(IndicadoresTurnoDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [Permiso(AccionPermiso.Ver, Opciones.ProduccionPresupuestoReal, Opciones.ProduccionTurnos, Opciones.ProduccionOperacionTurno)]
    [DelTurno(RecursoDelTurno.TurnoProduccion, "turnoProduccionId")]
    public async Task<IActionResult> GetTurno(long turnoProduccionId)
    {
        var resultado = await _servicio.ObtenerTurnoAsync(turnoProduccionId);
        return resultado.IsFailure ? ProblemaDe(resultado, "No se pudieron calcular los indicadores", "Turno no encontrado") : Ok(resultado.Value);
    }

    /// <summary>
    /// Presupuesto vs. real entre desde y hasta (fecha de producción), opcionalmente de una línea y de un producto,
    /// agrupado por turno (por defecto), dia, producto o linea. Sumas, nunca promedios de %. "Sin datos" nunca es 0.
    /// T-1143 (N6a): sin fechas, desde = hasta = AYER en hora de planta (<see cref="HoraPlanta.Ayer"/>); con una sola, el
    /// período es ese día. La respuesta trae el Desde/Hasta usado (la pantalla lo muestra en los filtros).
    /// </summary>
    [HttpGet("produccion")]
    [ProducesResponseType(typeof(PresupuestoRealDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [Permiso(Opciones.ProduccionPresupuestoReal, AccionPermiso.Ver)]
    public async Task<IActionResult> GetProduccion(
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] int? lineaId, [FromQuery] int? productoMaestroId,
        [FromQuery] string? agrupar)
    {
        var ayer = HoraPlanta.Ayer(_zonaPlanta);
        var resultado = await _servicio.ObtenerProduccionAsync(new IndicadoresProduccionFiltro
        {
            Desde = desde ?? hasta ?? ayer, Hasta = hasta ?? desde ?? ayer, LineaId = lineaId, ProductoMaestroId = productoMaestroId, Agrupar = agrupar
        });
        return resultado.IsFailure ? ProblemaDe(resultado, "No se pudo calcular el presupuesto vs. real") : Ok(resultado.Value);
    }

    /// <summary>
    /// T-1143 (N6c) · "Descargar Excel" de Presupuesto vs. real: el mismo filtro (desde, hasta, línea; sin fechas, AYER de
    /// la planta) y el mismo permiso que la página. Siempre por turno: hojas "Turnos" (con la clave del turno y columnas
    /// por magnitud) y "Detenciones" (las del detalle de cada turno).
    /// </summary>
    [HttpGet("produccion/xlsx")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [Permiso(Opciones.ProduccionPresupuestoReal, AccionPermiso.Ver)]
    public async Task<IActionResult> GetProduccionXlsx([FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] int? lineaId)
    {
        var ayer = HoraPlanta.Ayer(_zonaPlanta);
        var filtro = new IndicadoresProduccionFiltro { Desde = desde ?? hasta ?? ayer, Hasta = hasta ?? desde ?? ayer, LineaId = lineaId };
        var resultado = await _servicio.ExportarProduccionXlsxAsync(filtro);
        if (resultado.IsFailure)
            return ProblemaDe(resultado, "No se pudo generar el Excel");
        return File(resultado.Value!, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"presupuesto_vs_real_{filtro.Desde:yyyyMMdd}_{filtro.Hasta:yyyyMMdd}.xlsx");
    }

    /// <summary>
    /// T-1143 (N6d) · "Imprimir PDF": el DETALLE de cada turno del filtro de Presupuesto vs. real (mismo filtro y permiso
    /// que la página; sin fechas, AYER de la planta), en el orden de la grilla, hasta
    /// <see cref="Application.Services.Implementations.IndicadoresService.TopeTurnosImpresion"/> turnos (TotalTurnos dice
    /// cuántos había, para avisar).
    /// </summary>
    [HttpGet("turnos")]
    [ProducesResponseType(typeof(TurnosIndicadoresDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [Permiso(Opciones.ProduccionPresupuestoReal, AccionPermiso.Ver)]
    public async Task<IActionResult> GetTurnos([FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] int? lineaId)
    {
        var ayer = HoraPlanta.Ayer(_zonaPlanta);
        var resultado = await _servicio.ObtenerTurnosAsync(
            new IndicadoresProduccionFiltro { Desde = desde ?? hasta ?? ayer, Hasta = hasta ?? desde ?? ayer, LineaId = lineaId },
            Application.Services.Implementations.IndicadoresService.TopeTurnosImpresion);
        return resultado.IsFailure ? ProblemaDe(resultado, "No se pudieron calcular los turnos") : Ok(resultado.Value);
    }
}
