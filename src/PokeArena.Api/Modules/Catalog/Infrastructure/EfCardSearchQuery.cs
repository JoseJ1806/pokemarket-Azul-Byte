using Microsoft.EntityFrameworkCore;
using PokeArena.Api.Data;
using PokeArena.Api.Models;
using PokeArena.Api.Modules.Catalog.Application;
using PokeArena.Api.Modules.Catalog.Domain;

namespace PokeArena.Api.Modules.Catalog.Infrastructure;

// ADAPTADOR DE LA BÚSQUEDA DE CARTAS con Entity Framework y PostgreSQL.
// Aquí vive todo lo que sabe de SQL: ILIKE, f_unaccent, el snapshot por id y el orden.
public sealed class EfCardSearchQuery(PokeArenaDbContext db) : ICardSearchQuery
{
    public async Task<int> GetLatestIdAsync(CancellationToken cancellationToken) =>
        await db.Cards.AsNoTracking()
            .Select(card => (int?)card.Id)
            .MaxAsync(cancellationToken) ?? 0;

    public Task<int> CountAsync(CardSearchCriteria criteria, int snapshotId, CancellationToken cancellationToken) =>
        Filter(criteria, snapshotId).CountAsync(cancellationToken);

    public async Task<IReadOnlyList<Card>> FindPageAsync(
        CardSearchCriteria criteria,
        int snapshotId,
        int afterId,
        int take,
        CancellationToken cancellationToken) =>
        await Filter(criteria, snapshotId)
            .Where(card => card.Id > afterId)
            .OrderBy(card => card.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

    // Arma la consulta. Cada bloque agrega una condición AND: una carta debe cumplirlas todas.
    // La consulta se traduce a SQL; nunca se carga el catálogo completo en memoria.
    private IQueryable<Card> Filter(CardSearchCriteria criteria, int snapshotId)
    {
        // AsNoTracking: solo se lee, EF no necesita preparar cambios.
        // Solo cuentan las cartas del snapshot: las creadas después no alteran el recorrido.
        var query = db.Cards.AsNoTracking().Where(card => card.Id <= snapshotId);

        // Nombre y código: coincidencia parcial, sin mayúsculas ni tildes. Usan los índices
        // trigrama sobre f_unaccent(name) y f_unaccent(code).
        if (criteria.Name is not null)
        {
            var pattern = CardSearchText.ToContainsPattern(criteria.Name);
            query = query.Where(card => EF.Functions.ILike(CardSearchSql.Unaccent(card.Name), pattern));
        }

        if (criteria.Code is not null)
        {
            var pattern = CardSearchText.ToContainsPattern(criteria.Code);
            query = query.Where(card => EF.Functions.ILike(CardSearchSql.Unaccent(card.Code), pattern));
        }

        // Costo y poder: exacto o rango.
        if (criteria.Cost.HasValue)
            query = query.Where(card => card.Cost == criteria.Cost.Value);
        if (criteria.MinCost.HasValue)
            query = query.Where(card => card.Cost >= criteria.MinCost.Value);
        if (criteria.MaxCost.HasValue)
            query = query.Where(card => card.Cost <= criteria.MaxCost.Value);

        if (criteria.Power.HasValue)
            query = query.Where(card => card.Power == criteria.Power.Value);
        if (criteria.MinPower.HasValue)
            query = query.Where(card => card.Power >= criteria.MinPower.Value);
        if (criteria.MaxPower.HasValue)
            query = query.Where(card => card.Power <= criteria.MaxPower.Value);

        // Tipo y rareza: igualdad exacta sin distinguir mayúsculas ni tildes. Ya se validó
        // que existen, así que el patrón no lleva comodines.
        if (criteria.Type is not null)
        {
            var pattern = CardSearchText.ToExactPattern(criteria.Type);
            query = query.Where(card => EF.Functions.ILike(CardSearchSql.Unaccent(card.Type), pattern));
        }

        if (criteria.Rarity is not null)
        {
            var pattern = CardSearchText.ToExactPattern(criteria.Rarity);
            query = query.Where(card => EF.Functions.ILike(CardSearchSql.Unaccent(card.Rarity), pattern));
        }

        if (criteria.AbilityCode is not null)
            query = FilterByAbilityCode(query, criteria.AbilityCode);

        // Disparador y efecto de la habilidad: coincidencia parcial.
        if (criteria.AbilityTrigger is not null)
        {
            var pattern = CardSearchText.ToContainsPattern(criteria.AbilityTrigger);
            query = query.Where(card =>
                card.AbilityTrigger != null &&
                EF.Functions.ILike(CardSearchSql.Unaccent(card.AbilityTrigger), pattern));
        }

        if (criteria.AbilityEffect is not null)
        {
            var pattern = CardSearchText.ToContainsPattern(criteria.AbilityEffect);
            query = query.Where(card =>
                card.AbilityEffect != null &&
                EF.Functions.ILike(CardSearchSql.Unaccent(card.AbilityEffect), pattern));
        }

        return query;
    }

    // Habilidad por código. "Sin Habilidad" (o su código HAB-000) incluye las cartas con la
    // habilidad HAB-000 Y las que no tienen código (null o vacío). Antes solo se contaban estas
    // últimas, y las cartas creadas desde el formulario (que guardan HAB-000) no aparecían.
    private static IQueryable<Card> FilterByAbilityCode(IQueryable<Card> query, string abilityCode)
    {
        var normalized = CardSearchText.RemoveAccents(abilityCode.Trim());

        if (normalized.Equals("sin habilidad", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals(CardRules.NoAbilityCode, StringComparison.OrdinalIgnoreCase))
        {
            return query.Where(card =>
                card.AbilityCode == null
                || card.AbilityCode == ""
                || card.AbilityCode == CardRules.NoAbilityCode);
        }

        // Código exacto, sin distinguir mayúsculas. Antes era parcial: buscar "HAB-0" mezclaba habilidades.
        var pattern = CardSearchText.ToExactPattern(abilityCode);
        return query.Where(card => card.AbilityCode != null && EF.Functions.ILike(card.AbilityCode, pattern));
    }
}
