using Microsoft.Extensions.Logging;
using PSAG.Mantenimiento.Application.DTOs.Camaras;
using PSAG.Mantenimiento.Application.Services.Interfaces;
using PSAG.Mantenimiento.Domain.Entities;

namespace PSAG.Mantenimiento.Application.Services.Implementations;

/// <summary>
/// Arma la conexión de un grabador para el servicio de conteo (script 48, T-1150): host, puerto, tipo y, si tiene usuario
/// y clave en la base, la clave descifrada. Sólo lo usan las respuestas de api/camaras/configuracion (clave de ingesta).
/// Descifra una vez por grabador por pedido. Si no puede descifrar, no manda la clave y manda el motivo en
/// <see cref="GrabadorConexionDto.ErrorCredenciales"/> (el servicio no cae al .env: avisa). Nunca loguea la clave.
/// </summary>
internal sealed class ConexionesGrabador
{
    private readonly IProtectorClavesGrabador? _protector;
    private readonly ILogger _logger;
    private readonly Dictionary<int, (string? Clave, string? Error)> _claves = new();

    public ConexionesGrabador(IProtectorClavesGrabador? protector, ILogger logger)
    {
        _protector = protector;
        _logger = logger;
    }

    public GrabadorConexionDto? Armar(Grabador? g)
    {
        if (g == null)
            return null;
        var dto = new GrabadorConexionDto
        {
            Codigo = g.Codigo, Tipo = g.Tipo, Host = g.Host, PuertoRtsp = g.PuertoRtsp, Credencial = g.Credencial
        };
        if (!g.TieneCredencialesEnBase)
            return dto;

        dto.Usuario = g.Usuario;
        if (!_claves.TryGetValue(g.GrabadorId, out var clave))
        {
            clave = Descifrar(g);
            _claves[g.GrabadorId] = clave;
        }
        (dto.Clave, dto.ErrorCredenciales) = clave;
        return dto;
    }

    private (string? Clave, string? Error) Descifrar(Grabador g)
    {
        if (_protector == null)
            return (null, $"La API no tiene configurada la protección de claves: no puede pasar la clave del grabador {g.Codigo}.");
        try
        {
            return (_protector.Desproteger(g.ClaveCifrada!), null);
        }
        catch (ProteccionClavesException ex)
        {
            // Sin la clave ni el texto cifrado: sólo el grabador y el motivo.
            _logger.LogWarning("No se pudo descifrar la clave del grabador {Codigo}: {Motivo}", g.Codigo, ex.Message);
            return (null, $"La API no pudo descifrar la clave del grabador {g.Codigo} ({ex.Message}). Volvé a cargarla en Maestros → Cámaras → Grabadores.");
        }
    }
}
