namespace PokeArena.Api.Modules.Catalog.Application;

// CRITERIOS DE BÚSQUEDA YA VALIDADOS.
// Los arma SearchCardsUseCase a partir de lo que llegó por HTTP. Un criterio en null
// significa "no filtrar por este campo". Todos los criterios activos se combinan con AND.
public sealed record CardSearchCriteria(
    string? Name,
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
    string? AbilityEffect)
{
    // Huella corta de los criterios. Va dentro del cursor: si el cliente cambia los filtros
    // y reutiliza un cursor viejo, las huellas no coinciden y la API lo rechaza. También
    // permite guardar el total en el cursor sin riesgo de que corresponda a otra búsqueda.
    public string Fingerprint()
    {
        var text = string.Join(
            "|",
            Name, Code, Cost, MinCost, MaxCost, Power, MinPower, MaxPower,
            Type, Rarity, AbilityCode, AbilityTrigger, AbilityEffect);

        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(text)))[..16];
    }
}
