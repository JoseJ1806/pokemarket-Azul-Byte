using System.Diagnostics;

namespace PokeArena.Api.Shared.Observability;

// MIDDLEWARE: escribe UNA línea de log por solicitud con método, ruta, código de respuesta y
// duración. Es el "mapa" para empezar a investigar: dice qué se pidió, qué se respondió y cuánto
// tardó; el detalle de lo que pasó adentro lo escriben los casos de uso con su propio ILogger.
//
// Debe ir DESPUÉS del middleware de correlación (para que la línea lleve el identificador) y
// ANTES del manejador de excepciones (para que vea el código final, por ejemplo 500).
//
// Privacidad: solo se registra la ruta, nunca la cadena de consulta (query string) ni los
// encabezados, porque ahí pueden viajar tokens u otros datos sensibles.
public sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        // Los archivos estáticos (las imágenes de las cartas) harían demasiado ruido.
        if (context.Request.Path.StartsWithSegments("/uploads"))
        {
            await next(context);
            return;
        }

        var start = Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var statusCode = context.Response.StatusCode;

            // Un 5xx es Warning aquí; el error con su traza completa ya lo escribió el manejador
            // global de excepciones, así que no se repite como Error.
            var level = statusCode >= 500 ? LogLevel.Warning : LogLevel.Information;

            logger.Log(
                level,
                "HTTP {Method} {Path} respondió {StatusCode} en {ElapsedMs} ms",
                context.Request.Method,
                context.Request.Path.Value,
                statusCode,
                Math.Round(elapsedMs, 1));
        }
    }
}