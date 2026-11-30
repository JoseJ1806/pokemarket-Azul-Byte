using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.Api.Shared;

namespace PokeArena.Api.Modules.Matches.Application;

// Lo que se pide para iniciar una partida: los dos jugadores y el deck con el que entra cada uno.
// No viene de un cliente: lo arma el sistema (hoy, el emparejamiento). Según la US #129, ningún
// dato enviado por el cliente influye en las ubicaciones, el orden de los decks ni la mano
// inicial: por eso el comando no tiene ubicaciones ni orden, los decide el motor de juego.
public sealed record StartMatchCommand(
    string IdempotencyKey,
    Guid ChallengerPlayerId,
    Guid ChallengerDeckId,
    Guid OpponentPlayerId,
    Guid OpponentDeckId);

public sealed record StartMatchResult(
    Match? Match,
    bool IsReplay,
    DomainError? Error);

public interface IMatchRepository
{
    Task<Match?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);
    Task<bool> PlayerExistsAsync(Guid playerId, CancellationToken cancellationToken);

    // Las ubicaciones disponibles del catálogo, ordenadas por id, copiadas con todo lo que la
    // partida necesita (US #129). Entre ellas el motor elige las 3 de la partida.
    Task<IReadOnlyList<MatchLocationSnapshot>> GetAvailableLocationsAsync(CancellationToken cancellationToken);

    // Las cartas del deck, ordenadas, SOLO si el deck es de ese jugador. Si no existe o es de
    // otro jugador, null (no se distingue entre los dos casos, igual que en Crear Deck).
    Task<IReadOnlyList<int>?> FindDeckCardIdsAsync(Guid playerId, Guid deckId, CancellationToken cancellationToken);

    Task<IReadOnlyList<int>> GetOwnedCardIdsAsync(Guid playerId, IReadOnlyList<int> cardIds, CancellationToken cancellationToken);
    Task<IMatchCreationScope> BeginCreationAsync(string idempotencyKey, CancellationToken cancellationToken);
}

public interface IMatchCreationScope : IAsyncDisposable
{
    Task<Match?> FindExistingAsync(CancellationToken cancellationToken);

    // Guarda la partida con toda su preparación en un solo INSERT y confirma la transacción. Si no
    // se llama, no queda nada guardado.
    Task CommitAsync(Match match, CancellationToken cancellationToken);
}
