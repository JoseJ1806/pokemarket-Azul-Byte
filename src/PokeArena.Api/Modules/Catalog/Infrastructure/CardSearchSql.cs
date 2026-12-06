namespace PokeArena.Api.Modules.Catalog.Infrastructure;

// FUNCIONES DE POSTGRESQL USADAS POR LA BÚSQUEDA.
//
// Por qué existe f_unaccent: la función unaccent() de PostgreSQL no está marcada como
// IMMUTABLE, y PostgreSQL solo permite indexar expresiones inmutables. La migración
// AddCardSearchIndexes crea f_unaccent, un envoltorio inmutable, y sobre él los índices
// trigrama (pg_trgm). Para que PostgreSQL USE esos índices, la consulta debe llamar
// exactamente a la misma expresión: por eso la búsqueda llama a f_unaccent y no a
// EF.Functions.Unaccent.
//
// El cuerpo del método nunca se ejecuta: EF Core lo traduce a SQL (ver HasDbFunction en
// PokeArenaDbContext).
public static class CardSearchSql
{
    public static string Unaccent(string value) =>
        throw new NotSupportedException("Solo se puede usar dentro de una consulta de Entity Framework.");
}
