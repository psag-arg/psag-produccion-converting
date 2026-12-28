using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;

namespace PSAG.Mantenimiento.Application.Services.Interfaces;

/// <summary>
/// Conteo de producción y paradas detectadas por cámara (T-610).
/// </summary>
public interface IConteoCamaraService
{
    /// <summary>Guarda un lote del servicio de conteo. Idempotente: lo que ya estaba se cuenta como duplicado.</summary>
    Task<Result<IngestaConteoCamaraRespuesta>> IngestarAsync(IngestaConteoCamaraRequest request, CancellationToken cancellationToken = default);

    /// <summary>Paradas de la cámara cruzadas con las detenciones cargadas.</summary>
    Task<Result<ParadasCamaraResultado>> ObtenerParadasAsync(ParadasCamaraFiltroRequest filtro, CancellationToken cancellationToken = default);

    /// <summary>Cantidad (en la magnitud de cada cámara) por hora, carril y turno de un día de planta, de una línea o de una cámara.</summary>
    Task<Result<ProduccionCamaraDto>> ObtenerProduccionAsync(DateOnly fecha, int? lineaId, int? camaraId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Job (T-798 etapa 4): abre la alerta SIN_DATOS de cada cámara oficial habilitada cuya línea tiene un turno
    /// ABIERTO y no manda minutos hace más de <paramref name="minutosSinDatos"/>. Devuelve cuántas abrió.
    /// </summary>
    Task<int> VigilarSinDatosAsync(DateTimeOffset ahora, int minutosSinDatos, CancellationToken cancellationToken = default);

    /// <summary>
    /// Job (T-1226): control de detenciones de cámara sin arranque detectado con hora de parada en las últimas
    /// <see cref="ControlDetencionesCamaraOpciones.HorasAtras"/> horas. Si su parada ya está cerrada en CAM_Paradas y llegó
    /// desde <paramref name="desdeLlegada"/>, la cierra con ese fin (dudosa si FinIncierto), igual que la ingesta; idempotente
    /// (una cerrada ya no vuelve a entrar) y con log de cada cierre. Las que siguen en curso sin novedades sólo se devuelven
    /// para avisar (no se inventa un fin).
    /// </summary>
    Task<ResultadoControlDetencionesCamara> ControlarDetencionesAbiertasAsync(
        DateTimeOffset ahora, ControlDetencionesCamaraOpciones opciones, DateTimeOffset desdeLlegada, CancellationToken cancellationToken = default);

    /// <summary>Alertas de cámara abiertas y las cerradas en las últimas horas.</summary>
    Task<IReadOnlyList<AlertaCamaraDto>> ObtenerAlertasAsync(int? lineaId, int horas = 24, CancellationToken cancellationToken = default);
}
