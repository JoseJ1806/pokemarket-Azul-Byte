using PokeArena.Api.Models;
using PokeArena.Api.Modules.Catalog.Domain;
using PokeArena.Api.Shared;

namespace PokeArena.Api.Modules.Catalog.Application;

// Lo que llega por HTTP, sin validar. Los nombres coinciden con los parámetros de la URL.
public sealed record SearchCardsQuery(
    string? Q,
    string? Code,
    int? Cost,
    int? MinCost,
    int? MaxCost,
    int? Power,
    int? MinPower,
    int? MaxPower,
    string? Type,
    string? Rarity,
    string? AbilityCode,
    string? AbilityTrigger,
    string? AbilityEffect,
    int? Page,
    int? PageSize,
    string? Cursor);

// Una página de resultados, o el error de negocio que la rechazó.
public sealed record SearchCardsResult(
    int Page,
    int PageSize,
    int Total,
    string? NextCursor,
    IReadOnlyList<Card> Items,
    DomainError? Error)
{
    public static SearchCardsResult Succeeded(
        int pageSize, int total, string? nextCursor, IReadOnlyList<Card> items) =>
        new(1, pageSize, total, nextCursor, items, null);

    public static SearchCardsResult Failed(DomainError error) =>
        new(0, 0, 0, null, [], error);
}

