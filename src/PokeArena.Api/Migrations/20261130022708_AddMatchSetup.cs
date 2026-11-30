using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PokeArena.Api.Migrations
{
    /// <inheritdoc />
    // US #129 (Iniciar partida): la preparación de la partida. Reemplaza la única ubicación
    // (LocationId) por las 3 ubicaciones copiadas del catálogo (Locations) y agrega el orden
    // barajado de cada deck y el inicio del turno 1 (StartsAt).
    //
    // Partidas creadas antes de esta migración: se conserva lo que tenían. Su única ubicación pasa a
    // Locations (copiada del catálogo, como hace ahora la creación), su deck queda en el orden en que
    // estaba guardado (entonces no se barajaba) y su turno 1 empieza en su CreatedAt (entonces no
    // había cuenta regresiva).
    public partial class AddMatchSetup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Locations",
                table: "matches",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "ChallengerDeckOrder",
                table: "matches",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "OpponentDeckOrder",
                table: "matches",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "StartsAt",
                table: "matches",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            // Los nombres de las propiedades son los de MatchLocationSnapshot, que es como se lee
            // la columna Locations.
            migrationBuilder.Sql(
                """
                UPDATE matches AS m
                SET "Locations" = jsonb_build_array(jsonb_build_object(
                    'LocationId', l."Id",
                    'Name', l."Name",
                    'Description', l."Description",
                    'ImageUrl', l."ImageUrl",
                    'ThumbnailUrl', l."ThumbnailUrl",
                    'CardLimit', l."CardLimit",
                    'EnergyMode', l."EnergyMode",
                    'EnergyAmount', l."EnergyAmount",
                    'EffectType', l."EffectType",
                    'EffectParameters', l."EffectParameters"::text,
                    'RestrictedTurns', CASE
                        WHEN l."EffectType" = 'RestriccionPorTurno'
                            THEN COALESCE(l."EffectParameters" -> 'turnos', '[]'::jsonb)
                        ELSE '[]'::jsonb
                    END))
                FROM locations AS l
                WHERE l."Id" = m."LocationId";
                """);

            migrationBuilder.Sql(
                """
                UPDATE matches
                SET "ChallengerDeckOrder" = "ChallengerDeckCardIds",
                    "OpponentDeckOrder" = "OpponentDeckCardIds",
                    "StartsAt" = "CreatedAt";
                """);

            migrationBuilder.DropColumn(
                name: "LocationId",
                table: "matches");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LocationId",
                table: "matches",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Vuelve a una sola ubicación: la primera del tablero.
            migrationBuilder.Sql(
                """
                UPDATE matches
                SET "LocationId" = ("Locations" -> 0 ->> 'LocationId')::integer
                WHERE jsonb_array_length("Locations") > 0;
                """);

            migrationBuilder.DropColumn(
                name: "ChallengerDeckOrder",
                table: "matches");

            migrationBuilder.DropColumn(
                name: "Locations",
                table: "matches");

            migrationBuilder.DropColumn(
                name: "OpponentDeckOrder",
                table: "matches");

            migrationBuilder.DropColumn(
                name: "StartsAt",
                table: "matches");
        }
    }
}
