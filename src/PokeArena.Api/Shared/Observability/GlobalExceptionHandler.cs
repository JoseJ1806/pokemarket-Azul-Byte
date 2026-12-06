using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace PokeArena.Api.Shared.Observability;

// MANEJADOR GLOBAL DE EXCEPCIONES (RNF-API-03 y RNF-OBS-02).
//
// Qué resuelve: los errores de NEGOCIO ya no son excepciones; los casos de uso devuelven un
// DomainError y ProblemResults lo traduce. Esto cubre lo que SÍ es inesperado: una caída de la
// base de datos, un bug, un valor nulo. Antes ese error salía como una respuesta 500 sin formato
// y sin dejar rastro en los logs. Ahora:
//   1. Se escribe UN log de nivel Error con la excepción completa y el identificador de correlación.
//   2. El cliente recibe un ProblemDetails (el mismo formato que el resto de la API) con un mensaje
//      GENÉRICO: nunca se expone el mensaje ni la traza de la excepción fuera de desarrollo.
//   3. La respuesta incluye correlationId, para que quien reporta el problema lo pueda indicar y
//      el equipo encuentre el log exacto.
public sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IHostEnvironment environment) : IExceptionHandler
{
    public const string InternalErrorCode = "internal-error";
    public const string InvalidRequestCode = "invalid-request";

    // Código no estándar que usan nginx y otros para "el cliente cerró la conexión".
    private const int ClientClosedRequest = 499;

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // El jugador cerró la pestaña o se le fue la red a mitad de la solicitud. No es un error
        // del servidor ni algo que alguien deba revisar, así que no se registra como Error.
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogInformation(
                "El cliente canceló la solicitud {Method} {Path}",
                httpContext.Request.Method,
                httpContext.Request.Path.Value);
            httpContext.Response.StatusCode = ClientClosedRequest;
            return true;
        }

        // Un cuerpo JSON mal formado o un parámetro ilegible es culpa del cliente (400), no un bug.
        // En desarrollo ASP.NET Core lanza esta excepción en lugar de responder 400 por sí mismo.
        var isClientError = exception is BadHttpRequestException;
        var status = exception is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError;
        var code = isClientError ? InvalidRequestCode : InternalErrorCode;

        if (isClientError)
        {
            logger.LogWarning(
                "Solicitud inválida en {Method} {Path}: {Reason}",
                httpContext.Request.Method,
                httpContext.Request.Path.Value,
                exception.Message);
        }
        else
        {
            logger.LogError(
                exception,
                "Excepción no controlada en {Method} {Path}",
                httpContext.Request.Method,
                httpContext.Request.Path.Value);
        }

        var problem = new ProblemDetails
        {
            Status = status,
            Type = $"urn:pokearena:error:{code}",
            Title = isClientError ? "Solicitud inválida" : "Error interno del servidor",
            Detail = DetailFor(exception, isClientError)
        };
        problem.Extensions["code"] = code;
        problem.Extensions["correlationId"] = httpContext.GetCorrelationId();
        problem.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(
            problem,
            (JsonSerializerOptions?)null,
            "application/problem+json",
            cancellationToken);
        return true;
    }

    // Mensaje que ve el cliente. Fuera de desarrollo, un error interno nunca revela su causa.
    private string DetailFor(Exception exception, bool isClientError)
    {
        if (isClientError || environment.IsDevelopment())
            return exception.Message;

        return "Ocurrió un error inesperado. Si el problema continúa, indica el correlationId al reportarlo.";
    }
}