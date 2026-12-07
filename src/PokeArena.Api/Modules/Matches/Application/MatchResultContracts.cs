using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.Api.Shared;

namespace PokeArena.Api.Modules.Matches.Application;

// CONTRATOS DE CONSULTAR Y TERMINAR LA PARTIDA (US #135 y #136, módulo Partida).

// La carta de recompensa, con lo necesario para mostrarla.
public sealed record RewardCardSummary(int CardId, string Name, string Rarity, string? ThumbnailUrl);

// La partida vista por UNO de sus jugadores. Mientras sigue en curso, Outcome es null y los
// cambios son 0. Al terminar, cada jugador ve su propio resultado:
// - el ganador: Elo +3, la apuesta (+4) y su carta o 20 cubos;
// - el perdedor: Elo +0 y la apuesta perdida (-4).
// Board es el tablero (US #129): fase, turno y su tiempo, ubicaciones, mano, energía y cementerios.
public sealed record MatchView(
    Guid MatchId,
    string Status,
    int Stake,
    Guid RivalPlayerId,
    string? FinishReason,
    DateTimeOffset? FinishedAt,
    MatchOutcome? Outcome,
    int EloChange,
    int StakeCubes,
    int RewardCubes,
    RewardCardSummary? RewardCard,
    MatchBoardView Board)
{
    public static MatchView From(MatchProgress match, Guid playerId, RewardCardSummary? rewardCard, MatchBoardView board)
    {
        var settlement = match.SettlementFor(playerId);
        return new MatchView(
            match.MatchId,
            match.Status,
            match.Stake,
            match.RivalOf(playerId),
            match.FinishReason,
            match.FinishedAt,
            settlement?.Outcome,
            settlement?.EloChange ?? 0,
            settlement?.StakeCubes ?? 0,
            settlement?.RewardCubes ?? 0,
            settlement?.RewardCardId is null ? null : rewardCard,
            board);
    }
}

public sealed record MatchQueryResult(MatchView? Match, DomainError? Error);

// IsReplay: el mismo jugador ya se había rendido (doble clic o reintento) y se devuelve el
// mismo resultado sin aplicar nada otra vez.
public sealed record SurrenderMatchResult(MatchView? Match, bool IsReplay, DomainError? Error);

public static class MatchErrors
{
    public static DomainError NotAPlayer() =>
        DomainError.NotFound("player-not-found", "La sesión actual no corresponde a una cuenta de jugador.");

    // Una partida de otros jugadores se trata igual que una inexistente (#130).
    public static DomainError MatchNotFound() =>
        DomainError.NotFound("match-not-found", "La partida no existe o no participas en ella.", "matchId");

    public static DomainError AlreadyFinished(Match match, Guid playerId) =>
        new(
            DomainErrorKind.Conflict,
            "match-already-finished",
            match.WinnerPlayerId == playerId
                ? "La partida ya terminó: tu rival se rindió primero y ganaste."
                : "La partida ya terminó.",
            "matchId");
}

// PUERTO: las partidas y sus resultados en la base de datos.
public interface IMatchResultRepository
{
    // Los jugadores, el estado y el resultado de la partida, SIN la preparación (una lectura
    // pequeña que se hace en cada consulta; ADR-010), o null si no existe.
    Task<MatchProgress?> FindProgressAsync(Guid matchId, CancellationToken cancellationToken);

    // Los datos fijos del tablero, armados desde PostgreSQL: la preparación y las cartas de los dos
    // decks, en una sola consulta al catálogo. Una carta que ya no esté en el catálogo no aparece.
    // Se usa cuando la caché no los tiene.
    Task<MatchBoardData?> FindBoardDataAsync(Guid matchId, CancellationToken cancellationToken);

    Task<RewardCardSummary?> FindCardAsync(int cardId, CancellationToken cancellationToken);

    // Abre la transacción que termina la partida y la BLOQUEA (SELECT ... FOR UPDATE). Si los
    // dos jugadores se rinden al mismo tiempo, el segundo espera al primero y luego ve la
    // partida ya terminada: la partida se termina exactamente una vez (#135).
    Task<IMatchFinishScope> BeginFinishAsync(Guid matchId, CancellationToken cancellationToken);
}

// Alcance de terminar la partida: una transacción con la partida bloqueada.
public interface IMatchFinishScope : IAsyncDisposable
{
    // La partida bloqueada, o null si no existe.
    Match? Match { get; }

    // Cartas disponibles del catálogo con esa rareza, ordenadas por Id.
    Task<IReadOnlyList<int>> GetAvailableCardIdsAsync(string rarity, CancellationToken cancellationToken);

    Task<bool> PlayerOwnsCardAsync(Guid playerId, int cardId, CancellationToken cancellationToken);

    // Guarda la partida terminada y aplica a los dos jugadores el Elo, las estadísticas, los
    // cubos y la carta de recompensa. Todo se confirma junto o nada (#136).
    Task CommitAsync(CancellationToken cancellationToken);
}
