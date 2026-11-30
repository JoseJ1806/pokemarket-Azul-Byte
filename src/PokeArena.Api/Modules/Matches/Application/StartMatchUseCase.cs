using System.Text.Json;
using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.Api.Shared;
using PokeArena.GameEngine;

namespace PokeArena.Api.Modules.Matches.Application;

// CASO DE USO: INICIAR LA PARTIDA (US #129, módulo Partida).
//
// Es una historia "Yo como sistema": la partida no la pide un jugador desde una pantalla, la crea
// el sistema cuando el emparejamiento encuentra rival. Por eso no tiene endpoint propio y recibe
// DECKS, no listas de cartas: cada jugador entra con el deck que eligió.
//
// Orden del flujo:
// 1. Valida la llave de idempotencia, los jugadores y los decks (sin base).
// 2. Lee las cartas de cada deck, solo si el deck es de ese jugador.
// 3. Si la llave ya creó una partida, la devuelve (o rechaza si los datos son otros). Un reintento
//    nunca vuelve a sortear: devuelve las mismas ubicaciones y el mismo orden.
// 4. Comprueba que existan los jugadores y que cada deck cumpla RN-14: 12 cartas distintas que el
//    jugador todavía posee.
// 5. Con el candado de la llave, PREPARA la partida con el motor de juego, en el servidor:
//    a. elige al azar 3 ubicaciones distintas del catálogo con al menos 2 que permitan jugar
//       cartas. Si no se puede, la partida no se crea y se explica la causa (el emparejamiento
//       devuelve a los dos jugadores a la búsqueda con ese mensaje);
//    b. baraja al azar el deck de cada jugador: sus 3 primeras cartas son la mano inicial.
// 6. Guarda la partida con su preparación, la apuesta de 4 cubos y el inicio del turno 1 (la
//    creación más la cuenta regresiva de 5 segundos) en UNA transacción. Si algo falla antes de
//    confirmar, no queda ninguna partida, tampoco con datos parciales.
//
// Ningún dato del cliente participa: las ubicaciones salen del catálogo, las cartas de los decks
// guardados y el azar del generador del servidor (IGameRandom).
public sealed class StartMatchUseCase(IMatchRepository matches, IGameEngine engine, TimeProvider clock)
{
    public async Task<StartMatchResult> ExecuteAsync(
        StartMatchCommand command,
        CancellationToken cancellationToken)
    {
        // ---- PASO 1. Datos de entrada ----
        if (string.IsNullOrWhiteSpace(command.IdempotencyKey))
            return Failed(DomainError.Validation(
                "missing-idempotency-key",
                "Se requiere una llave de idempotencia para crear la partida.",
                "idempotencyKey"));
        if (command.ChallengerPlayerId == Guid.Empty)
            return Failed(DomainError.Validation("invalid-player", "El jugador desafiante no es válido.", "challengerPlayerId"));
        if (command.OpponentPlayerId == Guid.Empty)
            return Failed(DomainError.Validation("invalid-player", "El rival no es válido.", "opponentPlayerId"));
        if (command.OpponentPlayerId == command.ChallengerPlayerId)
            return Failed(DomainError.Validation("invalid-opponent", "Un jugador no puede iniciar una partida contra sí mismo.", "opponentPlayerId"));
        if (command.ChallengerDeckId == Guid.Empty)
            return Failed(DomainError.Validation("deck-required", "Falta el deck del desafiante.", "challengerDeckId"));
        if (command.OpponentDeckId == Guid.Empty)
            return Failed(DomainError.Validation("deck-required", "Falta el deck del rival.", "opponentDeckId"));

        // ---- PASO 2. Cartas de cada deck (solo si es del jugador) ----
        var challengerCards = await matches.FindDeckCardIdsAsync(
            command.ChallengerPlayerId,
            command.ChallengerDeckId,
            cancellationToken);
        if (challengerCards is null)
            return Failed(DomainError.NotFound("deck-not-found", "El deck del desafiante no existe o no es suyo.", "challengerDeckId"));

        var opponentCards = await matches.FindDeckCardIdsAsync(
            command.OpponentPlayerId,
            command.OpponentDeckId,
            cancellationToken);
        if (opponentCards is null)
            return Failed(DomainError.NotFound("deck-not-found", "El deck del rival no existe o no es suyo.", "opponentDeckId"));

        // ---- PASO 3. ¿La llave ya creó una partida? ----
        var existing = await matches.FindByIdempotencyKeyAsync(command.IdempotencyKey, cancellationToken);
        if (existing is not null)
            return ReplayOrConflict(existing, command, challengerCards, opponentCards);

        // ---- PASO 4. Jugadores y RN-14 ----
        if (!await matches.PlayerExistsAsync(command.ChallengerPlayerId, cancellationToken))
            return Failed(DomainError.NotFound("player-not-found", "No existe el jugador desafiante.", "challengerPlayerId"));
        if (!await matches.PlayerExistsAsync(command.OpponentPlayerId, cancellationToken))
            return Failed(DomainError.NotFound("player-not-found", "No existe el jugador rival.", "opponentPlayerId"));

        var challengerDeckError = await ValidateDeckAsync(
            command.ChallengerPlayerId, challengerCards, "El deck del desafiante", "challengerDeckId", cancellationToken);
        if (challengerDeckError is not null)
            return Failed(challengerDeckError);

        var opponentDeckError = await ValidateDeckAsync(
            command.OpponentPlayerId, opponentCards, "El deck del rival", "opponentDeckId", cancellationToken);
        if (opponentDeckError is not null)
            return Failed(opponentDeckError);

        // ---- PASO 5. Preparar la partida con el candado de la llave ----
        await using var scope = await matches.BeginCreationAsync(command.IdempotencyKey, cancellationToken);
        var concurrent = await scope.FindExistingAsync(cancellationToken);
        if (concurrent is not null)
            return ReplayOrConflict(concurrent, command, challengerCards, opponentCards);

        var catalog = await matches.GetAvailableLocationsAsync(cancellationToken);

        Match match;
        try
        {
            var preparation = engine.Prepare(
                challengerCards,
                opponentCards,
                catalog.Select(location => location.ToEngine()).ToList());
            if (preparation.Problem is { } problem)
                return Failed(DomainError.Unavailable(problem.Code, problem.Message));

            var setup = preparation.Setup
                ?? throw new InvalidOperationException("El motor no devolvió la preparación de la partida.");

            // Las ubicaciones elegidas, copiadas del catálogo en el orden del tablero.
            var chosen = setup.Locations
                .Select(location => catalog.First(item => item.LocationId == location.LocationId))
                .ToList();

            match = Match.Create(
                Guid.CreateVersion7(),
                command.ChallengerPlayerId,
                command.OpponentPlayerId,
                challengerCards,
                opponentCards,
                chosen,
                setup.ChallengerDeckOrder,
                setup.OpponentDeckOrder,
                command.IdempotencyKey,
                clock.GetUtcNow());
        }
        catch (ArgumentException exception)
        {
            return Failed(DomainError.Validation("invalid-match-state", exception.Message));
        }
        catch (Exception)
        {
            return Failed(DomainError.Unavailable("game-engine-unavailable", "El motor de juego no pudo preparar la partida."));
        }

        // ---- PASO 6. Guardar todo junto ----
        await scope.CommitAsync(match, cancellationToken);
        return new StartMatchResult(match, false, null);
    }

