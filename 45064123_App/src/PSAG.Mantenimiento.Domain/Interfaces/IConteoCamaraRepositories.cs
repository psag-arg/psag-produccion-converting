using PSAG.Mantenimiento.Domain.Entities;

namespace PSAG.Mantenimiento.Domain.Interfaces;

/// <summary>Maestro de cámaras (CAM_Camaras, T-798 etapa 4).</summary>
public interface ICamaraRepository : IRepository<Camara>
{
    /// <summary>Con línea y equipo, ordenadas por línea, canal y código. Sólo lectura.</summary>
    Task<IReadOnlyList<Camara>> GetListadoAsync(int? lineaId = null, bool incluirInactivas = false, CancellationToken cancellationToken = default);

    /// <summary>Por código (ya normalizado en mayúsculas), con la línea. Con seguimiento.</summary>
    Task<Camara?> GetByCodigoAsync(string codigo, CancellationToken cancellationToken = default);

    /// <summary>Activas y habilitadas (lo que corre el servicio), con la línea. Sólo lectura.</summary>
    Task<IReadOnlyList<Camara>> GetHabilitadasAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Cámaras oficiales de producción de su línea y magnitud (T-1143: Activo + Habilitada + Cuenta +
    /// CuentaProduccionOficial, <see cref="Services.CamaraReglas.EsOficialDeProduccionExpr"/>), con la línea. Sólo lectura.
    /// </summary>
    Task<IReadOnlyList<Camara>> GetOficialesAsync(CancellationToken cancellationToken = default);

    /// <summary>Otra cámara (activa o no) que ya es la oficial de esa línea y magnitud, o null.</summary>
    Task<Camara?> GetOficialAsync(int lineaId, string magnitud, int? excluirCamaraId, CancellationToken cancellationToken = default);
}

/// <summary>Grabadores (CAM_Grabadores, script 46).</summary>
public interface IGrabadorRepository : IRepository<Grabador>
{
    /// <summary>Ordenados por código. Sólo lectura.</summary>
    Task<IReadOnlyList<Grabador>> GetListadoAsync(bool incluirInactivos = false, CancellationToken cancellationToken = default);

    /// <summary>Por código (ya normalizado). Sin seguimiento.</summary>
    Task<Grabador?> GetByCodigoAsync(string codigo, CancellationToken cancellationToken = default);
}

/// <summary>Modelos de calidad (CAM_ModelosCalidad, script 46). Los carga el desarrollo por script.</summary>
public interface IModeloCalidadRepository : IRepository<ModeloCalidad>
{
    /// <summary>Activos, ordenados por nombre. Sólo lectura.</summary>
    Task<IReadOnlyList<ModeloCalidad>> GetActivosAsync(CancellationToken cancellationToken = default);
}

public interface IConteoCamaraMinutoRepository : IRepository<ConteoCamaraMinuto>
{
    /// <summary>Claves (minuto, carril) que ya existen para la cámara entre esos minutos, para no duplicar en un reenvío.</summary>
    Task<HashSet<(DateTimeOffset Minuto, byte Carril)>> GetClavesExistentesAsync(
        int camaraId, DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken = default);

    /// <summary>Minutos de [desde, hasta) de las cámaras de la línea (o de todas), con la cámara y el turno de producción. Sólo lectura.</summary>
    Task<IReadOnlyList<ConteoCamaraMinuto>> GetRangoAsync(
        DateTimeOffset desde, DateTimeOffset hasta, int? lineaId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Minutos de [desde, hasta) de esas cámaras, livianos (sin navegación ni seguimiento): para la producción oficial
    /// de un tramo, el parcial y la velocidad (T-798 etapa 5).
    /// </summary>
    Task<IReadOnlyList<Services.MinutoConteo>> GetMinutosAsync(
        IReadOnlyCollection<int> camaraIds, DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken = default);

    /// <summary>Último minuto guardado de la cámara (o null si nunca mandó).</summary>
    Task<DateTimeOffset?> GetUltimoMinutoAsync(int camaraId, CancellationToken cancellationToken = default);
}

public interface IParadaCamaraRepository : IRepository<ParadaCamara>
{
    Task<HashSet<string>> GetIdentificadoresExistentesAsync(IReadOnlyCollection<string> identificadores, CancellationToken cancellationToken = default);

    /// <summary>T-1226: paradas con esos identificadores externos. Sólo lectura.</summary>
    Task<IReadOnlyList<ParadaCamara>> GetPorIdentificadoresAsync(IReadOnlyCollection<string> identificadores, CancellationToken cancellationToken = default);

    /// <summary>Paradas que empiezan en [desde, hasta) de las cámaras de la línea (o de todas), de la más reciente a la más vieja, con cámara (y su línea) y turno de producción. Sólo lectura.</summary>
    Task<IReadOnlyList<ParadaCamara>> GetRangoAsync(
        DateTimeOffset desde, DateTimeOffset hasta, int? lineaId = null, CancellationToken cancellationToken = default);

    /// <summary>Paradas de esos turnos de producción, con su cámara (para el umbral). Sin orden. Sólo lectura (T-803: microcortes del presupuesto vs. real).</summary>
    Task<IReadOnlyList<ParadaCamara>> GetPorTurnosAsync(IReadOnlyCollection<long> turnoProduccionIds, CancellationToken cancellationToken = default);
}

public interface IAlertaCamaraRepository : IRepository<AlertaCamara>
{
    /// <summary>Alertas con esos identificadores, con seguimiento (para completar el fin).</summary>
    Task<IReadOnlyList<AlertaCamara>> GetPorIdentificadoresAsync(IReadOnlyCollection<string> identificadores, CancellationToken cancellationToken = default);

    /// <summary>
    /// Alertas abiertas, más las cerradas que terminaron desde <paramref name="cerradasDesde"/>, con la cámara y su
    /// línea, de la más reciente a la más vieja. Sólo lectura.
    /// </summary>
    Task<IReadOnlyList<AlertaCamara>> GetRecientesAsync(DateTimeOffset cerradasDesde, int? lineaId = null, CancellationToken cancellationToken = default);

    /// <summary>Alertas abiertas (sin fin) de la cámara de esos tipos, con seguimiento.</summary>
    Task<IReadOnlyList<AlertaCamara>> GetAbiertasAsync(int camaraId, IReadOnlyCollection<Enums.TipoAlertaCamara> tipos, CancellationToken cancellationToken = default);
}
