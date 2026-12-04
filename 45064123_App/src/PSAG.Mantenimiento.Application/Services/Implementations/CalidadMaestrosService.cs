using PSAG.Mantenimiento.Domain.Permisos;
using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.Calidad;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Interfaces;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

/// <summary>
/// Maestros de calidad (T-611): puntos de control por línea (cada uno puede usar una cámara del maestro de cámaras,
/// T-798 etapa 4) y tipos de defecto.
/// Sólo el administrador los modifica; nunca se borran (se desactivan).
/// </summary>
public class CalidadMaestrosService : ICalidadMaestrosService
{
    private const int LargoCodigo = 50;
    private const int LargoNombre = 100;
    private const int LargoDescripcion = 500;

    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<CalidadMaestrosService> _logger;

    /// <summary>Permisos configurables del usuario de la request (T-802); null fuera de una request (tests, jobs): regla por rol.</summary>
    private readonly IPermisosUsuarioActual? _permisos;

    public CalidadMaestrosService(IUnitOfWork unitOfWork, ILogger<CalidadMaestrosService> logger, IPermisosUsuarioActual? permisos = null)
    {
        _permisos = permisos;
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    // ===================== Puntos de control =====================

    public async Task<IReadOnlyList<PuntoControlCalidadDto>> ObtenerPuntosControlAsync(
        int? lineaId, bool incluirInactivos, CancellationToken cancellationToken = default)
    {
        var puntos = await _unitOfWork.PuntosControlCalidad.GetListadoAsync(lineaId, incluirInactivos, cancellationToken);
        return puntos.Select(ADto).ToList();
    }

    public async Task<Result<PuntoControlCalidadDto>> CrearPuntoControlAsync(
        GuardarPuntoControlCalidadRequest request, string usuarioId, IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default)
    {
        if (!await _permisos.PermiteAsync(Opciones.MaestrosCalidad, AccionPermiso.Alta, () => CalidadReglas.PuedeAdministrarMaestros(roles), cancellationToken))
            return Result<PuntoControlCalidadDto>.Failure("FORBIDDEN", CalidadReglas.MensajeSinPermisoMaestros);

        var validacion = await ValidarPuntoAsync(request, null, cancellationToken);
        if (validacion.IsFailure)
            return Result<PuntoControlCalidadDto>.Failure(validacion.ErrorCode!, validacion.ErrorMessage!);

        var punto = new PuntoControlCalidad
        {
            LineaId = request.LineaId,
            Codigo = CalidadReglas.NormalizarCodigo(request.Codigo),
            Nombre = request.Nombre.Trim(),
            Descripcion = Limpiar(request.Descripcion),
            Activo = request.Activo,
            CamaraId = request.CamaraId,
            CreadoPorUsuarioId = usuarioId,
            ModificadoPorUsuarioId = usuarioId
        };
        await _unitOfWork.PuntosControlCalidad.AddAsync(punto, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Punto de control de calidad {Codigo} creado por usuario {UsuarioId}", punto.Codigo, usuarioId);

        punto.Linea = validacion.Value!;
        punto.Camara = punto.CamaraId is { } camaraId ? await _unitOfWork.Camaras.GetByIdAsync(camaraId, cancellationToken) : null;
        return Result<PuntoControlCalidadDto>.Success(ADto(punto));
    }

    public async Task<Result<PuntoControlCalidadDto>> ActualizarPuntoControlAsync(
        int puntoControlCalidadId, GuardarPuntoControlCalidadRequest request, string usuarioId, IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default)
    {
        if (!await _permisos.PermiteAsync(Opciones.MaestrosCalidad, AccionPermiso.Modificar, () => CalidadReglas.PuedeAdministrarMaestros(roles), cancellationToken))
            return Result<PuntoControlCalidadDto>.Failure("FORBIDDEN", CalidadReglas.MensajeSinPermisoMaestros);

        var punto = await _unitOfWork.PuntosControlCalidad.GetByIdAsync(puntoControlCalidadId, cancellationToken);
        if (punto == null)
            return Result<PuntoControlCalidadDto>.Failure("NOT_FOUND", "Punto de control no encontrado.");

        var validacion = await ValidarPuntoAsync(request, puntoControlCalidadId, cancellationToken);
        if (validacion.IsFailure)
            return Result<PuntoControlCalidadDto>.Failure(validacion.ErrorCode!, validacion.ErrorMessage!);

        // Los registros ya guardados tienen su propia LineaId: mover la cámara de línea no cambia el histórico.
        punto.LineaId = request.LineaId;
        punto.Codigo = CalidadReglas.NormalizarCodigo(request.Codigo);
        punto.Nombre = request.Nombre.Trim();
        punto.Descripcion = Limpiar(request.Descripcion);
        punto.Activo = request.Activo;
        punto.CamaraId = request.CamaraId;
        punto.ModificadoPorUsuarioId = usuarioId;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Punto de control de calidad {Codigo} actualizado por usuario {UsuarioId}", punto.Codigo, usuarioId);

        punto.Linea = validacion.Value!;
        punto.Camara = punto.CamaraId is { } camaraId ? await _unitOfWork.Camaras.GetByIdAsync(camaraId, cancellationToken) : null;
        return Result<PuntoControlCalidadDto>.Success(ADto(punto));
    }

    private async Task<Result<Linea>> ValidarPuntoAsync(
        GuardarPuntoControlCalidadRequest request, int? idActual, CancellationToken cancellationToken)
    {
        var faltan = new List<string>();
        if (request.LineaId <= 0) faltan.Add("línea");
        if (string.IsNullOrWhiteSpace(request.Nombre)) faltan.Add("nombre");   // sin código: se genera (T-1118)
        if (faltan.Count > 0)
            return Result<Linea>.Failure("VALIDATION", "Falta completar: " + string.Join(", ", faltan) + ".");

        var motivo = MotivoLargos(request.Codigo, request.Nombre, request.Descripcion);
        if (motivo != null)
            return Result<Linea>.Failure("VALIDATION", motivo);

        var linea = await _unitOfWork.Lineas.GetByIdAsync(request.LineaId, cancellationToken);
        if (linea == null)
            return Result<Linea>.Failure("VALIDATION", "La línea no existe.");

        if (request.CamaraId is { } camaraId)
        {
            var camara = await _unitOfWork.Camaras.GetByIdAsync(camaraId, cancellationToken);
            if (camara == null)
                return Result<Linea>.Failure("VALIDATION", "La cámara no existe.");
            if (camara.LineaId != request.LineaId)
                return Result<Linea>.Failure("VALIDATION", "La cámara tiene que ser de la misma línea que el punto de control.");
            if (!camara.Activo && request.Activo)
                return Result<Linea>.Failure("VALIDATION", $"La cámara {camara.Codigo} está desactivada. Elegí otra o reactivala en Maestros → Cámaras.");
        }

        var codigo = CalidadReglas.NormalizarCodigo(request.Codigo);
        var existente = codigo.Length == 0 ? null : await _unitOfWork.PuntosControlCalidad.GetByCodigoAsync(codigo, cancellationToken);
        if (existente != null && existente.PuntoControlCalidadId != idActual)
            return Result<Linea>.Failure("CONFLICT", $"Ya hay un punto de control con el código {codigo} ({existente.Nombre}).");

        return Result<Linea>.Success(linea);
    }

    // ===================== Tipos de defecto =====================

    public async Task<IReadOnlyList<TipoDefectoCalidadDto>> ObtenerTiposDefectoAsync(
        bool incluirInactivos, CancellationToken cancellationToken = default)
    {
        var tipos = await _unitOfWork.TiposDefectoCalidad.GetListadoAsync(incluirInactivos, cancellationToken);
        return tipos.Select(ADto).ToList();
    }

    public async Task<Result<TipoDefectoCalidadDto>> CrearTipoDefectoAsync(
        GuardarTipoDefectoCalidadRequest request, string usuarioId, IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default)
    {
        if (!await _permisos.PermiteAsync(Opciones.MaestrosCalidad, AccionPermiso.Alta, () => CalidadReglas.PuedeAdministrarMaestros(roles), cancellationToken))
            return Result<TipoDefectoCalidadDto>.Failure("FORBIDDEN", CalidadReglas.MensajeSinPermisoMaestros);

        var motivo = MotivoTipoInvalido(request);
        if (motivo != null)
            return Result<TipoDefectoCalidadDto>.Failure("VALIDATION", motivo);
        if (await MotivoCodigoTipoDuplicadoAsync(request, null, cancellationToken) is { } duplicado)
            return Result<TipoDefectoCalidadDto>.Failure("CONFLICT", duplicado);

        var tipo = new TipoDefectoCalidad
        {
            Codigo = CalidadReglas.NormalizarCodigo(request.Codigo),
            Nombre = request.Nombre.Trim(),
            Descripcion = Limpiar(request.Descripcion),
            UnidadMedida = Limpiar(request.UnidadMedida),
            Activo = request.Activo,
            CreadoPorUsuarioId = usuarioId,
            ModificadoPorUsuarioId = usuarioId
        };
        await _unitOfWork.TiposDefectoCalidad.AddAsync(tipo, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Tipo de defecto de calidad {Codigo} creado por usuario {UsuarioId}", tipo.Codigo, usuarioId);
        return Result<TipoDefectoCalidadDto>.Success(ADto(tipo));
    }

    public async Task<Result<TipoDefectoCalidadDto>> ActualizarTipoDefectoAsync(
        int tipoDefectoCalidadId, GuardarTipoDefectoCalidadRequest request, string usuarioId, IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken = default)
    {
        if (!await _permisos.PermiteAsync(Opciones.MaestrosCalidad, AccionPermiso.Modificar, () => CalidadReglas.PuedeAdministrarMaestros(roles), cancellationToken))
            return Result<TipoDefectoCalidadDto>.Failure("FORBIDDEN", CalidadReglas.MensajeSinPermisoMaestros);

        var tipo = await _unitOfWork.TiposDefectoCalidad.GetByIdAsync(tipoDefectoCalidadId, cancellationToken);
        if (tipo == null)
            return Result<TipoDefectoCalidadDto>.Failure("NOT_FOUND", "Tipo de defecto no encontrado.");

        var motivo = MotivoTipoInvalido(request);
        if (motivo != null)
            return Result<TipoDefectoCalidadDto>.Failure("VALIDATION", motivo);
        if (await MotivoCodigoTipoDuplicadoAsync(request, tipoDefectoCalidadId, cancellationToken) is { } duplicado)
            return Result<TipoDefectoCalidadDto>.Failure("CONFLICT", duplicado);

        // La unidad de los registros ya guardados es un snapshot: cambiarla acá no los toca.
        tipo.Codigo = CalidadReglas.NormalizarCodigo(request.Codigo);
        tipo.Nombre = request.Nombre.Trim();
        tipo.Descripcion = Limpiar(request.Descripcion);
        tipo.UnidadMedida = Limpiar(request.UnidadMedida);
        tipo.Activo = request.Activo;
        tipo.ModificadoPorUsuarioId = usuarioId;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Tipo de defecto de calidad {Codigo} actualizado por usuario {UsuarioId}", tipo.Codigo, usuarioId);
        return Result<TipoDefectoCalidadDto>.Success(ADto(tipo));
    }

    private static string? MotivoTipoInvalido(GuardarTipoDefectoCalidadRequest request)
    {
        // Sin código: se genera desde el nombre al guardar (T-1118).
        if (string.IsNullOrWhiteSpace(request.Nombre))
            return "Falta completar: nombre.";

        var motivo = MotivoLargos(request.Codigo, request.Nombre, request.Descripcion);
        if (motivo != null)
            return motivo;

        if (request.UnidadMedida?.Trim().Length > CalidadReglas.LargoMaximoUnidad)
            return $"La unidad admite hasta {CalidadReglas.LargoMaximoUnidad} caracteres.";

        return null;
    }

    private async Task<string?> MotivoCodigoTipoDuplicadoAsync(
        GuardarTipoDefectoCalidadRequest request, int? idActual, CancellationToken cancellationToken)
    {
        var codigo = CalidadReglas.NormalizarCodigo(request.Codigo);
        if (codigo.Length == 0)
            return null;
        var existente = await _unitOfWork.TiposDefectoCalidad.GetByCodigoAsync(codigo, cancellationToken);
        return existente != null && existente.TipoDefectoCalidadId != idActual
            ? $"Ya hay un tipo de defecto con el código {codigo} ({existente.Nombre})."
            : null;
    }

    // ===================== Ayudas =====================

    private static string? MotivoLargos(string? codigo, string nombre, string? descripcion)
    {
        codigo ??= string.Empty;
        if (codigo.Trim().Length > LargoCodigo)
            return $"El código admite hasta {LargoCodigo} caracteres.";
        if (codigo.Trim().Any(char.IsWhiteSpace))
            return "El código no puede tener espacios (ej.: T2-CAM1).";
        if (nombre.Trim().Length > LargoNombre)
            return $"El nombre admite hasta {LargoNombre} caracteres.";
        if (descripcion?.Trim().Length > LargoDescripcion)
            return $"La descripción admite hasta {LargoDescripcion} caracteres.";
        return null;
    }

    private static string? Limpiar(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();

    private static PuntoControlCalidadDto ADto(PuntoControlCalidad p) => new()
    {
        PuntoControlCalidadId = p.PuntoControlCalidadId,
        LineaId = p.LineaId,
        LineaNombre = p.Linea?.Nombre ?? string.Empty,
        Codigo = p.Codigo,
        Nombre = p.Nombre,
        Descripcion = p.Descripcion,
        Activo = p.Activo,
        CamaraId = p.CamaraId,
        CamaraCodigo = p.Camara?.Codigo,
        CamaraNombre = p.Camara?.Nombre
    };

    private static TipoDefectoCalidadDto ADto(TipoDefectoCalidad t) => new()
    {
        TipoDefectoCalidadId = t.TipoDefectoCalidadId,
        Codigo = t.Codigo,
        Nombre = t.Nombre,
        Descripcion = t.Descripcion,
        UnidadMedida = t.UnidadMedida,
        Activo = t.Activo
    };
}