// CASO DE USO: BUSCAR CARTA (módulo Catálogo, capa de aplicación). US 2.1.2.
//
// Orden del flujo:
// 1. Valida la paginación y cada criterio SIN tocar la base de datos. Un valor inválido se
//    rechaza indicando el criterio (campo) con el formato único de errores (RNF-API-03).
// 2. Primera página: fija el snapshot (mayor id actual) y cuenta los resultados UNA vez.
//    Páginas siguientes: reutiliza snapshot y total que vienen en el cursor.
// 3. Pide una carta de más para saber si hay página siguiente, y arma el cursor.
//
// Por qué un cursor y no "página N": con "página N" una carta nueva desplaza las demás y
// aparecen repetidas u omitidas. Con el id de la última carta entregada el recorrido es
// estable, y es barato incluso en la página 400 de un catálogo de 10.000 cartas.
public sealed class SearchCardsUseCase(ICardSearchQuery search)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    // Límite de largo de los textos de búsqueda: evita patrones enormes contra la base.
    private const int MaxTextLength = CardRules.MaxNameLength;

    public async Task<SearchCardsResult> ExecuteAsync(SearchCardsQuery query, CancellationToken cancellationToken)
    {
        // ---- PASO 1. Validación de paginación ----
        if (query.Page is < 1)
            return Invalid("invalid-field", "page debe ser mayor o igual a 1.", "page");

        if (query.Page is > 1)
            return Invalid("invalid-field", "page > 1 no está disponible; use nextCursor.", "page");

        if (query.PageSize is < 1 or > MaxPageSize)
            return Invalid("invalid-field", $"pageSize debe estar entre 1 y {MaxPageSize}.", "pageSize");

        var hasCursor = !string.IsNullOrWhiteSpace(query.Cursor);
        if (hasCursor && query.Page.HasValue)
            return Invalid("invalid-field", "page no se puede combinar con cursor.", "page");

        var pageSize = query.PageSize ?? DefaultPageSize;

        // ---- PASO 1b. Validación de criterios ----
        var criteriaResult = BuildCriteria(query);
        if (criteriaResult.Error is { } criteriaError)
            return SearchCardsResult.Failed(criteriaError);

        var criteria = criteriaResult.Criteria!;
        var fingerprint = criteria.Fingerprint();

        // ---- PASO 2. Snapshot y total: de la base (primera página) o del cursor ----
        int snapshotId;
        int total;
        var afterId = 0;

        if (hasCursor)
        {
            var cursor = CardSearchCursor.TryDecode(query.Cursor!);
            if (cursor is null)
                return Invalid("invalid-cursor", "cursor no es válido.", "cursor");

            if (cursor.Filters != fingerprint)
                return Invalid(
                    "invalid-cursor",
                    "cursor no corresponde a estos criterios de búsqueda. Inicie una búsqueda nueva.",
                    "cursor");

            snapshotId = cursor.SnapshotId;
            total = cursor.Total;
            afterId = cursor.LastId;
        }
        else
        {
            snapshotId = await search.GetLatestIdAsync(cancellationToken);
            total = await search.CountAsync(criteria, snapshotId, cancellationToken);
        }

        // ---- PASO 3. La página, con una carta de más para saber si hay otra ----
        var cards = (await search.FindPageAsync(criteria, snapshotId, afterId, pageSize + 1, cancellationToken))
            .ToList();

        var hasNextPage = cards.Count > pageSize;
        if (hasNextPage)
            cards.RemoveAt(cards.Count - 1);

        var nextCursor = hasNextPage
            ? new CardSearchCursor(cards[^1].Id, snapshotId, total, fingerprint).Encode()
            : null;

        return SearchCardsResult.Succeeded(pageSize, total, nextCursor, cards);
    }

    // Valida cada criterio y devuelve los criterios normalizados (texto recortado, vacío = sin filtro).
    private static (CardSearchCriteria? Criteria, DomainError? Error) BuildCriteria(SearchCardsQuery query)
    {
        // Textos: recortados; vacío o espacios significa "no filtrar".
        var name = Clean(query.Q);
        var code = Clean(query.Code);
        var type = Clean(query.Type);
        var rarity = Clean(query.Rarity);
        var abilityCode = Clean(query.AbilityCode);
        var abilityTrigger = Clean(query.AbilityTrigger);
        var abilityEffect = Clean(query.AbilityEffect);

        foreach (var (field, value) in new[]
                 {
                     ("q", name), ("code", code), ("abilityCode", abilityCode),
                     ("abilityTrigger", abilityTrigger), ("abilityEffect", abilityEffect)
                 })
        {
            if (value is { Length: > MaxTextLength })
                return (null, DomainError.Validation(
                    "invalid-field", $"{field} no puede superar {MaxTextLength} caracteres.", field));
        }

        // Costo y poder: exacto o límites del rango. Los rangos vienen de CardRules, la misma
        // fuente que usa Crear carta, así ambas historias no pueden contradecirse.
        foreach (var (field, value) in new[] { ("cost", query.Cost), ("minCost", query.MinCost), ("maxCost", query.MaxCost) })
        {
            if (value.HasValue && !CardRules.IsValidCost(value.Value))
                return (null, DomainError.Validation(
                    "invalid-field", $"{field} debe estar entre {CardRules.MinCost} y {CardRules.MaxCost}.", field));
        }

        foreach (var (field, value) in new[] { ("power", query.Power), ("minPower", query.MinPower), ("maxPower", query.MaxPower) })
        {
            if (value.HasValue && !CardRules.IsValidPower(value.Value))
                return (null, DomainError.Validation(
                    "invalid-field", $"{field} debe estar entre {CardRules.MinPower} y {CardRules.MaxPower}.", field));
        }

        // Un rango con el mínimo mayor que el máximo no puede dar resultados coherentes.
        if (query.MinCost > query.MaxCost)
            return (null, DomainError.Validation("invalid-range", "minCost no puede ser mayor que maxCost.", "minCost"));

        if (query.MinPower > query.MaxPower)
            return (null, DomainError.Validation("invalid-range", "minPower no puede ser mayor que maxPower.", "minPower"));

        // Tipo y rareza: si se envían deben existir (un tipo inexistente NO devuelve lista vacía).
        if (type is not null && !IsKnownValue(type, CardRules.TypePrefixes.Keys))
            return (null, DomainError.Validation(
                "invalid-field",
                $"type no es válido. Valores permitidos: {string.Join(", ", CardRules.TypePrefixes.Keys)}.",
                "type"));

        if (rarity is not null && !IsKnownValue(rarity, CardRules.Rarities))
            return (null, DomainError.Validation(
                "invalid-field",
                $"rarity no es válida. Valores permitidos: {string.Join(", ", CardRules.Rarities)}.",
                "rarity"));

        return (new CardSearchCriteria(
            name, code, query.Cost, query.MinCost, query.MaxCost,
            query.Power, query.MinPower, query.MaxPower,
            type, rarity, abilityCode, abilityTrigger, abilityEffect), null);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // "electrico" y "Eléctrico" cuentan como el mismo valor.
    private static bool IsKnownValue(string value, IEnumerable<string> allowed)
    {
        var normalized = CardSearchText.RemoveAccents(value);
        return allowed.Any(valid =>
            CardSearchText.RemoveAccents(valid).Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static SearchCardsResult Invalid(string code, string message, string field) =>
        SearchCardsResult.Failed(DomainError.Validation(code, message, field));
}
