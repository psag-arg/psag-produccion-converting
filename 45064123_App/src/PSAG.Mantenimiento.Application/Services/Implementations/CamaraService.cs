using PSAG.Mantenimiento.Domain.Permisos;
using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.Application.Common;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Interfaces;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

/// <summary>
/// Maestro de cámaras (T-798 etapa 4, diseño 2.4; configurable desde el script 46: funciones combinables, grabador,
/// conexión y calibración). Sólo el administrador lo modifica; nunca se borra (se desactiva).
/// <see cref="Camara.Habilitada"/> es la única fuente de verdad del servicio de conteo.
/// </summary>
public class CamaraService : ICamaraService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeZoneInfo _zonaPlanta;
    private readonly ILogger<CamaraService> _logger;
    private readonly Func<DateTimeOffset> _ahora;

    /// <summary>Permisos configurables del usuario de la request (T-802); null fuera de una request (tests, jobs): regla por rol.</summary>
    private readonly IPermisosUsuarioActual? _permisos;

    /// <summary>Cifra las claves de los grabadores (script 48). Null = no se pueden cargar claves (error claro al guardar).</summary>
    private readonly IProtectorClavesGrabador? _protector;

    /// <summary>
    /// T-1143 (punto 3): combinaciones de método y magnitud validadas (las de video más Camaras:CombinacionesValidadas).
    /// Sólo con una de éstas la cámara puede ser la producción oficial.
    /// </summary>
    private readonly IReadOnlySet<string> _validadas;

    public CamaraService(IUnitOfWork unitOfWork, TimeZoneInfo zonaPlanta, ILogger<CamaraService> logger, IPermisosUsuarioActual? permisos = null,
        IProtectorClavesGrabador? protector = null, CamarasOpciones? opciones = null)
        : this(unitOfWork, zonaPlanta, logger, () => DateTimeOffset.UtcNow, protector, opciones)
    {
        _permisos = permisos;
    }

    /// <summary>Con reloj inyectable, para los tests.</summary>
    public CamaraService(IUnitOfWork unitOfWork, TimeZoneInfo zonaPlanta, ILogger<CamaraService> logger, Func<DateTimeOffset> ahora,
        IProtectorClavesGrabador? protector = null, CamarasOpciones? opciones = null)
    {
        _unitOfWork = unitOfWork;
        _zonaPlanta = zonaPlanta;
        _logger = logger;
        _ahora = ahora;
        _protector = protector;
        _validadas = DeteccionMagnitudReglas.Combinaciones(opciones?.CombinacionesValidadas).Validadas;
    }

    public async Task<IReadOnlyList<CamaraDto>> ObtenerAsync(int? lineaId, bool incluirInactivas, CancellationToken cancellationToken = default)
    {
        var ahora = _ahora();
        return (await _unitOfWork.Camaras.GetListadoAsync(lineaId, incluirInactivas, cancellationToken))
            .Select(c => ADto(c, ahora)).ToList();
    }

    public async Task<CamaraDto?> ObtenerPorIdAsync(int camaraId, CancellationToken cancellationToken = default)
    {
        var camara = (await _unitOfWork.Camaras.GetListadoAsync(null, incluirInactivas: true, cancellationToken))
            .FirstOrDefault(c => c.CamaraId == camaraId);
        return camara == null ? null : ADto(camara, _ahora());
    }

    public async Task<Result<CamaraDto>> CrearAsync(
        GuardarCamaraRequest request, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default)
    {
        if (!await PuedeAsync(AccionPermiso.Alta, roles, cancellationToken))
            return Result<CamaraDto>.Failure("FORBIDDEN", CalidadReglas.MensajeSinPermisoMaestros);

        var camara = new Camara { CreadoPorUsuarioId = usuarioId };
        Aplicar(camara, request, usuarioId);
        var motivo = await MotivoInvalidaAsync(camara, null, cancellationToken)
                     ?? MotivoNoOficial(camara, eraOficial: false, metodoAnterior: null, magnitudAnterior: null);
        if (motivo != null)
            return Result<CamaraDto>.Failure("VALIDATION", motivo);
        if (await MotivoCodigoDuplicadoAsync(camara, null, cancellationToken) is { } duplicado)
            return Result<CamaraDto>.Failure("CONFLICT", duplicado);

        await _unitOfWork.Camaras.AddAsync(camara, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Cámara {Codigo} creada por usuario {UsuarioId} (habilitada: {Habilitada})", camara.Codigo, usuarioId, camara.Habilitada);
        return Result<CamaraDto>.Success((await ObtenerPorIdAsync(camara.CamaraId, cancellationToken))!);
    }

    public async Task<Result<CamaraDto>> ActualizarAsync(
        int camaraId, GuardarCamaraRequest request, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default)
    {
        if (!await PuedeAsync(AccionPermiso.Modificar, roles, cancellationToken))
            return Result<CamaraDto>.Failure("FORBIDDEN", CalidadReglas.MensajeSinPermisoMaestros);

        var camara = await _unitOfWork.Camaras.GetByIdAsync(camaraId, cancellationToken);
        if (camara == null)
            return Result<CamaraDto>.Failure("NOT_FOUND", "Cámara no encontrada.");

        var lineaAnterior = camara.LineaId;
        var calibracionAnterior = camara.CalibracionJson;
        var (eraOficial, metodoAnterior, magnitudAnterior) = (camara.CuentaProduccionOficial, camara.MetodoDeteccion, camara.Magnitud);
        Aplicar(camara, request, usuarioId);
        var motivo = await MotivoInvalidaAsync(camara, camaraId, cancellationToken)
                     ?? MotivoNoOficial(camara, eraOficial, metodoAnterior, magnitudAnterior);
        if (motivo == null && camara.LineaId != lineaAnterior && await TieneDatosAsync(camaraId, cancellationToken))
            motivo = "La cámara ya tiene conteos o paradas en su línea (la línea de esos datos sale de la cámara). " +
                     "Para otra línea, dá de alta otra cámara.";
        if (motivo != null)
            return Result<CamaraDto>.Failure("VALIDATION", motivo);
        if (await MotivoCodigoDuplicadoAsync(camara, camaraId, cancellationToken) is { } duplicado)
            return Result<CamaraDto>.Failure("CONFLICT", duplicado);

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Cámara {Codigo} actualizada por usuario {UsuarioId} (habilitada: {Habilitada}, activa: {Activo}, calibración cambiada: {Calibracion})",
            camara.Codigo, usuarioId, camara.Habilitada, camara.Activo, calibracionAnterior != camara.CalibracionJson);
        return Result<CamaraDto>.Success((await ObtenerPorIdAsync(camaraId, cancellationToken))!);
    }

    public async Task<Result<CamaraDto>> DesactivarAsync(
        int camaraId, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default)
    {
        if (!await PuedeAsync(AccionPermiso.Baja, roles, cancellationToken))
            return Result<CamaraDto>.Failure("FORBIDDEN", CalidadReglas.MensajeSinPermisoMaestros);

        var camara = await _unitOfWork.Camaras.GetByIdAsync(camaraId, cancellationToken);
        if (camara == null)
            return Result<CamaraDto>.Failure("NOT_FOUND", "Cámara no encontrada.");

        if (await _unitOfWork.PuntosControlCalidad.ExistsAsync(p => p.CamaraId == camaraId && p.Activo, cancellationToken))
            return Result<CamaraDto>.Failure("VALIDATION",
                "La cámara la usa un punto de control de calidad activo. Cambiale la cámara o desactivalo primero en Maestros → Calidad.");

        DarDeBaja(camara);
        camara.ModificadoPorUsuarioId = usuarioId;
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Cámara {Codigo} desactivada por usuario {UsuarioId}", camara.Codigo, usuarioId);
        return Result<CamaraDto>.Success((await ObtenerPorIdAsync(camaraId, cancellationToken))!);
    }

    public IReadOnlyList<CombinacionMagnitudDto> ObtenerCombinaciones() =>
        (from metodo in MetodoDeteccionCamara.Todos
         from magnitud in MagnitudProduccion.Todas
         select new CombinacionMagnitudDto
         {
             MetodoDeteccion = metodo,
             Magnitud = magnitud,
             Algoritmo = DeteccionMagnitudReglas.Algoritmo(metodo),
             Validada = DeteccionMagnitudReglas.EsValidada(metodo, magnitud, _validadas),
             Aviso = DeteccionMagnitudReglas.Aviso(metodo, magnitud, _validadas),
             MotivoNoOficial = DeteccionMagnitudReglas.MotivoNoOficial(metodo, magnitud, _validadas),
             AvisoOficialExistente = DeteccionMagnitudReglas.AvisoOficialExistente(metodo, magnitud, _validadas)
         }).ToList();

    public async Task<IReadOnlyList<CamaraConfiguracionDto>> ObtenerConfiguracionAsync(CancellationToken cancellationToken = default)
    {
        var conexiones = new ConexionesGrabador(_protector, _logger);
        var habilitadas = await _unitOfWork.Camaras.GetHabilitadasAsync(cancellationToken);
        var minimos = await MinimosEntreMangasAsync(habilitadas, cancellationToken);
        return habilitadas
            .Select(c => new CamaraConfiguracionDto
            {
                CamaraId = c.CamaraId,
                Codigo = c.Codigo,
                Nombre = c.Nombre,
                LineaId = c.LineaId,
                LineaNombre = c.Linea?.Nombre ?? string.Empty,
                Canal = c.NumeroCanalGrabador,
                Funcion = FuncionCompatible(c),
                Cuenta = c.Cuenta,
                Magnitud = c.Magnitud,
                MetodoDeteccion = c.MetodoDeteccion,
                CantidadCarriles = c.CantidadCarriles,
                DetectaParadas = c.DetectaParadas,
                CreaDetenciones = c.CreaDetenciones,
                UmbralDetencionSegundos = DetencionCamaraReglas.UmbralSegundos(c),
                // Aunque el grabador esté inactivo (sólo editando la base: la API no lo deja con cámaras activas) se manda
                // el de la cámara: nunca se cae en silencio al grabador del appsettings con otra ruta.
                // Script 48: con usuario y clave en la base, la clave va descifrada (sólo por este endpoint interno).
                Grabador = conexiones.Armar(c.Grabador),
                RutaRtsp = CamaraReglas.RutaEfectiva(c),
                CalibracionJson = c.CalibracionJson,
                SegundosMinimosEntreMangasProducto = minimos.GetValueOrDefault(c.Codigo)?.SegundosProducto,
                OrigenMinimoEntreMangas = minimos.GetValueOrDefault(c.Codigo)?.Origen,
                ProductoMinimoEntreMangas = minimos.GetValueOrDefault(c.Codigo)?.Producto
            })
            .ToList();
    }

    public async Task<IReadOnlyList<MinimoEntreMangasCamaraDto>> ObtenerMinimosEntreMangasAsync(CancellationToken cancellationToken = default)
    {
        var habilitadas = await _unitOfWork.Camaras.GetHabilitadasAsync(cancellationToken);
        var minimos = await MinimosEntreMangasAsync(habilitadas, cancellationToken);
        return habilitadas.Where(c => minimos.ContainsKey(c.Codigo)).Select(c => minimos[c.Codigo]).ToList();
    }

    /// <summary>
    /// T-1217: por cada cámara de pasos de MANGAS, el mínimo del producto que corre en su línea (tramo vigente del turno
    /// ABIERTO, parámetro línea + producto vigente hoy). Sin turno, sin producto o sin valor (o 0): origen CAMARA.
    /// Sólo consulta turnos y parámetros si hay alguna cámara de mangas.
    /// </summary>
    private async Task<Dictionary<string, MinimoEntreMangasCamaraDto>> MinimosEntreMangasAsync(
        IReadOnlyList<Camara> camaras, CancellationToken cancellationToken)
    {
        var deMangas = camaras.Where(c => c.LaAnalizaElServicio && MinimoEntreMangasCamara.Aplica(c)).ToList();
        var resultado = new Dictionary<string, MinimoEntreMangasCamaraDto>(StringComparer.OrdinalIgnoreCase);
        if (deMangas.Count == 0)
            return resultado;

        var lineas = deMangas.Select(c => c.LineaId).ToHashSet();
        var abiertos = (await _unitOfWork.TurnosProduccion.GetAbiertosAsync(cancellationToken))
            .Where(t => lineas.Contains(t.LineaId))
            .GroupBy(t => t.LineaId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(t => t.InicioProgramado).First());
        var parametros = abiertos.Count == 0
            ? []
            : await _unitOfWork.ParametrosLineaProducto.GetListadoAsync(null, cancellationToken);
        var hoy = HoraPlanta.Hoy(_zonaPlanta, _ahora());

        foreach (var c in deMangas)
        {
            var corriendo = MinimoEntreMangasCamara.DelProductoCorriendo(abiertos.GetValueOrDefault(c.LineaId), parametros, hoy);
            resultado[c.Codigo] = new MinimoEntreMangasCamaraDto
            {
                Codigo = c.Codigo,
                SegundosProducto = corriendo.Segundos is { } s ? (double)s : null,
                Origen = corriendo.Segundos != null ? MinimoEntreMangasReglas.OrigenProducto : MinimoEntreMangasReglas.OrigenCamara,
                Producto = corriendo.ProductoNombre
            };
        }
        return resultado;
    }

    // ===================== Grabadores =====================

    public async Task<IReadOnlyList<GrabadorDto>> ObtenerGrabadoresAsync(bool incluirInactivos, CancellationToken cancellationToken = default)
    {
        var grabadores = await _unitOfWork.Grabadores.GetListadoAsync(incluirInactivos, cancellationToken);
        // Sólo para contar: sin los Include del listado de cámaras.
        var enUso = (await _unitOfWork.Camaras.FindAsync(c => c.Activo && c.GrabadorId != null, cancellationToken))
            .GroupBy(c => c.GrabadorId!.Value)
            .ToDictionary(x => x.Key, x => x.Count());
        return grabadores.Select(g => ADto(g, enUso.GetValueOrDefault(g.GrabadorId))).ToList();
    }

    public async Task<Result<GrabadorDto>> CrearGrabadorAsync(
        GuardarGrabadorRequest request, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default)
    {
        if (!await PuedeAsync(AccionPermiso.Alta, roles, cancellationToken))
            return Result<GrabadorDto>.Failure("FORBIDDEN", CalidadReglas.MensajeSinPermisoMaestros);

        var grabador = new Grabador { CreadoPorUsuarioId = usuarioId };
        if (Aplicar(grabador, request, usuarioId, hostAnterior: null) is { } motivoClave)
            return Result<GrabadorDto>.Failure("VALIDATION", motivoClave);
        if (CamaraReglas.MotivoGrabadorInvalido(grabador) is { } motivo)
            return Result<GrabadorDto>.Failure("VALIDATION", motivo);
        if (await MotivoCodigoDuplicadoAsync(grabador, null, cancellationToken) is { } duplicado)
            return Result<GrabadorDto>.Failure("CONFLICT", duplicado);

        await _unitOfWork.Grabadores.AddAsync(grabador, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Grabador {Codigo} ({Tipo}, {Host}:{Puerto}) creado por usuario {UsuarioId}; credenciales: {Credenciales}",
            grabador.Codigo, grabador.Tipo, grabador.Host, grabador.PuertoRtsp, usuarioId, OrigenCredenciales(grabador));
        return Result<GrabadorDto>.Success(ADto(grabador, 0));
    }

    public async Task<Result<GrabadorDto>> ActualizarGrabadorAsync(
        int grabadorId, GuardarGrabadorRequest request, string usuarioId, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default)
    {
        if (!await PuedeAsync(AccionPermiso.Modificar, roles, cancellationToken))
            return Result<GrabadorDto>.Failure("FORBIDDEN", CalidadReglas.MensajeSinPermisoMaestros);

        var grabador = await _unitOfWork.Grabadores.GetByIdAsync(grabadorId, cancellationToken);
        if (grabador == null)
            return Result<GrabadorDto>.Failure("NOT_FOUND", "Grabador no encontrado.");

        var hostAnterior = grabador.Host;
        var claveAnterior = grabador.ClaveCifrada;
        var motivo = Aplicar(grabador, request, usuarioId, hostAnterior);
        var enUso = await _unitOfWork.Camaras.CountAsync(c => c.GrabadorId == grabadorId && c.Activo, cancellationToken);
        motivo ??= CamaraReglas.MotivoGrabadorInvalido(grabador);
        if (motivo == null && !grabador.Activo && enUso > 0)
            motivo = $"Lo usan {enUso} cámara(s) activa(s). Cambiales el grabador o desactivalas primero.";
        if (motivo != null)
            return Result<GrabadorDto>.Failure("VALIDATION", motivo);
        if (await MotivoCodigoDuplicadoAsync(grabador, grabadorId, cancellationToken) is { } duplicado)
            return Result<GrabadorDto>.Failure("CONFLICT", duplicado);

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        // Nunca la clave: sólo si cambió y de dónde salen las credenciales.
        _logger.LogInformation("Grabador {Codigo} actualizado por usuario {UsuarioId} (host {HostAnterior} → {Host}:{Puerto}, tipo {Tipo}, activo: {Activo}, credenciales: {Credenciales}, clave cambiada: {ClaveCambiada})",
            grabador.Codigo, usuarioId, hostAnterior, grabador.Host, grabador.PuertoRtsp, grabador.Tipo, grabador.Activo,
            OrigenCredenciales(grabador), claveAnterior != grabador.ClaveCifrada);
        return Result<GrabadorDto>.Success(ADto(grabador, enUso));
    }

    public async Task<IReadOnlyList<ModeloCalidadDto>> ObtenerModelosCalidadAsync(CancellationToken cancellationToken = default) =>
        (await _unitOfWork.ModelosCalidad.GetActivosAsync(cancellationToken))
            .Select(m => new ModeloCalidadDto
            {
                ModeloCalidadId = m.ModeloCalidadId, Codigo = m.Codigo, Nombre = m.Nombre, Descripcion = m.Descripcion, Estado = m.Estado
            })
            .ToList();

    // ===================== Ayudas =====================

    private Task<bool> PuedeAsync(AccionPermiso accion, IReadOnlyCollection<string> roles, CancellationToken ct) =>
        _permisos.PermiteAsync(Opciones.MaestrosCamaras, accion, () => CalidadReglas.PuedeAdministrarMaestros(roles), ct);

    /// <summary>CONTEO si la analiza el servicio de conteo; CALIDAD si no (valor de antes del script 46).</summary>
    public static string FuncionCompatible(Camara c) => c.LaAnalizaElServicio ? FuncionCamara.Conteo : FuncionCamara.Calidad;

    private static void Aplicar(Camara c, GuardarCamaraRequest r, string usuarioId)
    {
        c.Codigo = CalidadReglas.NormalizarCodigo(r.Codigo);
        c.Nombre = (r.Nombre ?? string.Empty).Trim();
        c.LineaId = r.LineaId;
        c.EquipoId = r.EquipoId;

        c.GrabadorId = r.GrabadorId;
        c.NumeroCanalGrabador = r.NumeroCanalGrabador;
        c.StreamGrabador = CamaraReglas.Normalizar(r.StreamGrabador);
        c.RutaRtsp = string.IsNullOrWhiteSpace(r.RutaRtsp) ? null : r.RutaRtsp.Trim();

        // Antes del script 46 se mandaba Funcion (CONTEO o CALIDAD) en vez de las tildes.
        var legado = r.Cuenta == null && r.ControlaCalidad == null;
        var funcionLegada = CamaraReglas.Normalizar(r.Funcion);
        c.Cuenta = legado ? funcionLegada != FuncionCamara.Calidad : r.Cuenta == true;
        c.ControlaCalidad = legado ? funcionLegada == FuncionCamara.Calidad : r.ControlaCalidad == true;
        var soloCalidadLegada = legado && funcionLegada == FuncionCamara.Calidad;

        c.DetectaParadas = !soloCalidadLegada && r.DetectaParadas;
        c.CreaDetenciones = !soloCalidadLegada && r.CreaDetenciones;
        // Lo que no aplica a las funciones elegidas se limpia (la pantalla lo oculta).
        c.UmbralDetencionSegundos = c.DetectaParadas ? r.UmbralDetencionSegundos : null;
        c.Magnitud = c.Cuenta ? CamaraReglas.Normalizar(r.Magnitud) : null;
        c.CuentaProduccionOficial = c.Cuenta && r.CuentaProduccionOficial;
        if (c.LaAnalizaElServicio)
        {
            c.MetodoDeteccion = CamaraReglas.Normalizar(r.MetodoDeteccion);
            c.CantidadCarriles = r.CantidadCarriles is { } n ? (byte)Math.Clamp(n, 0, byte.MaxValue) : null;   // fuera de 1-16 lo rechaza la validación
            // Sin calibración en el pedido se conserva la guardada (un cliente viejo o un script no la borra sin querer);
            // para volver a la del servicio se manda ReemplazarCalibracion = true (lo hace la pantalla de Maestros).
            if (r.Calibracion != null || r.ReemplazarCalibracion)
                c.CalibracionJson = CalibracionCamaraReglas.Serializar(r.Calibracion);
        }
        else
        {
            c.MetodoDeteccion = null;
            c.CantidadCarriles = null;
            c.CalibracionJson = null;
        }
        c.ModeloCalidadId = c.ControlaCalidad ? r.ModeloCalidadId : null;

        c.Habilitada = r.Habilitada;
        c.Activo = r.Activo;
        if (!c.Activo)
            DarDeBaja(c);
        c.ModificadoPorUsuarioId = usuarioId;
    }

    /// <summary>
    /// Pasa el pedido al grabador. La clave es de sólo escritura: vacía = se conserva; <see cref="GuardarGrabadorRequest.BorrarClave"/>
    /// = se borran usuario y clave; una nueva se cifra acá (nunca se guarda en claro). Devuelve el motivo si la clave no
    /// se puede guardar (o null). Ningún motivo lleva la clave.
    /// </summary>
    private string? Aplicar(Grabador g, GuardarGrabadorRequest r, string usuarioId, string? hostAnterior)
    {
        g.Codigo = CalidadReglas.NormalizarCodigo(r.Codigo);
        g.Nombre = (r.Nombre ?? string.Empty).Trim();
        g.Tipo = CamaraReglas.NormalizarTipo(r.Tipo);
        var (host, puerto) = CamaraReglas.SepararHost(r.Host);
        g.Host = host;
        g.PuertoRtsp = puerto ?? r.PuertoRtsp;
        g.Credencial = CamaraReglas.NormalizarCredencial(r.Credencial);
        // La plantilla es sólo del DVR: en un NVR se limpia (la pantalla la oculta).
        g.PlantillaRutaRtsp = g.Tipo == TipoGrabador.Dvr && !string.IsNullOrWhiteSpace(r.PlantillaRutaRtsp) ? r.PlantillaRutaRtsp.Trim() : null;
        g.Activo = r.Activo;
        g.ModificadoPorUsuarioId = usuarioId;

        if (r.BorrarClave)
        {
            g.Usuario = null;
            g.ClaveCifrada = null;
            return null;
        }
        g.Usuario = string.IsNullOrWhiteSpace(r.Usuario) ? null : r.Usuario.Trim();
        if (string.IsNullOrEmpty(r.Clave))
        {
            // Una clave guardada no se manda a otro equipo: si cambia la IP, hay que volver a cargarla.
            if (g.ClaveCifrada != null && hostAnterior != null && !string.Equals(hostAnterior, g.Host, StringComparison.OrdinalIgnoreCase))
                return "Cambiaste la IP del grabador: volvé a cargar la clave (una clave guardada no se manda a otro equipo).";
            return null;
        }
        if (CamaraReglas.MotivoClaveInvalida(r.Clave) is { } motivo)
            return motivo;
        if (_protector == null)
            return "La API no tiene configurada la protección de claves (DataProtection:CarpetaLlaves): no se puede guardar la clave.";
        try
        {
            g.ClaveCifrada = _protector.Proteger(r.Clave);
            return null;
        }
        catch (ProteccionClavesException ex)
        {
            _logger.LogWarning("No se pudo cifrar la clave del grabador {Codigo}: {Motivo}", g.Codigo, ex.Message);
            return "No se pudo guardar la clave: " + ex.Message;
        }
    }

    /// <summary>De dónde saca el servicio las credenciales (para el log; nunca la clave).</summary>
    private static string OrigenCredenciales(Grabador g) =>
        g.TieneCredencialesEnBase ? "base (usuario y clave cifrada)" : $"archivo {g.Credencial}.env del servidor";

    /// <summary>Una cámara dada de baja no corre ni cuenta la producción oficial (libera el lugar de la línea y magnitud).</summary>
    private static void DarDeBaja(Camara c)
    {
        c.Activo = false;
        c.Habilitada = false;
        c.CuentaProduccionOficial = false;
    }

    private async Task<string?> MotivoInvalidaAsync(Camara c, int? idActual, CancellationToken ct)
    {
        if (CamaraReglas.MotivoInvalida(c) is { } motivo)
            return motivo;

        var linea = await _unitOfWork.Lineas.GetByIdAsync(c.LineaId, ct);
        if (linea == null)
            return "La línea no existe.";
        if (c.EquipoId is { } equipoId)
        {
            var equipo = await _unitOfWork.Equipos.GetByIdAsync(equipoId, ct);
            if (equipo == null || equipo.LineaId != c.LineaId)
                return "El equipo tiene que ser de la misma línea que la cámara.";
        }
        if (c.GrabadorId is { } grabadorId)
        {
            var grabador = await _unitOfWork.Grabadores.GetByIdAsync(grabadorId, ct);
            if (grabador == null || !grabador.Activo)
                return "El grabador no existe o está desactivado.";
            if (c.NumeroCanalGrabador == null && c.RutaRtsp == null)
                return "Con grabador, cargá el canal (o una ruta RTSP propia).";
        }
        if (c.ModeloCalidadId is { } modeloId)
        {
            var modelo = await _unitOfWork.ModelosCalidad.GetByIdAsync(modeloId, ct);
            if (modelo == null || !modelo.Activo)
                return "El modelo de calidad no existe o está desactivado.";
        }

        if (c.CuentaProduccionOficial && c.Magnitud != null
            && await _unitOfWork.Camaras.GetOficialAsync(c.LineaId, c.Magnitud, idActual, ct) is { } oficial)
            return $"La producción oficial de {EficienciaCamaraCalculador.Unidad(c.Magnitud)} de {linea.Nombre} ya la cuenta la cámara " +
                   $"{oficial.Codigo}. Una sola por línea y magnitud: sacale el tilde a esa primero.";
        return null;
    }

    /// <summary>
    /// T-1143 (punto 3): la producción oficial sólo con una combinación de método y magnitud validada. Una cámara que ya era
    /// oficial con la misma combinación se sigue pudiendo guardar (dato de antes de la regla: no se rompe, avisa).
    /// </summary>
    private string? MotivoNoOficial(Camara c, bool eraOficial, string? metodoAnterior, string? magnitudAnterior) =>
        c.CuentaProduccionOficial
        && !DeteccionMagnitudReglas.PuedeSerOficial(c.MetodoDeteccion, c.Magnitud, _validadas, eraOficial, metodoAnterior, magnitudAnterior)
            ? DeteccionMagnitudReglas.MotivoNoOficial(c.MetodoDeteccion, c.Magnitud, _validadas)
            : null;

    /// <summary>Código que ya usa otra cámara (409). Sin código no hay nada que comparar: se genera al guardar (T-1118).</summary>
    private async Task<string?> MotivoCodigoDuplicadoAsync(Camara c, int? idActual, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(c.Codigo))
            return null;
        var existente = await _unitOfWork.Camaras.GetByCodigoAsync(c.Codigo, ct);
        return existente != null && existente.CamaraId != idActual
            ? $"Ya hay una cámara con el código {c.Codigo} ({existente.Nombre})."
            : null;
    }

    private async Task<string?> MotivoCodigoDuplicadoAsync(Grabador g, int? idActual, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(g.Codigo))
            return null;
        var existente = await _unitOfWork.Grabadores.GetByCodigoAsync(g.Codigo, ct);
        return existente != null && existente.GrabadorId != idActual
            ? $"Ya hay un grabador con el código {g.Codigo} ({existente.Nombre})."
            : null;
    }

    private async Task<bool> TieneDatosAsync(int camaraId, CancellationToken ct) =>
        await _unitOfWork.ConteosCamaraMinuto.ExistsAsync(m => m.CamaraId == camaraId, ct)
        || await _unitOfWork.ParadasCamara.ExistsAsync(p => p.CamaraId == camaraId, ct);

    /// <summary>Lo que ve la Web: nunca la clave, sólo si está cargada.</summary>
    private static GrabadorDto ADto(Grabador g, int camaras) => new()
    {
        GrabadorId = g.GrabadorId,
        Codigo = g.Codigo,
        Nombre = g.Nombre,
        Tipo = g.Tipo,
        Host = g.Host,
        PuertoRtsp = g.PuertoRtsp,
        Credencial = g.Credencial,
        Usuario = g.Usuario,
        TieneClave = g.ClaveCifrada != null,
        PlantillaRutaRtsp = g.PlantillaRutaRtsp,
        PlantillaEfectiva = CamaraReglas.PlantillaEfectiva(g),
        Activo = g.Activo,
        Camaras = camaras
    };

    private CamaraDto ADto(Camara c, DateTimeOffset ahora)
    {
        var umbral = DetencionCamaraReglas.UmbralSegundos(c);
        var calibracion = CalibracionCamaraReglas.Leer(c.CalibracionJson).Calibracion;
        return new CamaraDto
        {
            CamaraId = c.CamaraId,
            Codigo = c.Codigo,
            Nombre = c.Nombre,
            LineaId = c.LineaId,
            LineaNombre = c.Linea?.Nombre ?? string.Empty,
            EquipoId = c.EquipoId,
            EquipoNombre = c.Equipo?.Nombre,
            GrabadorId = c.GrabadorId,
            GrabadorNombre = c.Grabador?.Nombre,
            NumeroCanalGrabador = c.NumeroCanalGrabador,
            StreamGrabador = c.StreamGrabador,
            RutaRtsp = c.RutaRtsp,
            RutaEfectiva = CamaraReglas.RutaEfectiva(c),
            DetectaParadas = c.DetectaParadas,
            CreaDetenciones = c.CreaDetenciones,
            UmbralDetencionSegundos = c.UmbralDetencionSegundos,
            UmbralSegundos = umbral,
            UmbralTexto = DetencionCamaraReglas.TextoUmbral(umbral),
            Cuenta = c.Cuenta,
            Magnitud = c.Magnitud,
            MetodoDeteccion = c.MetodoDeteccion,
            CantidadCarriles = c.CantidadCarriles,
            CuentaProduccionOficial = c.CuentaProduccionOficial,
            ControlaCalidad = c.ControlaCalidad,
            ModeloCalidadId = c.ModeloCalidadId,
            ModeloCalidadNombre = c.ModeloCalidad?.Nombre,
            Funcion = FuncionCompatible(c),
            Calibracion = calibracion,
            AvisoCalibracion = CalibracionCamaraReglas.AvisoSinRodillo(calibracion, c.MetodoDeteccion, c.DetectaParadas),
            AvisoMagnitud = !c.Cuenta ? null
                : c.CuentaProduccionOficial ? DeteccionMagnitudReglas.AvisoOficialExistente(c.MetodoDeteccion, c.Magnitud, _validadas)
                : DeteccionMagnitudReglas.Aviso(c.MetodoDeteccion, c.Magnitud, _validadas),
            Habilitada = c.Habilitada,
            Activo = c.Activo,
            UltimoDatoRecibido = HoraPlanta.En(c.UltimoDatoRecibido, _zonaPlanta),
            MinutosDesdeUltimoDato = c.UltimoDatoRecibido is { } u ? (int)Math.Max(0, Math.Floor((ahora - u).TotalMinutes)) : null,
            EstadoUltimoDato = CamaraReglas.EstadoUltimoDato(c.UltimoDatoRecibido, ahora)
        };
    }
}
