using System.Collections.Concurrent;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

/// <summary>
/// T-1218 · Conteo PROVISIONAL de cada cámara: lo que el servicio ya contó y todavía no llegó a la base (el minuto en curso
/// y los minutos cerrados que esperan el próximo envío). Estado EFÍMERO en memoria de la API, como <see cref="VistasEnVivo"/>:
/// nada en base, nada en disco. Singleton.
/// <para>
/// Sólo lo usa el tablero de un turno ABIERTO, para la cantidad (mangas real, eficiencia, mangas por hora): nunca la
/// velocidad (rangos de 3 min, T-1115) ni la producción oficial (filas al cerrar tramo, B1), que siguen saliendo de
/// <c>CAM_ConteosMinuto</c>. Un minuto que ya está en la base gana siempre: el parcial de ese minuto se ignora (no hay doble
/// conteo). Si la cámara deja de mandar parciales en <see cref="SegundosVigencia"/>, se descartan.
/// </para>
/// </summary>
public sealed class ParcialesConteo
{
    /// <summary>Parciales sin renovar en este tiempo no se usan (el servicio se detuvo o la cámara se cortó).</summary>
    public const int SegundosVigencia = 90;

    /// <summary>Minutos más viejos que esto no se aceptan como parciales (ya tendrían que estar en la base).</summary>
    public const int MinutosMaximosAtras = 10;

    private sealed record Entrada(DateTimeOffset Recibido, IReadOnlyList<MinutoConteo> Minutos);

    private readonly ConcurrentDictionary<int, Entrada> _parciales = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset Hasta, int CamaraId, int LineaId)> _camaras = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<int, (DateTimeOffset Hasta, long? TurnoProduccionId)> _turnos = new();
    private readonly Func<DateTimeOffset> _ahora;

    public ParcialesConteo() : this(() => DateTimeOffset.UtcNow)
    {
    }

    public ParcialesConteo(Func<DateTimeOffset> ahora) => _ahora = ahora;

    /// <summary>Reemplaza los parciales de la cámara (cada envío trae TODO lo que todavía no está en la base).</summary>
    public void Guardar(int camaraId, IReadOnlyList<MinutoConteo> minutos) => _parciales[camaraId] = new Entrada(_ahora(), minutos);

    /// <summary>
    /// Los minutos de la base más los parciales vigentes de esas cámaras en [desde, hasta) cuyo minuto NO está en la base.
    /// Sin parciales devuelve la misma lista.
    /// </summary>
    public IReadOnlyList<MinutoConteo> Completar(IReadOnlyList<MinutoConteo> deLaBase, IEnumerable<int> camaraIds, DateTimeOffset desde, DateTimeOffset hasta)
    {
        var ahora = _ahora();
        List<MinutoConteo>? extra = null;
        HashSet<(int, DateTimeOffset)>? enBase = null;
        foreach (var id in camaraIds.Distinct())
        {
            if (!_parciales.TryGetValue(id, out var p) || ahora - p.Recibido > TimeSpan.FromSeconds(SegundosVigencia))
                continue;
            foreach (var m in p.Minutos)
            {
                if (m.Minuto < desde || m.Minuto >= hasta)
                    continue;
                enBase ??= deLaBase.Select(b => (b.CamaraId, b.Minuto.ToUniversalTime())).ToHashSet();
                if (enBase.Contains((id, m.Minuto.ToUniversalTime())))
                    continue;   // el minuto cerrado ya llegó: manda el de la base
                (extra ??= []).Add(m with { CamaraId = id });
            }
        }
        return extra == null ? deLaBase : [.. deLaBase, .. extra];
    }

    /// <summary>Cámara por código (caché de 60 s: el servicio manda parciales cada pocos segundos).</summary>
    public bool CamaraEnCache(string codigo, out int camaraId, out int lineaId)
    {
        camaraId = lineaId = 0;
        if (!_camaras.TryGetValue(codigo, out var c) || c.Hasta < _ahora())
            return false;
        (camaraId, lineaId) = (c.CamaraId, c.LineaId);
        return true;
    }

    public void RecordarCamara(string codigo, int camaraId, int lineaId) =>
        _camaras[codigo] = (_ahora().AddSeconds(60), camaraId, lineaId);

    /// <summary>Turno abierto de la línea (caché de 20 s), para avisarle al tablero.</summary>
    public bool TurnoEnCache(int lineaId, out long? turnoProduccionId)
    {
        turnoProduccionId = null;
        if (!_turnos.TryGetValue(lineaId, out var t) || t.Hasta < _ahora())
            return false;
        turnoProduccionId = t.TurnoProduccionId;
        return true;
    }

    public void RecordarTurno(int lineaId, long? turnoProduccionId) =>
        _turnos[lineaId] = (_ahora().AddSeconds(20), turnoProduccionId);
}
