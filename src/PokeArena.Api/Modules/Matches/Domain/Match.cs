using System.Text.Json;
using PokeArena.GameEngine;

namespace PokeArena.Api.Modules.Matches.Domain;

// PARTIDA (módulo Partida, capa de dominio).
//
// Se crea en estado Created con StartMatchUseCase (US #129) y termina una sola vez (US #135).
// Hoy la única forma de terminarla es que un jugador se rinda; la resolución del turno 6 y la
// detección de abandono la terminarán cuando existan sus historias.
//
// Al crearla se guarda su PREPARACIÓN: las 3 ubicaciones y el orden barajado de cada deck. Es lo
// único que se decide al azar. La mano, el deck restante, el cementerio, la energía y el turno en
// curso no se guardan: el motor de juego los calcula con la preparación y la hora (TurnRules y
// MatchTimeline). Así la repetición reproduce la partida exactamente y ninguna consulta tiene que
// escribir para avanzar los turnos.
public sealed class Match
{
    public Guid Id { get; private set; }
    public Guid ChallengerPlayerId { get; private set; }
    public Guid OpponentPlayerId { get; private set; }

    // Las cartas de cada deck, ordenadas por id: con qué deck entró cada jugador. Sirven para
    // reconocer un reintento con la misma llave de idempotencia.
    public string ChallengerDeckCardIds { get; private set; } = "[]";
    public string OpponentDeckCardIds { get; private set; } = "[]";

    // ---- Preparación (US #129) ----

    // Las 3 ubicaciones, en el orden del tablero (lista de MatchLocationSnapshot en JSON). Son las
    // mismas para los dos jugadores.
    public string Locations { get; private set; } = "[]";

    // El deck de cada jugador barajado (JSON). La mano inicial son las 3 primeras cartas y las
    // demás se roban en ese orden. Nunca se muestra a ningún jugador, ni siquiera a su dueño.
    public string ChallengerDeckOrder { get; private set; } = "[]";
    public string OpponentDeckOrder { get; private set; } = "[]";

    // Inicio del turno 1: la creación más la cuenta regresiva (GameRules.StartDelay). Desde aquí
    // corre el tiempo de los turnos, igual para los dos jugadores.
    public DateTimeOffset StartsAt { get; private set; }

    public string Status { get; private set; } = MatchRules.CreatedStatus;

    // Heredado de la primera versión de Iniciar partida. Los dos jugadores juegan cada turno al
    // mismo tiempo, así que no se usa: queda con el desafiante.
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

    // MÉTODO DE FÁBRICA. Recibe la preparación ya hecha por el motor (ubicaciones elegidas y decks
    // barajados) y comprueba que esté completa ANTES de armar la partida: si algo falta, lanza una
    // excepción y la partida no existe, nunca con datos parciales (US #129).
    public static Match Create(
        Guid id,
        Guid challengerPlayerId,
        Guid opponentPlayerId,
        IReadOnlyList<int> challengerDeckCardIds,
        IReadOnlyList<int> opponentDeckCardIds,
        IReadOnlyList<MatchLocationSnapshot> locations,
        IReadOnlyList<int> challengerDeckOrder,
        IReadOnlyList<int> opponentDeckOrder,
        string idempotencyKey,
        DateTimeOffset createdAt)
    {
        if (locations.Count != GameRules.LocationsPerMatch
            || locations.Select(location => location.LocationId).Distinct().Count() != locations.Count)
            throw new ArgumentException(
                $"La partida necesita {GameRules.LocationsPerMatch} ubicaciones distintas.", nameof(locations));
        if (!IsShuffleOf(challengerDeckOrder, challengerDeckCardIds))
            throw new ArgumentException("El deck barajado del desafiante no tiene las cartas de su deck.", nameof(challengerDeckOrder));
        if (!IsShuffleOf(opponentDeckOrder, opponentDeckCardIds))
            throw new ArgumentException("El deck barajado del rival no tiene las cartas de su deck.", nameof(opponentDeckOrder));

        return new Match
        {
            Id = id,
            ChallengerPlayerId = challengerPlayerId,
            OpponentPlayerId = opponentPlayerId,
            ChallengerDeckCardIds = JsonSerializer.Serialize(challengerDeckCardIds.Order().ToList()),
            OpponentDeckCardIds = JsonSerializer.Serialize(opponentDeckCardIds.Order().ToList()),
            Locations = JsonSerializer.Serialize(locations),
            ChallengerDeckOrder = JsonSerializer.Serialize(challengerDeckOrder),
            OpponentDeckOrder = JsonSerializer.Serialize(opponentDeckOrder),
            StartsAt = createdAt + GameRules.StartDelay,
            Status = MatchRules.CreatedStatus,
            CurrentTurnPlayerId = challengerPlayerId,
            IdempotencyKey = idempotencyKey,
            CreatedAt = createdAt,
            Stake = MatchRules.InitialStake
        };
    }

    public bool IsFinished => Status == MatchRules.FinishedStatus;

    public bool HasPlayer(Guid playerId) =>
        playerId == ChallengerPlayerId || playerId == OpponentPlayerId;

    public bool IsChallenger(Guid playerId) => playerId == ChallengerPlayerId;

    public Guid RivalOf(Guid playerId) =>
        playerId == ChallengerPlayerId ? OpponentPlayerId : ChallengerPlayerId;

    // ---- Lectura de la preparación ----

    public IReadOnlyList<MatchLocationSnapshot> ReadLocations() =>
        JsonSerializer.Deserialize<List<MatchLocationSnapshot>>(Locations) ?? [];

    // La preparación tal como la usa el motor de juego. Con ella, TurnRules calcula el estado de
    // cualquier turno, igual en la partida que en su repetición.
    public MatchSetup ReadSetup() =>
        new(
            ReadLocations().Select(location => location.ToEngine()).ToList(),
            ReadCardIds(ChallengerDeckOrder),
            ReadCardIds(OpponentDeckOrder));

    private static IReadOnlyList<int> ReadCardIds(string json) =>
        JsonSerializer.Deserialize<List<int>>(json) ?? [];

    // El deck barajado tiene exactamente las mismas cartas que el deck, solo en otro orden.
    private static bool IsShuffleOf(IReadOnlyList<int> order, IReadOnlyList<int> deck) =>
        order.Count == deck.Count && order.Order().SequenceEqual(deck.Order());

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
