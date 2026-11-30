using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.Api.Shared;

namespace PokeArena.Api.Modules.Matches.Application;

// Lo que se pide para iniciar una partida: los dos jugadores, el deck con el que entra cada
// uno y la ubicación. No viene de un cliente: lo arma el sistema (hoy, el emparejamiento),
// porque según la US #129 ningún dato enviado por el cliente influye en los mazos.
public sealed record StartMatchCommand(
    string IdempotencyKey,
    Guid ChallengerPlayerId,
    Guid ChallengerDeckId,
    Guid OpponentPlayerId,
    Guid OpponentDeckId,
    int LocationId);

public sealed record StartMatchResult(
    Match? Match,
    bool IsReplay,
    DomainError? Error);

public interface IMatchRepository
{
    Task<Match?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);
    Task<bool> PlayerExistsAsync(Guid playerId, CancellationToken cancellationToken);
    Task<bool> LocationIsAvailableAsync(int locationId, CancellationToken cancellationToken);

    // Las cartas del deck, ordenadas, SOLO si el deck es de ese jugador. Si no existe o es de
    // otro jugador, null (no se distingue entre los dos casos, igual que en Crear Deck).
    Task<IReadOnlyList<int>?> FindDeckCardIdsAsync(Guid playerId, Guid deckId, CancellationToken cancellationToken);

    Task<IReadOnlyList<int>> GetOwnedCardIdsAsync(Guid playerId, IReadOnlyList<int> cardIds, CancellationToken cancellationToken);
    Task<IMatchCreationScope> BeginCreationAsync(string idempotencyKey, CancellationToken cancellationToken);
}

public interface IMatchCreationScope : IAsyncDisposable
{
    Task<Match?> FindExistingAsync(CancellationToken cancellationToken);
    Task CommitAsync(Match match, CancellationToken cancellationToken);
}
