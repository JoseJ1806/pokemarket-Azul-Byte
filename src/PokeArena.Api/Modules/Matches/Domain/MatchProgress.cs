namespace PokeArena.Api.Modules.Matches.Domain;

// LO QUE CAMBIA DE UNA PARTIDA (módulo Partida, capa de dominio): sus jugadores, su estado y su
// resultado. Es una foto de la fila de matches SIN la preparación.
//
// Por qué existe (ADR-010): la pantalla consulta la partida cada 2 segundos. La preparación (las
// ubicaciones y el orden de los decks) y las cartas no cambian nunca, así que se leen de la caché;
// el estado y el resultado sí cambian (alguien se rinde), así que se leen SIEMPRE de PostgreSQL con
// esta foto pequeña. Así nadie ve "en curso" una partida que ya terminó.
//
// Las reglas del resultado (quién ganó, qué recibe cada uno) viven aquí, una sola vez; Match las
// usa a través de Progress().
public sealed record MatchProgress(
    Guid MatchId,
    Guid ChallengerPlayerId,
    Guid OpponentPlayerId,
    string Status,
    int Stake,
    DateTimeOffset StartsAt,
    DateTimeOffset? FinishedAt,
    string? FinishReason,
    Guid? WinnerPlayerId,
    Guid? LoserPlayerId,
    int? RewardCardId,
    int RewardCubes)
{
    public bool IsFinished => Status == MatchRules.FinishedStatus;

    public bool HasPlayer(Guid playerId) =>
        playerId == ChallengerPlayerId || playerId == OpponentPlayerId;

    public bool IsChallenger(Guid playerId) => playerId == ChallengerPlayerId;

    public Guid RivalOf(Guid playerId) =>
        playerId == ChallengerPlayerId ? OpponentPlayerId : ChallengerPlayerId;

    // Lo que cambia para un jugador con el resultado (#136), o null si la partida sigue en curso.
    public PlayerSettlement? SettlementFor(Guid playerId)
    {
        if (!IsFinished || !HasPlayer(playerId))
            return null;

        if (WinnerPlayerId == playerId)
            return new PlayerSettlement(
                playerId, MatchOutcome.Won, MatchRewardRules.EloForWin, Stake, RewardCubes, RewardCardId);

        if (LoserPlayerId == playerId)
            return new PlayerSettlement(
                playerId, MatchOutcome.Lost, MatchRewardRules.EloForLoss, -Stake, 0, null);

        // Empate: solo su punto de Elo, sin cubos ni carta.
        return new PlayerSettlement(playerId, MatchOutcome.Draw, MatchRewardRules.EloForDraw, 0, 0, null);
    }
}
