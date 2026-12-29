using System.Collections.Concurrent;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

/// <summary>
/// Vista "casi en vivo" de Maestros → Cámaras (una foto por segundo): estado EFÍMERO en memoria de la API, nada en base
/// ni en disco. Cada cámara que alguien mira tiene la última foto que subió el servicio de conteo. Si nadie la mira en
/// <see cref="SegundosSinMirar"/>, deja de pedirse y se descarta. Como mucho <see cref="CamarasALaVez"/> a la vez, para no
/// cargar al grabador. Singleton.
/// </summary>
public sealed class VistasEnVivo
{
    public const int SegundosSinMirar = 15;
    public const int CamarasALaVez = 2;

    /// <summary>Una foto (JPEG de ~50 KB del stream secundario) no puede pesar más que esto.</summary>
    public const int BytesMaximo = 2 * 1024 * 1024;

    /// <summary>Sin foto nueva en este tiempo, la que hay se considera vieja (el servicio dejó de mandar).</summary>
    public const int SegundosFotoVieja = 10;

    private sealed class Vista
    {
        public DateTimeOffset UltimoInteres;
        public string Codigo = string.Empty;
        /// <summary>El código antes de renombrar la cámara (T-1218): un envío en vuelo con el viejo no se pierde.</summary>
        public string? CodigoAnterior;
        public byte[]? Foto;
        public DateTimeOffset? FechaFoto;
        public string? Error;
    }

    private readonly ConcurrentDictionary<int, Vista> _vistas = new();
    private readonly Func<DateTimeOffset> _ahora;
    private readonly object _alta = new();

    public VistasEnVivo() : this(() => DateTimeOffset.UtcNow)
    {
    }

    public VistasEnVivo(Func<DateTimeOffset> ahora) => _ahora = ahora;

    public sealed record Estado(byte[]? Foto, DateTimeOffset? FechaFoto, string? Error, bool Vieja);

    /// <summary>
    /// Alguien está mirando la cámara: renueva el interés y devuelve la última foto. Null si ya hay
    /// <see cref="CamarasALaVez"/> cámaras mirándose (y ésta no es una de ellas).
    /// </summary>
    public Estado? Mirar(int camaraId, string codigo = "")
    {
        var ahora = _ahora();
        Vista vista;
        lock (_alta)
        {
            // Bajo el mismo lock: si no, otro hilo podría descartar la vista justo después de renovarle el interés.
            Limpiar(ahora);
            if (!_vistas.TryGetValue(camaraId, out vista!))
            {
                if (_vistas.Count >= CamarasALaVez)
                    return null;
                vista = new Vista { Codigo = codigo };
                _vistas[camaraId] = vista;
            }
            vista.UltimoInteres = ahora;
        }
        var vieja = vista.FechaFoto is { } f && ahora - f > TimeSpan.FromSeconds(SegundosFotoVieja);
        return new Estado(vista.Foto, vista.FechaFoto, vista.Error, vieja);
    }

    /// <summary>Cámaras que alguien está mirando (para el servicio).</summary>
    public IReadOnlyList<int> Miradas()
    {
        lock (_alta)
        {
            Limpiar(_ahora());
            return _vistas.Keys.ToList();
        }
    }

    /// <summary>Ya se está mirando (no hace falta volver a validar la cámara contra la base).</summary>
    /// <remarks>
    /// T-1218: una vista vencida (nadie la miró en <see cref="SegundosSinMirar"/>) no cuenta aunque todavía no se haya
    /// limpiado: si no, al volver a abrir se armaba sin código (la API no leía la base) y no aceptaba fotos.
    /// </remarks>
    public bool SeMira(int camaraId) =>
        _vistas.TryGetValue(camaraId, out var vista) && _ahora() - vista.UltimoInteres <= TimeSpan.FromSeconds(SegundosSinMirar);

    /// <summary>
    /// La cámara de ese código que se está mirando, o null. Sin ir a la base: son como mucho 2. La vista se identifica por
    /// CamaraId; el código es el último que se le pasó al servicio (<see cref="ActualizarCodigo"/>) o el anterior a renombrar.
    /// </summary>
    public int? IdDe(string codigo)
    {
        var c = codigo.Trim();
        foreach (var (id, vista) in _vistas)
            if (string.Equals(vista.Codigo, c, StringComparison.OrdinalIgnoreCase))
                return id;
        foreach (var (id, vista) in _vistas)
            if (string.Equals(vista.CodigoAnterior, c, StringComparison.OrdinalIgnoreCase))
                return id;
        return null;
    }

    /// <summary>
    /// T-1218: el código actual de la cámara (de la base, cada vez que el servicio pide la lista). Si la renombraron
    /// mientras alguien la mira, la vista sigue (es por CamaraId) y acepta el código nuevo y el anterior.
    /// </summary>
    public void ActualizarCodigo(int camaraId, string codigo)
    {
        if (!_vistas.TryGetValue(camaraId, out var vista) || string.IsNullOrWhiteSpace(codigo))
            return;
        var nuevo = codigo.Trim();
        if (string.Equals(vista.Codigo, nuevo, StringComparison.OrdinalIgnoreCase))
            return;
        if (!string.IsNullOrEmpty(vista.Codigo))
            vista.CodigoAnterior = vista.Codigo;
        vista.Codigo = nuevo;
    }

    /// <summary>El servicio subió una foto. False si nadie la está mirando (se descarta).</summary>
    public bool Guardar(int camaraId, byte[] foto)
    {
        if (!_vistas.TryGetValue(camaraId, out var vista))
            return false;
        vista.Foto = foto;
        vista.FechaFoto = _ahora();
        vista.Error = null;
        return true;
    }

    /// <summary>El servicio no pudo leer la cámara.</summary>
    public bool RegistrarError(int camaraId, string mensaje)
    {
        if (!_vistas.TryGetValue(camaraId, out var vista))
            return false;
        vista.Error = mensaje;
        return true;
    }

    private void Limpiar(DateTimeOffset ahora)
    {
        foreach (var (id, vista) in _vistas)
            if (ahora - vista.UltimoInteres > TimeSpan.FromSeconds(SegundosSinMirar))
                _vistas.TryRemove(id, out _);
    }

    /// <summary>Es un JPEG (empieza con FF D8 FF).</summary>
    public static bool EsJpeg(ReadOnlySpan<byte> b) => b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
}
