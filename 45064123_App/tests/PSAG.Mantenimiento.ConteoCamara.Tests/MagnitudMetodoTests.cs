using System.Reflection;
using PSAG.Mantenimiento.ConteoCamara.Analisis;

namespace PSAG.Mantenimiento.ConteoCamara.Tests;

/// <summary>
/// T-1143 (punto 3) · Documenta el comportamiento ACTUAL (no lo cambia): el servicio elige el algoritmo por el método de
/// detección de Maestros → Cámaras, no por la magnitud. Con PASOS, mangas, paquetes, pallets y bolsones van al mismo
/// <see cref="ProcesadorMangas"/> (pulsos en una zona) y cuentan igual el mismo video; la magnitud es sólo la etiqueta.
/// Con CARRILES va a <see cref="ProcesadorConteo"/>. Ver docs/CONTEO_CAMARA.md, sección 13.
/// </summary>
public class MagnitudMetodoTests
{
    private static CamaraRemota Remota(string magnitud, string metodo, bool paradas = true) => new()
    {
        Codigo = "T2-CAMXX", Nombre = "Prueba", LineaId = 1, Funcion = "CONTEO", Cuenta = true, Magnitud = magnitud,
        MetodoDeteccion = metodo, DetectaParadas = paradas
    };

    /// <summary>La cámara que correría el servicio con la calibración local de la 10 (zonas de prueba) y esa remota.</summary>
    private static OpcionesConteo Plan(CamaraRemota remota, Action<OpcionesConteo>? local = null)
    {
        var o = Camara10.Opciones();
        o.Camara = remota.Codigo;
        local?.Invoke(o);
        var (correr, sin) = PlanCamaras.Elegir([o], [remota]);
        Assert.Empty(sin);
        return Assert.Single(correr);
    }

    private static IAnalizadorCuadros Analizador(VigilanteVideo cadena) =>
        (IAnalizadorCuadros)typeof(VigilanteVideo).GetField("_analizador", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cadena)!;

    [Theory]
    [InlineData("MANGAS")]
    [InlineData("PAQUETES")]
    [InlineData("PALLETS")]
    [InlineData("BOLSONES")]
    [InlineData("ROLLOS")]
    public void Pasos_CualquierMagnitud_UsaElAlgoritmoDeMangas(string magnitud)
    {
        var o = Plan(Remota(magnitud, "PASOS"));

        Assert.Equal(MetodosConteo.Mangas, o.Metodo);
        Assert.IsType<ProcesadorMangas>(Analizador(Analizadores.Crear(o, new Captura())));
    }

    [Fact]
    public void BolsonesPorPasos_ConLaCalibracionLocalDeBolsonesYSinParadas_TambienEsProcesadorMangas()
    {
        var o = Plan(Remota("BOLSONES", "PASOS", paradas: false), l => l.Metodo = MetodosConteo.Bolsones);

        Assert.Equal(MetodosConteo.Bolsones, o.Metodo);
        Assert.IsType<ProcesadorMangas>(Analizador(Analizadores.Crear(o, new Captura())));
    }

    [Theory]
    [InlineData("ROLLOS")]
    [InlineData("PALLETS")]
    public void Carriles_CualquierMagnitud_UsaElAlgoritmoDeCarriles(string magnitud)
    {
        var o = Plan(Remota(magnitud, "CARRILES"), l =>
            l.Zonas.Carriles = [new ZonaCarril { Carril = 1, X = 10, Y = 10 }, new ZonaCarril { Carril = 2, X = 20, Y = 10 }]);

        Assert.Equal(MetodosConteo.Carriles, o.Metodo);
        Assert.IsType<ProcesadorConteo>(Analizador(Analizadores.Crear(o, new Captura())));
    }

    [Fact]
    public void Pasos_PalletsYPaquetesCuentanLoMismoQueMangasConElMismoVideo()
    {
        double Contar(string magnitud)
        {
            var salida = new Captura();
            var cadena = Analizadores.Crear(Plan(Remota(magnitud, "PASOS")), salida);
            var cam = new Camara10();
            var t = cam.Pasar(cadena, 0, 120, periodo: 2.7);
            cam.Pasar(cadena, t, 60, periodo: 5);
            cadena.CortarSenal(final: true);
            return salida.Minutos_.Sum(m => m.Rollos);
        }

        var mangas = Contar("MANGAS");
        Assert.True(mangas > 0);
        Assert.Equal(mangas, Contar("PALLETS"));
        Assert.Equal(mangas, Contar("PAQUETES"));
    }
}
