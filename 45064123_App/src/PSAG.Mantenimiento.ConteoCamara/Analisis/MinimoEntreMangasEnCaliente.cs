using System.Collections.Concurrent;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.ConteoCamara.Analisis;

/// <summary>Espejo de MinimoEntreMangasCamaraDto (GET api/camaras/configuracion/minimos-mangas, T-1217).</summary>
public sealed class MinimoEntreMangasRemoto
{
    public string Codigo { get; set; } = string.Empty;
    public double? SegundosProducto { get; set; }
    public string Origen { get; set; } = string.Empty;
    public string? Producto { get; set; }
}

/// <summary>
/// T-1217 · Mínimo entre mangas de UNA cámara, cambiable en caliente. El <see cref="ProcesadorMangas"/> lo lee en cada pulso
/// (sin lock: un double con lectura volátil); el servicio lo cambia cuando la API dice que corre otro producto. Cambiarlo no
/// reinicia la cámara, no corta el video ni toca la ventana en curso: sólo cambia el umbral de la próxima manga. Sobrevive a
/// los reinicios de la cámara (lo guarda <see cref="MinimosEntreMangas"/> por código).
/// </summary>
public sealed class MinimoEntreMangasVivo
{
    private readonly object _lock = new();
    private double? _camara;
    private double? _producto;
    private string? _nombreProducto;
    private double _efectivo = double.NaN;

    /// <summary>Segundos efectivos (producto si pisa, si no la cámara); null hasta que arranca la cámara.</summary>
    public double? Segundos
    {
        get
        {
            var v = Volatile.Read(ref _efectivo);
            return double.IsNaN(v) ? null : v;
        }
    }

    /// <summary>Efectivo con su origen; null hasta que arranca la cámara.</summary>
    internal MinimoEntreMangas? Actual
    {
        get { lock (_lock) return _camara is { } c ? MinimoEntreMangasReglas.Efectivo(c, _producto) : null; }
    }

    /// <summary>Producto que corre según la última respuesta de la API (para el log).</summary>
    public string? Producto { get { lock (_lock) return _nombreProducto; } }

    /// <summary>Texto para la línea de configuración efectiva: "1,0 s (del producto X; cámara 3,0 s)".</summary>
    public string? Descripcion
    {
        get
        {
            lock (_lock)
            {
                if (_camara is not { } c) return null;
                var e = MinimoEntreMangasReglas.Efectivo(c, _producto);
                return e.DelProducto
                    ? $"{MinimoEntreMangasReglas.Texto(e.Segundos)} (del producto {_nombreProducto ?? "?"}; cámara {MinimoEntreMangasReglas.Texto(c)})"
                    : $"{MinimoEntreMangasReglas.Texto(e.Segundos)} (de la cámara{(_nombreProducto != null ? $"; producto {_nombreProducto} sin mínimo propio" : "")})";
            }
        }
    }

    /// <summary>Al crear el procesador: el mínimo de la cámara (calibración efectiva).</summary>
    public void FijarCamara(double segundosCamara)
    {
        lock (_lock)
        {
            _camara = segundosCamara;
            Recalcular();
        }
    }

    /// <summary>
    /// Lo que dice la API para esta cámara. Devuelve el texto del cambio si cambió el efectivo de una cámara que ya corre
    /// (para loguear); null si no cambió o la cámara todavía no arrancó (se ve en su configuración efectiva al arrancar).
    /// </summary>
    public string? Actualizar(string codigo, double? segundosProducto, string? producto)
    {
        lock (_lock)
        {
            var antes = Segundos;
            _producto = MinimoEntreMangasReglas.PisaAlDeLaCamara(segundosProducto) ? segundosProducto : null;
            _nombreProducto = producto;
            Recalcular();
            var despues = Segundos;
            if (antes is not { } a || despues is not { } d || a == d)
                return null;
            var origen = _producto != null
                ? $"producto {producto ?? "?"}"
                : producto != null ? $"el de la cámara; producto {producto} sin mínimo propio" : "el de la cámara; sin producto";
            return $"{codigo}: mínimo entre mangas {MinimoEntreMangasReglas.Numero(a)} → {MinimoEntreMangasReglas.Numero(d)} s ({origen})";
        }
    }

    private void Recalcular() =>
        Volatile.Write(ref _efectivo, _camara is { } c ? MinimoEntreMangasReglas.Efectivo(c, _producto).Segundos : double.NaN);
}

/// <summary>
/// T-1217 · Mínimos entre mangas de todas las cámaras (por código), compartidos entre el refresco de la configuración
/// (cada Api:MinutosRefrescoConfiguracion), el refresco liviano (cada Api:SegundosRefrescoMinimoEntreMangas) y los
/// procesadores. Si la API no responde no se llama: queda el último valor conocido.
/// </summary>
public sealed class MinimosEntreMangas
{
    private readonly ConcurrentDictionary<string, MinimoEntreMangasVivo> _camaras = new(StringComparer.OrdinalIgnoreCase);

    public MinimoEntreMangasVivo De(string codigo) => _camaras.GetOrAdd(codigo, _ => new MinimoEntreMangasVivo());

    /// <summary>Desde la configuración completa: cada cámara con su valor (las que no toman el del producto quedan con el suyo).</summary>
    public List<string> Aplicar(IEnumerable<CamaraRemota> camaras) =>
        Aplicar(camaras.Select(c => (c.Codigo, c.OrigenMinimoEntreMangas != null ? c.SegundosMinimosEntreMangasProducto : null, c.ProductoMinimoEntreMangas)));

    /// <summary>
    /// Desde el endpoint liviano: trae TODAS las cámaras que toman el del producto; las conocidas que no vienen vuelven a
    /// usar el suyo. Devuelve los cambios para el log.
    /// </summary>
    public List<string> Aplicar(IEnumerable<MinimoEntreMangasRemoto> minimos)
    {
        var lista = minimos.ToList();
        var vienen = lista.Select(m => m.Codigo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Aplicar(lista.Select(m => (m.Codigo, m.SegundosProducto, m.Producto))
            .Concat(_camaras.Keys.Where(k => !vienen.Contains(k)).Select(k => (k, (double?)null, (string?)null))));
    }

    private List<string> Aplicar(IEnumerable<(string Codigo, double? Segundos, string? Producto)> valores)
    {
        var cambios = new List<string>();
        foreach (var (codigo, segundos, producto) in valores)
            if (De(codigo).Actualizar(codigo, segundos, producto) is { } cambio)
                cambios.Add(cambio);
        return cambios;
    }
}
