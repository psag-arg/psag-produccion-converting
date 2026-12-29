using Microsoft.AspNetCore.Mvc;
using PSAG.Mantenimiento.Domain.Services;

namespace PSAG.Mantenimiento.Api.Controllers;

/// <summary>
/// T-1253: 400 de campos obligatorios de una declaración de detención, con el mismo formato que las validaciones de
/// ASP.NET (<c>errors: { campo: [mensaje] }</c>) y un <c>detail</c> en castellano que la Web muestra tal cual.
/// </summary>
internal static class CamposObligatorios
{
    public static BadRequestObjectResult Respuesta(IReadOnlyDictionary<string, string[]> faltan, string? instancia) =>
        new(new ValidationProblemDetails(faltan.ToDictionary(f => f.Key, f => f.Value))
        {
            Title = DeclaracionCamposReglas.TituloFaltanDatos,
            Detail = DeclaracionCamposReglas.Resumen(faltan),
            Status = StatusCodes.Status400BadRequest,
            Instance = instancia
        });
}
