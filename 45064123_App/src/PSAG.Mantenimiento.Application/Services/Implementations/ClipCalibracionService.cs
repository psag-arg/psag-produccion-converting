using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Interfaces;
using PSAG.Mantenimiento.Domain.Permisos;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

/// <summary>
/// Clips de calibración (script 47). Uno por cámara (el último pedido). El archivo va a disco (IAlmacenClipsCamara) con
/// nombre generado; al llegar uno nuevo se borra el anterior.
/// </summary>
public class ClipCalibracionService : IClipCalibracionService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAlmacenClipsCamara _almacen;
    private readonly TimeZoneInfo _zonaPlanta;
    private readonly ILogger<ClipCalibracionService> _logger;
    private readonly Func<DateTimeOffset> _ahora;
    private readonly IPermisosUsuarioActual? _permisos;
    private readonly VistasEnVivo _vistas;

    /// <summary>Descifra la clave del grabador para el servicio (script 48). Null = sólo el archivo .env del servidor.</summary>
    private readonly IProtectorClavesGrabador? _protector;

    public ClipCalibracionService(IUnitOfWork unitOfWork, IAlmacenClipsCamara almacen, TimeZoneInfo zonaPlanta,
        ILogger<ClipCalibracionService> logger, VistasEnVivo vistas, IPermisosUsuarioActual? permisos = null,
        IProtectorClavesGrabador? protector = null)
        : this(unitOfWork, almacen, zonaPlanta, logger, () => DateTimeOffset.UtcNow, vistas, protector)
    {
        _permisos = permisos;
    }

    /// <summary>Con reloj inyectable, para los tests.</summary>
    public ClipCalibracionService(IUnitOfWork unitOfWork, IAlmacenClipsCamara almacen, TimeZoneInfo zonaPlanta,
        ILogger<ClipCalibracionService> logger, Func<DateTimeOffset> ahora, VistasEnVivo? vistas = null,
        IProtectorClavesGrabador? protector = null)
    {
        _protector = protector;
        _unitOfWork = unitOfWork;
        _almacen = almacen;
        _zonaPlanta = zonaPlanta;
        _logger = logger;
        _ahora = ahora;
        _vistas = vistas ?? new VistasEnVivo(ahora);
    }

    public async Task<Result<ClipCalibracionDto>> PedirAsync(int camaraId, PedirClipRequest request, string usuarioId,
        IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default)
    {
        if (!await _permisos.PermiteAsync(Opciones.MaestrosCamaras, AccionPermiso.Modificar, () => CalidadReglas.PuedeAdministrarMaestros(roles), cancellationToken))
            return Result<ClipCalibracionDto>.Failure("FORBIDDEN", CalidadReglas.MensajeSinPermisoMaestros);

        var camara = await _unitOfWork.Camaras.GetByIdAsync(camaraId, cancellationToken);
        if (camara == null)
            return Result<ClipCalibracionDto>.Failure("NOT_FOUND", "Cámara no encontrada.");
        // La plantilla de la ruta es del grabador (script 48): al cargarlo, EF lo engancha a la cámara.
        if (camara.GrabadorId is { } grabadorId && camara.Grabador == null)
            await _unitOfWork.Grabadores.GetByIdAsync(grabadorId, cancellationToken);

        var ahora = _ahora();
        var segundos = request.Segundos ?? ClipCalibracionReglas.SegundosPorDefecto;
        if (ClipCalibracionReglas.MotivoPedidoInvalido(camara, request.Desde, segundos, ahora) is { } motivo)
            return Result<ClipCalibracionDto>.Failure("VALIDATION", motivo);

        var clip = await _unitOfWork.ClipsCalibracion.GetByIdAsync(camaraId, cancellationToken);
        if (ClipCalibracionReglas.MotivoNoPuedePedir(clip, ahora) is { } espera)
            return Result<ClipCalibracionDto>.Failure("VALIDATION", espera);

        if (clip == null)
        {
            clip = new ClipCalibracion { CamaraId = camaraId };
            await _unitOfWork.ClipsCalibracion.AddAsync(clip, cancellationToken);
        }
        clip.Estado = EstadoClipCalibracion.Pedido;
        clip.PedidoId = Guid.NewGuid();
        clip.PedidoPorUsuarioId = usuarioId;
        clip.FechaHoraPedido = ahora;
        clip.Desde = request.Desde;
        clip.Segundos = segundos;
        clip.Error = null;
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Clip de calibración pedido para la cámara {Codigo} por {UsuarioId} ({Desde}, {Segundos} s)",
            camara.Codigo, usuarioId, request.Desde?.ToString("u") ?? "en vivo", segundos);
        return Result<ClipCalibracionDto>.Success(ADto(clip, ahora));
    }

    public async Task<ClipCalibracionDto?> ObtenerEstadoAsync(int camaraId, CancellationToken cancellationToken = default)
    {
        if (!await _unitOfWork.Camaras.ExistsAsync(c => c.CamaraId == camaraId, cancellationToken))
            return null;
        var clip = await _unitOfWork.ClipsCalibracion.GetByIdAsync(camaraId, cancellationToken);
        return clip == null ? new ClipCalibracionDto { CamaraId = camaraId } : ADto(clip, _ahora());
    }

    public async Task<Stream?> AbrirAsync(int camaraId, CancellationToken cancellationToken = default)
    {
        var clip = await _unitOfWork.ClipsCalibracion.GetByIdAsync(camaraId, cancellationToken);
        return clip?.Archivo is { } archivo ? _almacen.Abrir(archivo) : null;
    }

    public async Task<IReadOnlyList<ClipPendienteDto>> ObtenerPendientesAsync(CancellationToken cancellationToken = default)
    {
        var ahora = _ahora();
        var pedidos = (await _unitOfWork.ClipsCalibracion.FindAsync(c => c.Estado == EstadoClipCalibracion.Pedido, cancellationToken))
            .Where(c => !ClipCalibracionReglas.Vencido(c, ahora))
            .ToList();
        var lista = new List<ClipPendienteDto>();
        if (pedidos.Count == 0)
            return lista;   // lo normal: el servicio pregunta cada 10 s y casi nunca hay pedidos
        var camaras = (await _unitOfWork.Camaras.GetListadoAsync(null, incluirInactivas: false, cancellationToken))
            .ToDictionary(c => c.CamaraId);
        var conexiones = new ConexionesGrabador(_protector, _logger);
        foreach (var pedido in pedidos)
        {
            var camara = camaras.GetValueOrDefault(pedido.CamaraId);
            if (camara == null || ClipCalibracionReglas.Ruta(camara, pedido.Desde, pedido.Segundos, _zonaPlanta) is not { } ruta)
                continue;
            lista.Add(new ClipPendienteDto
            {
                Codigo = camara.Codigo,
                PedidoId = pedido.PedidoId,
                Segundos = pedido.Segundos,
                RutaRtsp = ruta,
                Canal = camara.NumeroCanalGrabador,
                EnVivo = pedido.Desde == null,
                Grabador = conexiones.Armar(camara.Grabador)
            });
        }
        return lista;
    }

    public async Task<Result> RecibirAsync(string codigoCamara, Guid pedidoId, int? anchoOriginal, int? altoOriginal, Stream contenido,
        CancellationToken cancellationToken = default)
    {
        var (clip, error) = await PedidoEnCursoAsync(codigoCamara, pedidoId, cancellationToken);
        if (clip == null)
            return Result.Failure("VALIDATION", error!);

        // Se lee con tope: más de 25 MB no es un clip de calibración.
        using var memoria = await LeerConTopeAsync(contenido, ClipCalibracionReglas.BytesMaximo, cancellationToken);
        if (memoria == null)
            return Result.Failure("VALIDATION", $"El clip supera {ClipCalibracionReglas.BytesMaximo / 1024 / 1024} MB.");
        if (!ClipCalibracionReglas.EsMp4(memoria.GetBuffer().AsSpan(0, (int)Math.Min(memoria.Length, 16))))
            return Result.Failure("VALIDATION", "El archivo no es un MP4.");

        var archivo = Guid.NewGuid().ToString("N") + ".mp4";
        memoria.Position = 0;
        try
        {
            await _almacen.GuardarAsync(archivo, memoria, cancellationToken);
        }
        catch
        {
            // Disco lleno o cancelado a mitad de la copia: no dejar un MP4 cortado huérfano en la carpeta.
            try { _almacen.Eliminar(archivo); } catch (IOException) { }
            throw;
        }

        var anterior = clip.Archivo;
        clip.Estado = EstadoClipCalibracion.Listo;
        clip.Archivo = archivo;
        clip.Bytes = (int)memoria.Length;
        clip.FechaHoraClip = _ahora();
        clip.AnchoOriginal = anchoOriginal is >= 64 and <= 8000 ? anchoOriginal : null;
        clip.AltoOriginal = altoOriginal is >= 64 and <= 8000 ? altoOriginal : null;
        clip.Error = null;
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            _almacen.Eliminar(archivo);
            throw;
        }
        if (anterior != null && anterior != archivo)
        {
            try { _almacen.Eliminar(anterior); }
            catch (IOException ex) { _logger.LogWarning("No se pudo borrar el clip anterior {Archivo}: {Mensaje}", anterior, ex.Message); }
        }
        _logger.LogInformation("Clip de calibración de la cámara {Codigo} recibido ({Bytes} bytes)", codigoCamara, clip.Bytes);
        return Result.Success();
    }

    public async Task<Result> RegistrarErrorAsync(string codigoCamara, ErrorClipRequest request, CancellationToken cancellationToken = default)
    {
        var (clip, error) = await PedidoEnCursoAsync(codigoCamara, request.PedidoId, cancellationToken);
        if (clip == null)
            return Result.Failure("VALIDATION", error!);
        clip.Estado = EstadoClipCalibracion.Error;
        clip.Error = ClipCalibracionReglas.LimpiarError(request.Mensaje);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        _logger.LogWarning("Clip de calibración de la cámara {Codigo}: el servicio no lo pudo bajar ({Error})", codigoCamara, clip.Error);
        return Result.Success();
    }

    // ===================== Vista casi en vivo =====================

    public async Task<Result<VistaEnVivoDto>> MirarEnVivoAsync(int camaraId, long? versionQueYaTiene = null, CancellationToken cancellationToken = default)
    {
        // La cámara se valida contra la base al empezar a mirarla, no en cada consulta de cada segundo.
        var codigo = string.Empty;
        if (!_vistas.SeMira(camaraId))
        {
            var camara = await _unitOfWork.Camaras.GetByIdAsync(camaraId, cancellationToken);
            if (camara == null)
                return Result<VistaEnVivoDto>.Failure("NOT_FOUND", "Cámara no encontrada.");
            if (!camara.Activo || RutaEnVivo(camara) == null)
                return Result<VistaEnVivoDto>.Failure("VALIDATION", "La cámara está desactivada o no tiene canal ni ruta guardados.");
            codigo = camara.Codigo;
        }
        if (_vistas.Mirar(camaraId, codigo) is not { } estado)
            return Result<VistaEnVivoDto>.Failure("VALIDATION",
                $"Ya se están mirando {VistasEnVivo.CamarasALaVez} cámaras en vivo (para no cargar al grabador). Probá en un rato.");
        var version = estado.FechaFoto?.UtcTicks;
        return Result<VistaEnVivoDto>.Success(new VistaEnVivoDto
        {
            // Si el navegador ya tiene esta foto no se la vuelve a mandar.
            Foto = version != null && version == versionQueYaTiene ? null : estado.Foto,
            Version = version,
            FechaFoto = HoraPlanta.En(estado.FechaFoto, _zonaPlanta),
            Error = estado.Error,
            Vieja = estado.Vieja
        });
    }

    public async Task<IReadOnlyList<ClipPendienteDto>> ObtenerVistasEnVivoAsync(CancellationToken cancellationToken = default)
    {
        var miradas = _vistas.Miradas();
        if (miradas.Count == 0)
            return [];   // lo normal: el servicio pregunta cada 2 s y casi nunca hay nadie mirando
        var lista = new List<ClipPendienteDto>();
        var conexiones = new ConexionesGrabador(_protector, _logger);
        foreach (var camara in (await _unitOfWork.Camaras.GetListadoAsync(null, incluirInactivas: false, cancellationToken))
                     .Where(c => miradas.Contains(c.CamaraId)))
        {
            // T-1218: el código sale de la base; si renombraron la cámara mientras se mira, la vista lo toma (si no,
            // el servicio postea vivo/{nuevo} y la API no lo reconoce hasta que nadie mire 15 s).
            _vistas.ActualizarCodigo(camara.CamaraId, camara.Codigo);
            if (RutaEnVivo(camara) is not { } ruta)
                continue;
            lista.Add(new ClipPendienteDto
            {
                Codigo = camara.Codigo,
                RutaRtsp = ruta,
                Canal = camara.NumeroCanalGrabador,
                EnVivo = true,
                Grabador = conexiones.Armar(camara.Grabador)
            });
        }
        return lista;
    }

    public async Task<Result> GuardarFotoEnVivoAsync(string codigoCamara, Stream contenido, CancellationToken cancellationToken = default)
    {
        // Sin ir a la base: sólo se aceptan fotos de una cámara que alguien está mirando (como mucho 2, en memoria).
        if (_vistas.IdDe(codigoCamara) is not { } camaraId)
            return Result.Failure("NADIE_MIRA", "Nadie está mirando esa cámara.");
        using var memoria = await LeerConTopeAsync(contenido, VistasEnVivo.BytesMaximo, cancellationToken);
        if (memoria == null)
            return Result.Failure("VALIDATION", "La foto supera 2 MB.");
        var foto = memoria.ToArray();
        if (!VistasEnVivo.EsJpeg(foto))
            return Result.Failure("VALIDATION", "No es un JPEG.");
        return _vistas.Guardar(camaraId, foto) ? Result.Success() : Result.Failure("NADIE_MIRA", "Nadie está mirando esa cámara.");
    }

    public Task<Result> RegistrarErrorEnVivoAsync(string codigoCamara, string mensaje, CancellationToken cancellationToken = default) =>
        Task.FromResult(_vistas.IdDe(codigoCamara) is { } camaraId && _vistas.RegistrarError(camaraId, ClipCalibracionReglas.LimpiarError(mensaje))
            ? Result.Success()
            : Result.Failure("NADIE_MIRA", "Nadie está mirando esa cámara."));

    /// <summary>
    /// En vivo se lee el stream SECUNDARIO (más liviano) si la cámara va por canal; si tiene ruta propia, ésa. La foto
    /// sale con otra resolución pero el mismo encuadre: las zonas se dibujan en proporción.
    /// </summary>
    public static string? RutaEnVivo(Camara c) => CamaraReglas.RutaEfectiva(c, StreamGrabador.Secundario);

    // ===================== Ayudas =====================

    /// <summary>Lee todo el contenido en memoria; null si pasa de <paramref name="tope"/> bytes.</summary>
    private static async Task<MemoryStream?> LeerConTopeAsync(Stream contenido, int tope, CancellationToken ct)
    {
        var memoria = new MemoryStream();
        var buffer = new byte[81920];
        int leidos;
        while ((leidos = await contenido.ReadAsync(buffer, ct)) > 0)
        {
            if (memoria.Length + leidos > tope)
            {
                memoria.Dispose();
                return null;
            }
            memoria.Write(buffer, 0, leidos);
        }
        return memoria;
    }

    private async Task<(ClipCalibracion? Clip, string? Error)> PedidoEnCursoAsync(string codigoCamara, Guid pedidoId, CancellationToken ct)
    {
        var camara = await _unitOfWork.Camaras.GetByCodigoAsync(CalidadReglas.NormalizarCodigo(codigoCamara), ct);
        if (camara == null || !camara.Activo)
            return (null, "La cámara no existe o está desactivada.");
        var clip = await _unitOfWork.ClipsCalibracion.GetByIdAsync(camara.CamaraId, ct);
        if (clip == null || clip.PedidoId != pedidoId || clip.Estado != EstadoClipCalibracion.Pedido)
            return (null, "No hay un pedido de clip en curso con ese identificador (pudo haber uno más nuevo).");
        return (clip, null);
    }

    private ClipCalibracionDto ADto(ClipCalibracion c, DateTimeOffset ahora)
    {
        var vencido = ClipCalibracionReglas.Vencido(c, ahora);
        return new ClipCalibracionDto
        {
            CamaraId = c.CamaraId,
            Estado = vencido ? EstadoClipCalibracion.Error : c.Estado,
            FechaHoraPedido = HoraPlanta.En(c.FechaHoraPedido, _zonaPlanta),
            Desde = HoraPlanta.En(c.Desde, _zonaPlanta),
            Segundos = c.Segundos,
            TieneClip = c.Archivo != null,
            FechaHoraClip = HoraPlanta.En(c.FechaHoraClip, _zonaPlanta),
            Bytes = c.Bytes,
            AnchoOriginal = c.AnchoOriginal,
            AltoOriginal = c.AltoOriginal,
            Error = vencido
                ? $"El servicio de conteo no respondió en {ClipCalibracionReglas.MinutosSinRespuesta} minutos (¿está andando y actualizado?)."
                : c.Error
        };
    }
}
