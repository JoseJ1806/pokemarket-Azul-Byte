using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PokeArena.Api.Migrations
{
    /// <inheritdoc />
    // Refactor del Sprint 4: se quita matches.CurrentTurnPlayerId, heredada de la primera versión
    // de Iniciar partida. Los dos jugadores juegan cada turno al mismo tiempo, así que nunca se
    // usó: siempre quedaba con el desafiante. Down la vuelve a crear con ese mismo valor.
    public partial class RemoveMatchCurrentTurnPlayer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CurrentTurnPlayerId",
                table: "matches");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CurrentTurnPlayerId",
                table: "matches",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.Sql(
                """
                UPDATE matches SET "CurrentTurnPlayerId" = "ChallengerPlayerId";
                """);
        }
    }
}
