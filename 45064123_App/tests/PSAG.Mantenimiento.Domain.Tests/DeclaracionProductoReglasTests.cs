using PSAG.Mantenimiento.Domain.Entities;
using PSAG.Mantenimiento.Domain.Enums;
using PSAG.Mantenimiento.Domain.Services;
using R = PSAG.Mantenimiento.Domain.Services.DeclaracionProductoReglas;

namespace PSAG.Mantenimiento.Domain.Tests;

/// <summary>
/// T-1114 · "¿Desde qué hora corre este producto?" al entrar al turno: regla de corte / reemplazo de tramos. T1 05–13 del
/// 19/11, planta UTC-3.
/// </summary>
public class DeclaracionProductoReglasTests
{
    private static readonly TimeZoneInfo Zona = TimeZoneInfo.CreateCustomTimeZone("Planta-Test", TimeSpan.FromHours(-3), "Planta", "Planta");
    private static DateTimeOffset H(int hora, int minuto = 0, int segundo = 0, int dia = 19) => new(2026, 11, dia, hora, minuto, segundo, TimeSpan.FromHours(-3));
    private static readonly DateTimeOffset Inicio = H(5);
    private static readonly DateTimeOffset Fin = H(13);
    private const string Yo = "oper-2";
    private const string Otro = "oper-1";

    private static TurnoProduccionProducto Tramo(string nombre, DateTimeOffset desde, OrigenTramoProducto origen, string declaradoPor,
        string? confirmadoPor = null, DateTimeOffset? hasta = null, long id = 1) => new()
    {
        TurnoProduccionProductoId = id, Desde = desde, Hasta = hasta, Origen = origen, DeclaradoPorUsuarioId = declaradoPor,
        ConfirmadoPorUsuarioId = confirmadoPor, ProductoMaestro = new ProductoMaestro { Nombre = nombre }
    };

    private static TurnoProduccionProducto Heredado() => Tramo("SH 30", Inicio, OrigenTramoProducto.HEREDADO, "SISTEMA");

    private static ResultadoDeclaracionProducto Planificar(IEnumerable<TurnoProduccionProducto> tramos, string? opcion, string? hora, DateTimeOffset ahora) =>
        R.Planificar(R.Limites(Inicio, Fin, tramos, Yo), opcion, hora, ahora, Zona, "SH 50");

    [Fact]
    public void Heredado_DesdeElInicio_LoAnula_YEsLaOpcionSugerida()
    {
        var heredado = Heredado();
        var limites = R.Limites(Inicio, Fin, [heredado], Yo);
        Assert.Equal(R.Inicio, R.OpcionSugerida(limites));
        Assert.True(limites.ReemplazoEsInicioDelTurno);

        var r = Planificar([heredado], R.Inicio, null, H(5, 20));
        var plan = Assert.IsType<PlanDeclaracionProducto>(r.Plan);
        Assert.Equal(Inicio, plan.Desde);
        Assert.Same(heredado, plan.Anula);
        Assert.Null(plan.Corta);
        Assert.Equal(OrigenTramoProducto.LOGIN, plan.Origen);
        Assert.Equal("Declarado al entrar: corre desde el inicio del turno (05:00); reemplaza SH 30 (heredado, sin confirmar).", plan.Motivo);

        // Sin opción (cliente viejo): la sugerida.
        Assert.Same(heredado, Planificar([heredado], null, null, H(5, 20)).Plan!.Anula);
    }

    [Fact]
    public void Heredado_DesdeAhora_LoConfirmaHastaAhora_YLoCorta()
    {
        var heredado = Heredado();
        var plan = Planificar([heredado], R.Ahora, null, H(5, 20, 15)).Plan!;
        Assert.Equal(H(5, 20, 15), plan.Desde);
        Assert.Same(heredado, plan.Corta);
        Assert.True(plan.ConfirmaCortado);
        Assert.Null(plan.Anula);
        Assert.Equal(OrigenTramoProducto.CAMBIO, plan.Origen);
        Assert.Contains("cambio de producto desde ahora (05:20)", plan.Motivo);
        Assert.Contains("SH 30 queda hasta esa hora (confirmado)", plan.Motivo);
    }

    [Fact]
    public void OtraHora_CortaElVigenteEnEsaHora()
    {
        var heredado = Heredado();
        var plan = Planificar([heredado], R.Hora, "05:10", H(5, 20)).Plan!;
        Assert.Equal(H(5, 10), plan.Desde);
        Assert.Same(heredado, plan.Corta);
        Assert.True(plan.ConfirmaCortado);
        Assert.Contains("corre desde las 05:10 (hora indicada)", plan.Motivo);
    }

    [Fact]
    public void SinVigente_DesdeElInicio_EsDesdeQueTerminoElAnterior_YElMotivoLoDice()
    {
        // SH 30 corrió 05:00–08:00 y quedó cerrado; no hay vigente. "Desde el inicio" arranca a las 08:00.
        var cerrado = Tramo("SH 30", Inicio, OrigenTramoProducto.LOGIN, Yo, hasta: H(8));
        var plan = Planificar([cerrado], R.Inicio, null, H(10)).Plan!;
        Assert.Equal(H(8), plan.Desde);
        Assert.Equal("Declarado al entrar: corre desde que terminó el producto anterior (08:00).", plan.Motivo);
        Assert.Contains("(hora indicada)", Planificar([cerrado], R.Hora, "09:00", H(10)).Plan!.Motivo);
    }

    [Fact]
    public void HoraConSegundos_ComoLaMandaElInputTime_SeAcepta() =>
        Assert.Equal(H(5, 10), Planificar([Heredado()], R.Hora, "05:10:00", H(5, 20)).Plan!.Desde);

