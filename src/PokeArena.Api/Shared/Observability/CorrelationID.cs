using System.Collections;
using System.Text.RegularExpressions;

namespace PokeArena.Api.Shared.Observability;

// IDENTIFICADOR DE CORRELACIÓN (RNF-OBS-01 y RNF-OBS-02).
//
// Qué es: un texto corto que identifica UNA solicitud de principio a fin. Todo log que se
// escribe mientras se atiende esa solicitud lleva ese mismo identificador, y la respuesta lo
// devuelve en el encabezado X-Correlation-Id. Así, ante un error, se busca ese identificador en
// los logs y aparece todo lo que pasó, sin importar qué instancia de la API la atendió.
//
// De dónde sale: si quien llama (el balanceador, otra instancia o el cliente) ya manda el
// encabezado X-Correlation-Id con un valor válido, se respeta; si no, se genera uno nuevo.
public static class CorrelationId
{
    public const string HeaderName = "X-Correlation-Id";

    // Clave con la que se guarda en HttpContext.Items y nombre con que aparece en los logs.
    public const string ItemKey = "PokeArena.CorrelationId";
    public const string LogKey = "CorrelationId";

    // Solo letras, números, punto, guion y guion bajo, hasta 64 caracteres. Un valor que venga
    // del exterior se valida porque termina escrito en los logs: sin esta regla, alguien podría
    // meter saltos de línea o texto engañoso (inyección en logs).
    private static readonly Regex ValidFormat = new("^[A-Za-z0-9._-]{1,64}$", RegexOptions.Compiled);

    // Devuelve el valor entrante si es válido; si no, genera uno nuevo.
    public static string FromHeaderOrNew(string? incoming) =>
        incoming is not null && ValidFormat.IsMatch(incoming)
            ? incoming
            : Guid.NewGuid().ToString("N");

    // Lee el identificador de la solicitud actual. Fuera del flujo normal (por ejemplo, en una
    // prueba que no pasó por el middleware) devuelve el TraceIdentifier de ASP.NET Core.
    public static string Get(HttpContext context) =>
        context.Items.TryGetValue(ItemKey, out var value) && value is string id
            ? id
            : context.TraceIdentifier;
}

// Atajo para escribir context.GetCorrelationId().
public static class CorrelationIdHttpContextExtensions
{
    public static string GetCorrelationId(this HttpContext context) => CorrelationId.Get(context);
}

// Ámbito (scope) de logging con el identificador. Se implementa como lista de pares clave-valor
// porque así el formateador JSON de consola lo escribe como una propiedad más ("CorrelationId":
// "..."), y ToString lo deja legible en el formato de texto usado en desarrollo.
internal sealed class CorrelationScope(string correlationId) : IReadOnlyList<KeyValuePair<string, object>>
{
    private readonly KeyValuePair<string, object> _pair = new(CorrelationId.LogKey, correlationId);

    public int Count => 1;

    public KeyValuePair<string, object> this[int index] =>
        index == 0 ? _pair : throw new ArgumentOutOfRangeException(nameof(index));

    public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
    {
        yield return _pair;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => $"{CorrelationId.LogKey}={correlationId}";
}

// MIDDLEWARE: asigna el identificador a cada solicitud. Debe ir PRIMERO en la tubería, para que
// todo lo que viene después (autenticación, endpoints, manejo de errores) ya lo tenga.
public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = CorrelationId.FromHeaderOrNew(context.Request.Headers[CorrelationId.HeaderName]);
        context.Items[CorrelationId.ItemKey] = correlationId;

        // El encabezado se agrega justo ANTES de enviar la respuesta (OnStarting) y no al
        // principio, porque el manejador de excepciones borra los encabezados cuando atrapa un
        // error y la respuesta 500 perdería el identificador.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[CorrelationId.HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        // Todo log escrito dentro de este bloque (en cualquier clase) incluye el identificador.
        using (logger.BeginScope(new CorrelationScope(correlationId)))
        {
            await next(context);
        }
    }
}