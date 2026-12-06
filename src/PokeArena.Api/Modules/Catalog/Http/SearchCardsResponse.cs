using PokeArena.Api.Modules.Catalog.Application;

namespace PokeArena.Api.Modules.Catalog.Http;

// Contrato JSON de una página de resultados de GET /api/cards. Cada elemento usa CardResponse,
// el mismo contrato que Crear carta, para que el cliente maneje una sola forma de carta.
public sealed record SearchCardsResponse(
    int Page,
    int PageSize,
    int Total,
    string? NextCursor,
    IReadOnlyList<CardResponse> Items)
{
    public static SearchCardsResponse From(SearchCardsResult result) => new(
        result.Page,
        result.PageSize,
        result.Total,
        result.NextCursor,
        result.Items.Select(CardResponse.From).ToList());
}
