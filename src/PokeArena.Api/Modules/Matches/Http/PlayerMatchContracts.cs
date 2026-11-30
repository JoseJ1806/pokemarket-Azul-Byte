using System.Text.Json;
using PokeArena.Api.Modules.Matches.Application;

namespace PokeArena.Api.Modules.Matches.Http;

// RESPUESTA de GET /api/me/matches/{matchId} y de POST .../surrender.
//
// Resultado (US #135 y #136):
// status:       "Created" (en curso) o "Finished".
// finishReason: causa del término; hoy solo "Surrender".
// outcome:      resultado para quien consulta: "Won", "Lost" o "Draw" (null si sigue en curso).
// eloChange:    Elo ganado (+3 por victoria, +0 por derrota).
// stakeCubes:   la apuesta con signo (+4 al ganador, -4 al perdedor).
// rewardCubes:  20 cubos si el ganador no pudo recibir la carta sorteada; si no, 0.
// rewardCard:   la carta que recibió el ganador, o null.
//
// Tablero (US #129):
// phase:                "Starting" (cuenta regresiva de 5 s), "Playing" (turno en curso),
//                       "TurnsOver" (pasaron los 6 turnos) o "Finished".
// turn:                 0 durante la cuenta regresiva; si no, el turno en curso (1 a 6).
// startsAt:             cuándo empieza (o empezó) el turno 1.
// phaseEndsAt:          cuándo termina la cuenta regresiva o el turno en curso.
// timeLeftMilliseconds: cuánto falta para phaseEndsAt, según el reloj del servidor.
// locations:            las 3 ubicaciones, iguales para los dos jugadores.
// me:                   la energía del turno, la mano, cuántas cartas quedan en el deck y el
//                       cementerio de quien consulta. El orden del deck nunca se envía.
// rival:                lo mismo del rival, pero de su mano solo cuántas cartas tiene.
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
    RewardCardResponse? RewardCard,
    string Phase,
    DateTimeOffset ServerTime,
    DateTimeOffset StartsAt,
    int Turn,
    int TotalTurns,
    int TurnDurationSeconds,
    DateTimeOffset? PhaseEndsAt,
    long TimeLeftMilliseconds,
    IReadOnlyList<MatchLocationResponse> Locations,
    MyMatchSideResponse Me,
    RivalMatchSideResponse Rival)
{
    public static PlayerMatchResponse From(MatchView view)
    {
        var board = view.Board;
        return new PlayerMatchResponse(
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
                : null,
            board.Phase,
            board.ServerTime,
            board.StartsAt,
            board.Turn,
            board.TotalTurns,
            board.TurnDurationSeconds,
            board.PhaseEndsAt,
            board.TimeLeftMilliseconds,
            board.Locations.Select(MatchLocationResponse.From).ToList(),
            MyMatchSideResponse.From(board.Me),
            RivalMatchSideResponse.From(board.Rival));
    }
}

public sealed record RewardCardResponse(int CardId, string Name, string Rarity, string? ThumbnailUrl);

public sealed record MatchCardResponse(
    int CardId,
    string Code,
    string Name,
    int Cost,
    int Power,
    string Type,
    string Rarity,
    string? ThumbnailUrl,
    string? AbilityTrigger,
    string? AbilityEffect)
{
    public static MatchCardResponse From(MatchCardView card) =>
        new(
            card.CardId,
            card.Code,
            card.Name,
            card.Cost,
            card.Power,
            card.Type,
            card.Rarity,
            card.ThumbnailUrl,
            card.AbilityTrigger,
            card.AbilityEffect);

    public static IReadOnlyList<MatchCardResponse> From(IReadOnlyList<MatchCardView> cards) =>
        cards.Select(From).ToList();
}

// Una ubicación del tablero. effectParameters se devuelve como objeto JSON, igual que en
// LocationResponse. allowsPlayingCards: límite mayor que 0 y sin restricción en todos los turnos.
// restrictedThisTurn: en el turno en curso no se pueden jugar cartas aquí.
public sealed record MatchLocationResponse(
    int Position,
    int LocationId,
    string Name,
    string Description,
    string? ImageUrl,
    string? ThumbnailUrl,
    int CardLimit,
    string EnergyMode,
    int EnergyAmount,
    string? EffectType,
    JsonElement? EffectParameters,
    IReadOnlyList<int> RestrictedTurns,
    bool AllowsPlayingCards,
    bool RestrictedThisTurn,
    IReadOnlyList<MatchCardResponse> MyCards,
    IReadOnlyList<MatchCardResponse> RivalCards)
{
    public static MatchLocationResponse From(MatchLocationView location) =>
        new(
            location.Position,
            location.LocationId,
            location.Name,
            location.Description,
            location.ImageUrl,
            location.ThumbnailUrl,
            location.CardLimit,
            location.EnergyMode,
            location.EnergyAmount,
            location.EffectType,
            location.EffectParameters,
            location.RestrictedTurns,
            location.AllowsPlayingCards,
            location.RestrictedThisTurn,
            MatchCardResponse.From(location.MyCards),
            MatchCardResponse.From(location.RivalCards));
}

// Quien consulta: su mano completa, pero de su deck solo cuántas cartas quedan.
public sealed record MyMatchSideResponse(
    Guid PlayerId,
    int Energy,
    int BaseEnergy,
    int LocationEnergy,
    IReadOnlyList<MatchCardResponse> Hand,
    int DeckCount,
    IReadOnlyList<MatchCardResponse> Graveyard)
{
    public static MyMatchSideResponse From(MyMatchSide side) =>
        new(
            side.PlayerId,
            side.Energy,
            side.BaseEnergy,
            side.LocationEnergy,
            MatchCardResponse.From(side.Hand),
            side.DeckCount,
            MatchCardResponse.From(side.Graveyard));
}

// El rival: cuántas cartas tiene en la mano y en el deck, nunca cuáles.
public sealed record RivalMatchSideResponse(
    Guid PlayerId,
    int Energy,
    int BaseEnergy,
    int LocationEnergy,
    int HandCount,
    int DeckCount,
    IReadOnlyList<MatchCardResponse> Graveyard)
{
    public static RivalMatchSideResponse From(RivalMatchSide side) =>
        new(
            side.PlayerId,
            side.Energy,
            side.BaseEnergy,
            side.LocationEnergy,
            side.HandCount,
            side.DeckCount,
            MatchCardResponse.From(side.Graveyard));
}
