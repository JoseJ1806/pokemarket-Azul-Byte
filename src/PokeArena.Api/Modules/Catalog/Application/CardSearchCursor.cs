using System.Text;
using System.Text.Json;

namespace PokeArena.Api.Modules.Catalog.Application;

// CURSOR DE LA BÚSQUEDA.
// Es el "marcador" que la API entrega para pedir la página siguiente. Va codificado en
// Base64 URL-safe y contiene:
// - LastId: id de la última carta entregada; la siguiente página empieza después.
// - SnapshotId: mayor id que existía al iniciar el recorrido. Las cartas creadas después
//   quedan fuera, así no hay repetidas ni omitidas (criterio de la historia).
// - Total: cuántas cartas cumplen los criterios dentro del snapshot. Se cuenta UNA vez, en
//   la primera página, y las siguientes lo reutilizan (antes cada página repetía el COUNT).
// - Filters: huella de los criterios, para rechazar un cursor usado con otros filtros.
public sealed record CardSearchCursor(int LastId, int SnapshotId, int Total, string Filters)
{
    public string Encode() => Convert.ToBase64String(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this)))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    // Devuelve null si el texto no es un cursor válido (manipulado, truncado o inconsistente).
    public static CardSearchCursor? TryDecode(string value)
    {
        try
        {
            var base64 = value.Replace('-', '+').Replace('_', '/') + new string('=', (4 - value.Length % 4) % 4);
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
            var cursor = JsonSerializer.Deserialize<CardSearchCursor>(json);

            return cursor is { LastId: >= 0, Total: >= 0, Filters: not null }
                   && cursor.SnapshotId >= cursor.LastId
                ? cursor
                : null;
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return null;
        }
    }
}
