namespace PokeArena.Api.Modules.Matches.Domain;

// PARTIDA (módulo Partida, capa de dominio).
//
// Se crea en estado Created con StartMatchUseCase (US #129) y termina una sola vez (US #135).
// Hoy la única forma de terminarla es que un jugador se rinda; la resolución del turno 6 y la
// detección de abandono la terminarán cuando existan sus historias.
public sealed class Match
{
    public Guid Id { get; private set; }
    public Guid ChallengerPlayerId { get; private set; }
    public Guid OpponentPlayerId { get; private set; }
    public int LocationId { get; private set; }
    public string ChallengerDeckCardIds { get; private set; } = "[]";
    public string OpponentDeckCardIds { get; private set; } = "[]";
    public string Status { get; private set; } = MatchRules.CreatedStatus;
    public Guid CurrentTurnPlayerId { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }

    // Apuesta vigente en cubos (#134). Empieza en 4.
    public int Stake { get; private set; } = MatchRules.InitialStake;

    // ---- Resultado (US #135). Todo queda en null mientras la partida sigue en curso. ----

    public DateTimeOffset? FinishedAt { get; private set; }

    // Causa del término. Hoy solo "Surrender" (un jugador se rindió).
    public string? FinishReason { get; private set; }

    // Ganador y perdedor. En un empate los dos quedarán en null.
    public Guid? WinnerPlayerId { get; private set; }
    public Guid? LoserPlayerId { get; private set; }

    // Recompensa del ganador además de la apuesta (#136): la carta sorteada, o 20 cubos en su
    // lugar. Se guarda porque el sorteo es al azar y los dos jugadores deben ver lo mismo.
    public int? RewardCardId { get; private set; }
    public int RewardCubes { get; private set; }

    private Match()
    {
    }

    public static Match Create(
        Guid id,
        Guid challengerPlayerId,
        Guid opponentPlayerId,
        int locationId,
        IReadOnlyList<int> challengerDeckCardIds,
        IReadOnlyList<int> opponentDeckCardIds,
        Guid currentTurnPlayerId,
        string idempotencyKey,
        DateTimeOffset createdAt,
        string challengerDeckJson,
        string opponentDeckJson) =>
        new()
        {
            Id = id,
            ChallengerPlayerId = challengerPlayerId,
            OpponentPlayerId = opponentPlayerId,
            LocationId = locationId,
            ChallengerDeckCardIds = challengerDeckJson,
            OpponentDeckCardIds = opponentDeckJson,
            Status = MatchRules.CreatedStatus,
            CurrentTurnPlayerId = currentTurnPlayerId,
            IdempotencyKey = idempotencyKey,
            CreatedAt = createdAt,
            Stake = MatchRules.InitialStake
        };

    public bool IsFinished => Status == MatchRules.FinishedStatus;

    public bool HasPlayer(Guid playerId) =>
        playerId == ChallengerPlayerId || playerId == OpponentPlayerId;

    public Guid RivalOf(Guid playerId) =>
        playerId == ChallengerPlayerId ? OpponentPlayerId : ChallengerPlayerId;

    // RENDIRSE (Run de #134). Termina la partida de inmediato: quien se rinde pierde y el rival
    // gana con su recompensa. Una partida terminada no se puede volver a terminar (#135).
    public void Surrender(Guid playerId, WinnerReward reward, DateTimeOffset now)
    {
        if (!HasPlayer(playerId))
            throw new InvalidOperationException("El jugador no participa en esta partida.");
        if (IsFinished)
            throw new InvalidOperationException("La partida ya terminó.");

        Status = MatchRules.FinishedStatus;
        FinishReason = MatchRules.SurrenderReason;
        FinishedAt = now;
        LoserPlayerId = playerId;
        WinnerPlayerId = RivalOf(playerId);
        RewardCardId = reward.CardId;
        RewardCubes = reward.Cubes;
    }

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

    // Lo que cambia para los dos jugadores, en orden fijo (desafiante y rival).
    public IReadOnlyList<PlayerSettlement> Settlements() =>
        IsFinished
            ? [SettlementFor(ChallengerPlayerId)!, SettlementFor(OpponentPlayerId)!]
            : [];
}
