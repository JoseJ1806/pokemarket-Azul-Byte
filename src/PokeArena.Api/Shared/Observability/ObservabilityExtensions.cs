using System.Text.Encodings.Web;
using System.Text.Json;

namespace PokeArena.Api.Shared.Observability;

// PUNTO ÚNICO DE CONFIGURACIÓN de la observabilidad (logs y errores). Program.cs solo llama a
// estos dos métodos; así el resto del equipo no tiene que conocer los detalles.
//
//   builder.AddObservability();   // al registrar los servicios
//   app.UseObservability();       // al armar la tubería, antes de todo lo demás
public static class ObservabilityExtensions
{
    // Clave de configuración para elegir el formato. Si no se define, se usa JSON en cualquier
    // ambiente que no sea Development y texto legible en Development.
    public const string JsonLogsSetting = "Observability:JsonLogs";

    public static WebApplicationBuilder AddObservability(this WebApplicationBuilder builder)
    {
        // Los logs salen por la salida estándar (consola) y no a un archivo: así los recoge
        // directamente la plataforma donde corra la API (Docker, Azure Container Apps) sin tener
        // que administrar rutas, rotación ni permisos de disco. Con 2 o más instancias (D-05),
        // cada una escribe su propia salida y el identificador de correlación permite seguir una
        // solicitud entre todas.
        builder.Logging.ClearProviders();

        var jsonLogs = builder.Configuration.GetValue(JsonLogsSetting, !builder.Environment.IsDevelopment());
        if (jsonLogs)
        {
            // Estructurado (RNF-OBS-02): una línea JSON por log, con el mensaje, el nivel, los
            // valores de cada {Marcador} como propiedades y los ámbitos (incluido CorrelationId).
            builder.Logging.AddJsonConsole(options =>
            {
                options.IncludeScopes = true;
                options.UseUtcTimestamp = true;
                options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

                // Sin esto, las tildes y la ñ salen como \u00F3 (es JSON válido, pero ilegible al
                // buscar un mensaje en español en los logs).
                options.JsonWriterOptions = new JsonWriterOptions
                {
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
            });
        }
        else
        {
            // Texto en una sola línea, legible para quien desarrolla; también muestra los ámbitos.
            builder.Logging.AddSimpleConsole(options =>
            {
                options.IncludeScopes = true;
                options.SingleLine = true;
                options.TimestampFormat = "HH:mm:ss ";
            });
        }

        // El manejador global necesita el servicio de ProblemDetails para el caso en que él mismo
        // no atrape la excepción.
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        builder.Services.AddProblemDetails();
        return builder;
    }

    // El ORDEN importa: primero el identificador (para que todo lo demás lo tenga), luego la línea
    // por solicitud (para que vea el código final) y al final el manejador de excepciones, que
    // envuelve al resto de la tubería.
    public static WebApplication UseObservability(this WebApplication app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseMiddleware<RequestLoggingMiddleware>();
        app.UseExceptionHandler();
        return app;
    }
}