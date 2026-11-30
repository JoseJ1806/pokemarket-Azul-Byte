using PokeArena.Api.Modules.Matches.Application;

namespace PokeArena.Api.Modules.Matches.Http;

// RESPUESTA de GET /api/me/matches/{matchId} y de POST .../surrender.
//
// status:       "Created" (en curso) o "Finished".
// finishReason: causa del término; hoy solo "Surrender".
// outcome:      resultado para quien consulta: "Won", "Lost" o "Draw" (null si sigue en curso).
// eloChange:    Elo ganado (+3 por victoria, +0 por derrota).
// stakeCubes:   la apuesta con signo (+4 al ganador, -4 al perdedor).
// rewardCubes:  20 cubos si el ganador no pudo recibir la carta sorteada; si no, 0.
// rewardCard:   la carta que recibió el ganador, o null.
public sealed record PlayerMatchResponse(
    Guid MatchId,
    string Status,
    int Stake,
    Guid RivalPlayerId,
    string? FinishReason,
    DateTimeOffset? FinishedAt,
    string? Outcome,
    int EloChange,
    int StakeCubes,
    int RewardCubes,
    RewardCardResponse? RewardCard)
{
    public static PlayerMatchResponse From(MatchView view) =>
        new(
            view.MatchId,
            view.Status,
            view.Stake,
            view.RivalPlayerId,
            view.FinishReason,
            view.FinishedAt,
            view.Outcome?.ToString(),
            view.EloChange,
            view.StakeCubes,
            view.RewardCubes,
            view.RewardCard is { } card
                ? new RewardCardResponse(card.CardId, card.Name, card.Rarity, card.ThumbnailUrl)
                : null);
}

public sealed record RewardCardResponse(int CardId, string Name, string Rarity, string? ThumbnailUrl);
