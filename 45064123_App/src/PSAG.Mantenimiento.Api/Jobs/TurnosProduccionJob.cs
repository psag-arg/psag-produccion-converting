using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;
using PSAG.Mantenimiento.Application.DTOs.Produccion;
using PSAG.Mantenimiento.Application.Services.Interfaces;

namespace PSAG.Mantenimiento.Api.Jobs;

/// <summary>
/// T-798 etapa 2 · Cada minuto (TurnosProduccion:JobIntervaloSegundos). Turno automático (script 44): el turno es de la
/// MÁQUINA. Cierra a la hora de fin exacta los ABIERTOS (CERRADO_AUTOMATICO, FinReal = FinProgramado; corta las paradas
/// que siguen abiertas), abre a la hora de inicio el turno de cada línea PROGRAMADA (SISTEMA, sin operador, producto
/// heredado sin confirmar; si el job estuvo parado, los que faltan de las últimas 24 h se crean ya terminados) y cierra el
/// tramo del operario cuya tolerancia (ABM_Turnos.ToleranciaCierreOperadorMinutos) venció. Ya no genera SIN_APERTURA.
/// T-798 etapa 4: también abre la alerta SIN_DATOS de la cámara oficial de cada línea con turno ABIERTO que no manda
/// minutos hace más de TurnosProduccion:MinutosSinDatosCamara (5).
/// T-1226: control de detenciones de cámara abiertas (sección ControlDetencionesCamara): cierra las que ya tienen su parada
/// cerrada en CAM_Paradas y avisa (una vez, en el log) de las que siguen en curso sin novedades.
/// Un error no detiene el job: se registra y se reintenta en la vuelta siguiente.
/// </summary>
public sealed class TurnosProduccionJob : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TurnosProduccionOpciones _opciones;
    private readonly ControlDetencionesCamaraOpciones _control;
    private readonly ILogger<TurnosProduccionJob> _logger;
    // T-1226: sin ControlDetencionesCamara:Desde, el control sólo cierra paradas que llegaron desde que arrancó la API.
    private readonly DateTimeOffset _arranque = DateTimeOffset.UtcNow;
    private readonly HashSet<long> _avisadas = [];

    public TurnosProduccionJob(IServiceScopeFactory scopeFactory, TurnosProduccionOpciones opciones, ControlDetencionesCamaraOpciones control,
        ILogger<TurnosProduccionJob> logger)
    {
        _scopeFactory = scopeFactory;
        _opciones = opciones;
        _control = control;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_opciones.JobHabilitado)
        {
            _logger.LogInformation("Job de turnos de producción deshabilitado (TurnosProduccion:JobHabilitado = false).");
            return;
        }
        if (_control.Habilitado)
            _logger.LogInformation(
                "Control de detenciones de cámara abiertas (T-1226): paradas de las últimas {Horas} h que llegaron desde {Desde:yyyy-MM-dd HH:mm:ss zzz}; aviso de las en curso sin novedades a los {Minutos} min",
                Math.Max(1, _control.HorasAtras), _control.Desde ?? _arranque, Math.Max(1, _control.MinutosSinActualizar));

        // Se deja arrancar la API (y que el inicializador cree la base) antes de la primera vuelta.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(10, _opciones.JobIntervaloSegundos)));
        do
        {
            await EjecutarUnaVezAsync(stoppingToken);
        }
        while (await EsperarAsync(timer, stoppingToken));
    }

    private static async Task<bool> EsperarAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task EjecutarUnaVezAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var servicio = scope.ServiceProvider.GetRequiredService<ITurnoProduccionService>();
            var ahora = DateTimeOffset.UtcNow;
            var r = await servicio.ProcesarAsync(ahora, stoppingToken);
            var camaras = scope.ServiceProvider.GetRequiredService<IConteoCamaraService>();
            var sinDatos = await camaras.VigilarSinDatosAsync(ahora, _opciones.MinutosSinDatosCamara, stoppingToken);
            if (_control.Habilitado)
            {
                var control = await camaras.ControlarDetencionesAbiertasAsync(ahora, _control, _control.Desde ?? _arranque, stoppingToken);
                if (control.Cerradas > 0)
                    _logger.LogWarning("Control de detenciones de cámara: {Cerradas} cerradas con el fin de su parada ({Dudosas} dudosas)", control.Cerradas, control.Dudosas);
                foreach (var aviso in control.SinActualizar.Where(a => _avisadas.Add(a.DetencionId)))
                    _logger.LogWarning("Control de detenciones de cámara: {Codigo}, {Motivo}", aviso.Codigo, aviso.Motivo);
            }
            if (r.Cerrados > 0 || r.Abiertos > 0 || r.CreadosTerminados > 0 || r.SesionesVencidas > 0 || r.ProduccionesRecalculadas > 0 || sinDatos > 0)
                _logger.LogInformation(
                    "Job de turnos de producción: {Cerrados} cerrados a la hora, {Abiertos} abiertos automáticamente, {Terminados} creados ya terminados, {Sesiones} sesiones de operario vencidas, {Recalculadas} producciones recalculadas por minutos tardíos, {SinDatos} alertas de cámara sin datos",
                    r.Cerrados, r.Abiertos, r.CreadosTerminados, r.SesionesVencidas, r.ProduccionesRecalculadas, sinDatos);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // La API se está deteniendo.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error en el job de turnos de producción; se reintenta en la próxima vuelta.");
        }
    }
}