    // RN-14 con una sola consulta de propiedad sobre las cartas del deck.
    private async Task<DomainError?> ValidateDeckAsync(
        Guid playerId,
        IReadOnlyList<int> cardIds,
        string deckName,
        string field,
        CancellationToken cancellationToken)
    {
        var owned = await matches.GetOwnedCardIdsAsync(playerId, cardIds, cancellationToken);
        var problem = MatchRules.DeckProblem(cardIds.Count, cardIds.Distinct().Count(), owned.Count);
        return problem is null
            ? null
            : DomainError.Validation("invalid-deck", $"{deckName} {problem}", field);
    }

    // Misma llave: si los datos son los mismos, es un reintento y se devuelve la partida; si no,
    // se rechaza. Se comparan los jugadores y las cartas de los decks; las ubicaciones y el orden
    // no, porque los decide el sistema.
    private static StartMatchResult ReplayOrConflict(
        Match existing,
        StartMatchCommand command,
        IReadOnlyList<int> challengerCards,
        IReadOnlyList<int> opponentCards)
    {
        var sameRequest =
            existing.ChallengerPlayerId == command.ChallengerPlayerId &&
            existing.OpponentPlayerId == command.OpponentPlayerId &&
            DeckMatches(existing.ChallengerDeckCardIds, challengerCards) &&
            DeckMatches(existing.OpponentDeckCardIds, opponentCards);

        return sameRequest
            ? new StartMatchResult(existing, true, null)
            : Failed(new DomainError(
                DomainErrorKind.Conflict,
                "idempotency-key-conflict",
                "La llave de idempotencia ya se usó con datos distintos.",
                "idempotencyKey"));
    }

    private static bool DeckMatches(string storedJson, IReadOnlyList<int> requested)
    {
        try
        {
            var stored = JsonSerializer.Deserialize<IReadOnlyList<int>>(storedJson);
            return stored is not null && stored.Order().SequenceEqual(requested.Order());
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static StartMatchResult Failed(DomainError error) =>
        new(null, false, error);
}
