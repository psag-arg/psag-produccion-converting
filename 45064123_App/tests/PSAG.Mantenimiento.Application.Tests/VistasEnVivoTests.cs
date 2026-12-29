using PSAG.Mantenimiento.Application.Services.Implementations;

namespace PSAG.Mantenimiento.Application.Tests;

/// <summary>Vista casi en vivo: efímera, en memoria, sólo mientras alguien mira y con tope de cámaras.</summary>
public class VistasEnVivoTests
{
    private DateTimeOffset _ahora = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 0xFF, 0xD9];

    [Fact]
    public void SoloGuardaFotosDeCamarasQueAlguienMira()
    {
        var v = new VistasEnVivo(() => _ahora);
        Assert.False(v.Guardar(8, Jpeg));               // nadie mira: se descarta
        Assert.Null(v.Mirar(8)!.Foto);
        Assert.True(v.Guardar(8, Jpeg));
        var estado = v.Mirar(8)!;
        Assert.Equal(Jpeg, estado.Foto);
        Assert.False(estado.Vieja);
        Assert.Equal([8], v.Miradas());
    }

    [Fact]
    public void IdDe_PorCodigo_SoloSiSeMira()
    {
        var v = new VistasEnVivo(() => _ahora);
        Assert.Null(v.IdDe("T2-CAM08"));
        v.Mirar(8, "T2-CAM08");
        Assert.Equal(8, v.IdDe("t2-cam08 "));
        Assert.True(v.SeMira(8));
        Assert.Null(v.IdDe("T2-CAM10"));
    }

    [Fact]
    public void Renombrar_LaVistaSigue_PorCamaraId_YAceptaCodigoNuevoYAnterior()
    {
        var v = new VistasEnVivo(() => _ahora);
        v.Mirar(4, "T3-CAM28");
        v.ActualizarCodigo(4, "T3-CAM29");
        Assert.Equal(4, v.IdDe("T3-CAM29"));
        Assert.Equal(4, v.IdDe("t3-cam28"));            // envío en vuelo con el código viejo
        Assert.True(v.Guardar(4, Jpeg));
        v.ActualizarCodigo(99, "X");                    // nadie la mira: no la crea
        Assert.Equal([4], v.Miradas());
    }

    [Fact]
    public void VistaVencidaSinLimpiar_NoCuentaComoMirada_ParaQueSeVuelvaALeerLaBase()
    {
        var v = new VistasEnVivo(() => _ahora);
        v.Mirar(4, "T3-CAM28");
        _ahora = _ahora.AddSeconds(VistasEnVivo.SegundosSinMirar + 1);
        Assert.False(v.SeMira(4));                      // antes: true hasta que alguien limpiara
        v.Mirar(4, "T3-CAM29");
        Assert.Equal(4, v.IdDe("T3-CAM29"));
        Assert.Null(v.IdDe("T3-CAM28"));
    }

    [Fact]
    public void ComoMuchoDosCamarasALaVez()
    {
        var v = new VistasEnVivo(() => _ahora);
        Assert.NotNull(v.Mirar(8));
        Assert.NotNull(v.Mirar(10));
        Assert.Null(v.Mirar(7));                        // la tercera espera
        Assert.NotNull(v.Mirar(8));                     // las que ya se miran siguen
    }

    [Fact]
    public void SinMirar15Segundos_SeDescarta_YLiberaElLugar()
    {
        var v = new VistasEnVivo(() => _ahora);
        v.Mirar(8);
        v.Guardar(8, Jpeg);
        v.Mirar(10);
        _ahora = _ahora.AddSeconds(VistasEnVivo.SegundosSinMirar + 1);
        Assert.Empty(v.Miradas());
        Assert.NotNull(v.Mirar(7));
        Assert.Null(v.Mirar(8)!.Foto);                  // la foto vieja no quedó guardada
    }

    [Fact]
    public void FotoVieja_YError()
    {
        var v = new VistasEnVivo(() => _ahora);
        v.Mirar(8);
        v.Guardar(8, Jpeg);
        _ahora = _ahora.AddSeconds(VistasEnVivo.SegundosFotoVieja + 1);
        Assert.True(v.Mirar(8)!.Vieja);
        Assert.True(v.RegistrarError(8, "No llega imagen de la cámara."));
        Assert.Equal("No llega imagen de la cámara.", v.Mirar(8)!.Error);
        v.Guardar(8, Jpeg);
        Assert.Null(v.Mirar(8)!.Error);                 // una foto nueva limpia el error
    }

    [Fact]
    public void EsJpeg()
    {
        Assert.True(VistasEnVivo.EsJpeg(Jpeg));
        Assert.False(VistasEnVivo.EsJpeg("<html>"u8));
    }
}
