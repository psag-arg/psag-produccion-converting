using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;

namespace PSAG.Mantenimiento.Domain.Interfaces;

/// <summary>
/// Repositorio especializado para detenciones.
/// </summary>
public interface IDetencionRepository : IRepository<Detencion>
{
    Task<Detencion?> GetByCodigoAsync(string codigo, CancellationToken cancellationToken = default);
    Task<Detencion?> GetByIdWithDetailsAsync(long detencionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Como GetByIdWithDetailsAsync, más los cambios y las fotos del análisis. Sólo para el análisis de falla.
    /// </summary>
    Task<Detencion?> GetByIdConAnalisisAsync(long detencionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Una foto del análisis de la detención (sin seguimiento), o null si no existe o es de otra detención.
    /// </summary>
    Task<AnalisisAdjunto?> GetAdjuntoAnalisisAsync(long detencionId, long adjuntoId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Incluye las eliminadas. Sólo para acciones de administración (restaurar).
    /// </summary>
    Task<Detencion?> GetByIdIncluyendoEliminadasAsync(long detencionId, CancellationToken cancellationToken = default);
    Task<IEnumerable<Detencion>> GetByLineaAsync(int lineaId, CancellationToken cancellationToken = default);
    Task<IEnumerable<Detencion>> GetByEstadoAsync(EstadoDetencion estado, CancellationToken cancellationToken = default);
    Task<IEnumerable<Detencion>> GetDetencionesAbiertasAsync(CancellationToken cancellationToken = default);
    Task<IEnumerable<Detencion>> GetDetencionesPorFechaAsync(DateOnly desde, DateOnly hasta, CancellationToken cancellationToken = default);
    Task<IEnumerable<Detencion>> GetDetencionesTurnoActualAsync(int lineaId, int turnoId, DateOnly fecha, CancellationToken cancellationToken = default);
    Task<string> GenerarCodigoDetencionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Detenciones creadas por la cámara para esas paradas (IdentificadorParadaCamara), incluidas las eliminadas
    /// (una eliminada no se vuelve a crear). Con seguimiento, para completar la hora de arranque detectada.
    /// </summary>
    Task<IReadOnlyList<Detencion>> GetPorParadasCamaraAsync(IReadOnlyCollection<string> identificadores, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<int>> GetLineasConDetencionesAsync(DateOnly desde, DateOnly hasta, CancellationToken cancellationToken = default);

    /// <summary>Detenciones de un turno de producción (con turno y tipo de falla), por hora de parada.</summary>
    Task<IReadOnlyList<Detencion>> GetPorTurnoProduccionAsync(long turnoProduccionId, CancellationToken cancellationToken = default);

    /// <summary>T-1143 (N6c/N6d): lo mismo para varios turnos de una vez (con turno, tipo, equipo y detalle de falla).</summary>
    Task<IReadOnlyList<Detencion>> GetPorTurnosProduccionAsync(IReadOnlyCollection<long> turnoProduccionIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// T-1143 (2c): detenciones DECLARADAS (estado distinto de PENDIENTE_JUSTIFICACION) de esas líneas, con fecha de producción
    /// en [desde, hasta] y de un turno distinto de <paramref name="excluirTurnoProduccionId"/>; las más nuevas primero, hasta
    /// <paramref name="limite"/>. Con línea, turno (y turno de planta), equipo, tipo y detalle de falla.
    /// </summary>
    Task<IReadOnlyList<Detencion>> GetDeclaradasDeLineasAsync(IReadOnlyCollection<int> lineaIds, DateOnly desde, DateOnly hasta,
        long? excluirTurnoProduccionId, int limite, CancellationToken cancellationToken = default);

    /// <summary>
    /// Σ MinutosEfectivos de las detenciones que cuentan para indicadores (DetencionIndicadores.CuentaExpr), por turno de
    /// producción. Los turnos sin detenciones que cuenten no vienen en el diccionario (T-798 etapa 5).
    /// </summary>
    Task<IReadOnlyDictionary<long, int>> GetMinutosQueCuentanPorTurnoAsync(IReadOnlyCollection<long> turnoProduccionIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Detenciones que requieren análisis y todavía no están cerradas, más antiguas primero.
    /// </summary>
    Task<IEnumerable<Detencion>> GetAnalisisAbiertosAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Análisis abiertos asignados al usuario o a alguno de sus roles, más antiguos primero.
    /// </summary>
    Task<IEnumerable<Detencion>> GetAnalisisAbiertosAsignadosAAsync(string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cuenta los análisis abiertos asignados al usuario o a alguno de sus roles (mismo criterio que la lista).
    /// </summary>
    Task<int> CountAnalisisAbiertosParaAsync(string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);

    /// <summary>
    /// Análisis cerrados por el usuario, más recientes primero.
    /// </summary>
    Task<IEnumerable<Detencion>> GetAnalisisCerradosPorUsuarioAsync(string usuarioId, int limite, CancellationToken cancellationToken = default);

    /// <summary>
    /// Detenciones cerradas con solución o causa cargada, para la base de soluciones.
    /// La búsqueda libre requiere que cada palabra aparezca en código, descripción, solución, causa o plan.
    /// </summary>
    Task<IEnumerable<Detencion>> GetSolucionesAsync(
        string? busqueda = null,
        int? lineaId = null,
        int? equipoId = null,
        int? tipoFallaId = null,
        long? excluirDetencionId = null,
        int limite = 50,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Total de la base de soluciones con los mismos filtros que GetSolucionesAsync (sin límite).
    /// </summary>
    Task<int> ContarSolucionesAsync(
        string? busqueda = null,
        int? lineaId = null,
        int? equipoId = null,
        int? tipoFallaId = null,
        CancellationToken cancellationToken = default);

    Task<(IEnumerable<Detencion> Items, int TotalCount)> GetPaginadoAsync(
        int page,
        int pageSize,
        int? lineaId = null,
        int? equipoId = null,
        EstadoDetencion? estado = null,
        int? tipoFallaId = null,
        int? detalleFallaId = null,
        int? turnoId = null,
        DateOnly? fechaDesde = null,
        DateOnly? fechaHasta = null,
        string? busqueda = null,
        bool? analisisPendiente = null,
        bool incluirEliminadas = false,
        string? ordenarPor = null,
        bool ordenDescendente = true,
        int? minutosMinimos = null,
        CancellationToken cancellationToken = default,
        OrigenRegistroDetencion? origenRegistro = null);

    /// <summary>
    /// T-786: detenciones de la línea con hora de parada entre <paramref name="paradaDesde"/> y
    /// <paramref name="paradaHasta"/> (sin las eliminadas), para avisar superposiciones al declarar a mano. Sólo lectura.
    /// </summary>
    Task<IReadOnlyList<Detencion>> GetConParadaEntreAsync(
        int lineaId, DateTimeOffset paradaDesde, DateTimeOffset paradaHasta, CancellationToken cancellationToken = default);

    /// <summary>
    /// Turno automático: la parte siguiente de una parada que cruzó de turno (DetencionAnteriorId = <paramref name="detencionId"/>),
    /// incluidas las eliminadas, con seguimiento. Null si no tiene.
    /// </summary>
    Task<Detencion?> GetContinuacionAsync(long detencionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Turno automático: detenciones de cámara PENDIENTES de esos turnos cuya parada sigue abierta (sin arranque detectado),
    /// con seguimiento. Son las que se cortan al cerrar el turno de máquina.
    /// </summary>
    Task<IReadOnlyList<Detencion>> GetPendientesAbiertasDeCamaraAsync(IReadOnlyCollection<long> turnoProduccionIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// T-1226 (control): detenciones de cámara (pendientes o ya declaradas, no eliminadas) sin arranque detectado, con hora de
    /// parada desde <paramref name="paradaDesde"/>, con seguimiento. El filtro de fecha se aplica en memoria (SQLite de los
    /// tests no compara DateTimeOffset en la base); son pocas: las que siguen paradas y las que quedaron sin cerrar.
    /// </summary>
    Task<IReadOnlyList<Detencion>> GetAbiertasDeCamaraAsync(DateTimeOffset paradaDesde, CancellationToken cancellationToken = default);
}