    [Fact]
    public void HoraIgualAlDesdeDelVigente_EsReemplazo_NoUnTramoDeCeroMinutos()
    {
        var heredado = Heredado();
        var plan = Planificar([heredado], R.Hora, "05:00", H(5, 20)).Plan!;
        Assert.Same(heredado, plan.Anula);
        Assert.Equal(Inicio, plan.Desde);

        // Tramo propio que empezó con segundos (09:15:30): "09:15" también lo reemplaza.
        var propio = Tramo("SH 30", H(9, 15, 30), OrigenTramoProducto.CAMBIO, Yo);
        var plan2 = Planificar([propio], R.Hora, "09:15", H(10)).Plan!;
        Assert.Same(propio, plan2.Anula);
        Assert.Equal(H(9, 15, 30), plan2.Desde);
        Assert.Contains("corre desde que empezó SH 30 (09:15)", plan2.Motivo);
    }

    [Fact]
    public void HoraAnteriorAlInicio_Rechazada()
    {
        var r = Planificar([Heredado()], R.Hora, "04:50", H(5, 20));
        Assert.Equal(R.CodigoAnteriorAlTurno, r.Codigo);
        Assert.Equal("La hora no puede ser anterior al inicio del turno (05:00).", r.Mensaje);
    }

    [Fact]
    public void HoraFutura_Rechazada()
    {
        var r = Planificar([Heredado()], R.Hora, "05:30", H(5, 20));
        Assert.Equal(R.CodigoFutura, r.Codigo);
        Assert.Equal("La hora no puede ser posterior a ahora (05:20).", r.Mensaje);
    }

    [Fact]
    public void Relevo_ProductoDeclaradoPorOtro_ElLimiteEsSuDesde_YNoSeOfreceDesdeElInicio()
    {
        var deOtro = Tramo("SH 30", H(9), OrigenTramoProducto.CAMBIO, Otro);
        var limites = R.Limites(Inicio, Fin, [Tramo("SH 30", Inicio, OrigenTramoProducto.HEREDADO, "SISTEMA", Otro, H(9), 2), deOtro], Yo);
        Assert.False(limites.VigenteReemplazable);
        Assert.Null(limites.DesdeReemplazo);
        Assert.Equal(H(9), limites.Minimo);
        Assert.Equal(R.Ahora, R.OpcionSugerida(limites));

        Assert.Equal(R.CodigoInicioNoDisponible, Planificar([deOtro], R.Inicio, null, H(10)).Codigo);
        Assert.Equal(R.CodigoAnteriorAlTramo, Planificar([deOtro], R.Hora, "08:30", H(10)).Codigo);
        // Igual a su Desde: sería reescribir lo que declaró el otro → rechazo (lo corrige el supervisor).
        var igual = Planificar([deOtro], R.Hora, "09:00", H(10));
        Assert.Equal(R.CodigoAnteriorAlTramo, igual.Codigo);
        Assert.Contains("Corregir producto", igual.Mensaje);

        var ok = Planificar([deOtro], R.Hora, "09:30", H(10)).Plan!;
        Assert.Same(deOtro, ok.Corta);
        Assert.False(ok.ConfirmaCortado);

        // Heredado confirmado por otro: tampoco se reemplaza.
        var confirmado = Tramo("SH 30", Inicio, OrigenTramoProducto.HEREDADO, "SISTEMA", Otro);
        Assert.False(R.Limites(Inicio, Fin, [confirmado], Yo).VigenteReemplazable);
        Assert.True(R.Limites(Inicio, Fin, [confirmado], Otro).VigenteReemplazable);
    }

    [Fact]
    public void SinProducto_DesdeElInicio_LOGIN_YNoAntesDelUltimoTramoCerrado()
    {
        var plan = Planificar([], R.Inicio, null, H(5, 20)).Plan!;
        Assert.Equal(Inicio, plan.Desde);
        Assert.Null(plan.Anula);
        Assert.Null(plan.Corta);
        Assert.Equal(OrigenTramoProducto.LOGIN, plan.Origen);

        var cerrado = Tramo("SH 30", Inicio, OrigenTramoProducto.SUPERVISOR, "sup", hasta: H(7));
        Assert.Equal(H(7), Planificar([cerrado], R.Inicio, null, H(8)).Plan!.Desde);
        Assert.Equal(R.CodigoAnteriorAlTramo, Planificar([cerrado], R.Hora, "06:00", H(8)).Codigo);
    }

    [Fact]
    public void OpcionInvalida_YHoraFaltante()
    {
        Assert.Equal(R.CodigoOpcionInvalida, Planificar([Heredado()], "AYER", null, H(6)).Codigo);
        Assert.Equal(R.CodigoHoraRequerida, Planificar([Heredado()], R.Hora, "25:99", H(6)).Codigo);
        Assert.Equal(R.CodigoHoraRequerida, Planificar([Heredado()], R.Hora, null, H(6)).Codigo);
    }

    [Theory]
    [InlineData(2, 0, 20)]   // T3 21–05: 02:00 es del día siguiente
    [InlineData(23, 30, 19)]
    [InlineData(20, 50, 19)] // antes del inicio: mismo día (se rechaza por anterior, no por futura)
    public void InstanteDeHora_T3CruzaMedianoche(int hora, int minuto, int dia)
    {
        var instante = R.InstanteDeHora(new TimeOnly(hora, minuto), H(21), H(5, dia: 20), Zona);
        Assert.Equal(H(hora, minuto, dia: dia), instante);
    }
}
