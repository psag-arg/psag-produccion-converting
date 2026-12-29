using PSAG.Mantenimiento.Application.DTOs.ConteoCamara;
using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Domain.Interfaces;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

/// <summary>
/// T-1218 · Recibe el conteo provisional del servicio (<see cref="ParcialesConteo"/>). No escribe en la base. Devuelve el
/// turno ABIERTO de la línea de la cámara (o null) para avisarle al tablero; un turno cerrado no recibe parciales.
/// </summary>
public sealed class ParcialConteoCamaraService
{
    /// <summary>Tope de minutos × carriles por envío (con 10 carriles, 10 minutos).</summary>
    public const int MaximoMinutos = 100;

    private readonly IUnitOfWork _unitOfWork;
    private readonly ParcialesConteo _parciales;
    private readonly Func<DateTimeOffset> _ahora;

    public ParcialConteoCamaraService(IUnitOfWork unitOfWork, ParcialesConteo parciales)
        : this(unitOfWork, parciales, () => DateTimeOffset.UtcNow)
    {
    }

    public ParcialConteoCamaraService(IUnitOfWork unitOfWork, ParcialesConteo parciales, Func<DateTimeOffset> ahora)
    {
        _unitOfWork = unitOfWork;
        _parciales = parciales;
        _ahora = ahora;
    }

    public async Task<Result<long?>> GuardarAsync(ParcialConteoCamaraRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Camara))
            return Result<long?>.Failure("VALIDATION", "Falta camara.");
        var minutos = request.Minutos ?? [];
        if (minutos.Count > MaximoMinutos)
            return Result<long?>.Failure("VALIDATION", $"El parcial admite hasta {MaximoMinutos} minutos.");
        var ahora = _ahora();
        foreach (var m in minutos)
        {
            if (m.CantidadEfectiva is not { } c || c < 0 || c > 10000)
                return Result<long?>.Failure("VALIDATION", $"Minuto {m.Minuto:HH:mm}: cantidad inválida.");
            if (m.Minuto > ahora.AddMinutes(1) || m.Minuto < ahora.AddMinutes(-ParcialesConteo.MinutosMaximosAtras))
                return Result<long?>.Failure("VALIDATION", $"Minuto {m.Minuto:HH:mm}: fuera de la ventana del parcial (revisar el reloj).");
        }

        var codigo = CalidadReglas.NormalizarCodigo(request.Camara);
        if (!_parciales.CamaraEnCache(codigo, out var camaraId, out var lineaId))
        {
            var camara = await _unitOfWork.Camaras.GetByCodigoAsync(codigo, cancellationToken);
            if (camara == null || !camara.Activo || !camara.Habilitada || !camara.Cuenta)
                return Result<long?>.Failure("VALIDATION", $"La cámara {codigo} no existe, no está habilitada o no cuenta.");
            (camaraId, lineaId) = (camara.CamaraId, camara.LineaId);
            _parciales.RecordarCamara(codigo, camaraId, lineaId);
        }

        // Los carriles de un minuto van como filas aparte, igual que en CAM_ConteosMinuto.
        _parciales.Guardar(camaraId, minutos
            .Select(m => new MinutoConteo(camaraId, m.Minuto, Math.Round(m.CantidadEfectiva!.Value, 1),
                (short)Math.Clamp(m.SegundosMarcha, 0, 60), (short)Math.Clamp(m.SegundosSinSenal, 0, 60)))
            .ToList());

        if (!_parciales.TurnoEnCache(lineaId, out var turno))
        {
            turno = (await _unitOfWork.TurnosProduccion.GetAbiertoAsync(lineaId, cancellationToken))?.TurnoProduccionId;
            _parciales.RecordarTurno(lineaId, turno);
        }
        return Result<long?>.Success(turno);
    }
}
