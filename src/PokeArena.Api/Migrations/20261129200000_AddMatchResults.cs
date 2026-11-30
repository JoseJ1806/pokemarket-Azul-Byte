using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PokeArena.Api.Migrations
{
    /// <inheritdoc />
    // US #135 y #136: resultado de la partida, estadísticas del jugador y movimientos de cubos
    // ligados a una partida. Las filas existentes quedan con la apuesta inicial (4), sin
    // resultado y con 0 victorias, derrotas y empates.
    public partial class AddMatchResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Stake",
                table: "matches",
                type: "integer",
                nullable: false,
                defaultValue: 4);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FinishedAt",
                table: "matches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FinishReason",
                table: "matches",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "WinnerPlayerId",
                table: "matches",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LoserPlayerId",
                table: "matches",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RewardCardId",
                table: "matches",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RewardCubes",
                table: "matches",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Wins",
                table: "player_accounts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Losses",
                table: "player_accounts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Draws",
                table: "player_accounts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "MatchId",
                table: "cube_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_cube_movements_MatchId_PlayerId_Reason",
                table: "cube_movements",
                columns: new[] { "MatchId", "PlayerId", "Reason" },
                unique: true,
                filter: "\"MatchId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_cube_movements_MatchId_PlayerId_Reason",
                table: "cube_movements");

            migrationBuilder.DropColumn(name: "MatchId", table: "cube_movements");
            migrationBuilder.DropColumn(name: "Draws", table: "player_accounts");
            migrationBuilder.DropColumn(name: "Losses", table: "player_accounts");
            migrationBuilder.DropColumn(name: "Wins", table: "player_accounts");
            migrationBuilder.DropColumn(name: "RewardCubes", table: "matches");
            migrationBuilder.DropColumn(name: "RewardCardId", table: "matches");
            migrationBuilder.DropColumn(name: "LoserPlayerId", table: "matches");
            migrationBuilder.DropColumn(name: "WinnerPlayerId", table: "matches");
            migrationBuilder.DropColumn(name: "FinishReason", table: "matches");
            migrationBuilder.DropColumn(name: "FinishedAt", table: "matches");
            migrationBuilder.DropColumn(name: "Stake", table: "matches");
        }
    }
}
