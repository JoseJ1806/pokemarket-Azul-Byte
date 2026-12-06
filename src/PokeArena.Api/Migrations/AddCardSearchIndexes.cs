using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PokeArena.Api.Data;

#nullable disable

namespace PokeArena.Api.Migrations;

// MIGRACIÓN: ÍNDICES PARA LA BÚSQUEDA DE CARTAS (US 2.1.2).
//
// Problema: buscar por nombre usa ILIKE '%texto%' sobre unaccent(name). Un índice normal
// (B-tree) no sirve para un patrón que empieza con comodín, así que cada búsqueda recorría
// toda la tabla. Con unas 10.000 cartas se nota; con más, empeora.
//
// Solución: índices GIN con trigramas (extensión pg_trgm), que aceleran ILIKE con comodines
// al inicio. Como unaccent() no es inmutable y PostgreSQL no permite indexarla, se crea
// f_unaccent, un envoltorio inmutable, y los índices se construyen sobre él. La consulta
// de la API llama a esa misma función (ver CardSearchSql).
[DbContext(typeof(PokeArenaDbContext))]
[Migration("20261206180000_AddCardSearchIndexes")]
public partial class AddCardSearchIndexes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS unaccent;");
        migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS pg_trgm;");

        // Envoltorio inmutable de unaccent. Se califica con "public." para que no dependa del
        // search_path de quien lo ejecute (requisito para marcarlo IMMUTABLE con seguridad).
        migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION public.f_unaccent(text)
RETURNS text
LANGUAGE sql
IMMUTABLE
PARALLEL SAFE
STRICT
AS $$ SELECT public.unaccent('public.unaccent', $1) $$;");

        // Las columnas se llaman "Name" y "Code" (con mayúscula): en PostgreSQL deben ir entre comillas.
        migrationBuilder.Sql(
            "CREATE INDEX IF NOT EXISTS ix_cards_name_unaccent_trgm ON cards USING gin (public.f_unaccent(\"Name\") gin_trgm_ops);");
        migrationBuilder.Sql(
            "CREATE INDEX IF NOT EXISTS ix_cards_code_unaccent_trgm ON cards USING gin (public.f_unaccent(\"Code\") gin_trgm_ops);");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX IF EXISTS ix_cards_code_unaccent_trgm;");
        migrationBuilder.Sql("DROP INDEX IF EXISTS ix_cards_name_unaccent_trgm;");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS public.f_unaccent(text);");
        // Las extensiones no se eliminan: otras consultas podrían usarlas.
    }
}