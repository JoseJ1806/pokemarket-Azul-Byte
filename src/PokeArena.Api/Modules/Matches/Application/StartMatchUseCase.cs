using System.Text.Json;
using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.Api.Shared;
using PokeArena.GameEngine;

namespace PokeArena.Api.Modules.Matches.Application;

// CASO DE USO: INICIAR LA PARTIDA (US #129, módulo Partida).
//
// Es una historia "Yo como sistema": la partida no la pide un jugador desde una pantalla, la
// crea el sistema cuando el emparejamiento encuentra rival (más adelante también el bot y los
// torneos). Por eso no tiene endpoint propio y recibe DECKS, no listas de cartas: cada jugador
// entra con el deck que eligió, y ningún dato del cliente influye en los mazos.
//
// Orden del flujo:
// 1. Valida la llave de idempotencia, los jugadores, los decks y la ubicación (sin base).
// 2. Lee las cartas de cada deck, solo si el deck es de ese jugador.
// 3. Si la llave ya creó una partida, la devuelve (o rechaza si los datos son otros).
// 4. Comprueba que existan los jugadores y la ubicación, y que cada deck cumpla RN-14:
//    12 cartas distintas que el jugador todavía posee.
// 5. Con el candado de la llave, pide al motor el estado inicial y guarda la partida. Si el
//    motor falla, no queda nada guardado.
public sealed class StartMatchUseCase(IMatchRepository matches, IGameEngine engine)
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
        if (command.LocationId <= 0)
            return Failed(DomainError.Validation("invalid-location", "La ubicación no es válida.", "locationId"));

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

        // ---- PASO 4. Jugadores, ubicación y RN-14 ----
        if (!await matches.PlayerExistsAsync(command.ChallengerPlayerId, cancellationToken))
            return Failed(DomainError.NotFound("player-not-found", "No existe el jugador desafiante.", "challengerPlayerId"));
        if (!await matches.PlayerExistsAsync(command.OpponentPlayerId, cancellationToken))
            return Failed(DomainError.NotFound("player-not-found", "No existe el jugador rival.", "opponentPlayerId"));
        if (!await matches.LocationIsAvailableAsync(command.LocationId, cancellationToken))
            return Failed(DomainError.NotFound("location-not-found", "La ubicación no existe o no está disponible.", "locationId"));

        var challengerDeckError = await ValidateDeckAsync(
            command.ChallengerPlayerId, challengerCards, "El deck del desafiante", "challengerDeckId", cancellationToken);
        if (challengerDeckError is not null)
            return Failed(challengerDeckError);

        var opponentDeckError = await ValidateDeckAsync(
            command.OpponentPlayerId, opponentCards, "El deck del rival", "opponentDeckId", cancellationToken);
        if (opponentDeckError is not null)
            return Failed(opponentDeckError);

        // ---- PASO 5. Crear la partida con el candado de la llave ----
        await using var scope = await matches.BeginCreationAsync(command.IdempotencyKey, cancellationToken);
        var concurrent = await scope.FindExistingAsync(cancellationToken);
        if (concurrent is not null)
            return ReplayOrConflict(concurrent, command, challengerCards, opponentCards);

        var matchId = Guid.CreateVersion7();
        var challengerJson = JsonSerializer.Serialize(challengerCards);
        var opponentJson = JsonSerializer.Serialize(opponentCards);

        MatchSnapshot snapshot;
        try
        {
            snapshot = await engine.StartAsync(
                new StartMatchRequest(
                    matchId,
                    command.ChallengerPlayerId,
                    command.OpponentPlayerId,
                    new MatchDeck(command.ChallengerPlayerId, challengerCards),
                    new MatchDeck(command.OpponentPlayerId, opponentCards),
                    command.LocationId),
                cancellationToken);
        }
        catch (ArgumentException exception)
        {
            return Failed(DomainError.Validation("invalid-match-state", exception.Message, null));
        }
        catch (Exception)
        {
            return Failed(DomainError.Unavailable("game-engine-unavailable", "El motor de juego no pudo iniciar la partida."));
        }

        var match = Match.Create(
            snapshot.MatchId,
            snapshot.ChallengerId,
            snapshot.OpponentId,
            snapshot.LocationId,
            snapshot.Challenger.CardIds,
            snapshot.Opponent.CardIds,
            snapshot.CurrentTurnPlayerId,
            command.IdempotencyKey,
            DateTimeOffset.UtcNow,
            challengerJson,
            opponentJson);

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
    // se rechaza. Se comparan las cartas de los decks, que son las que quedaron guardadas.
    private static StartMatchResult ReplayOrConflict(
        Match existing,
        StartMatchCommand command,
        IReadOnlyList<int> challengerCards,
        IReadOnlyList<int> opponentCards)
    {
        var sameRequest =
            existing.ChallengerPlayerId == command.ChallengerPlayerId &&
            existing.OpponentPlayerId == command.OpponentPlayerId &&
            existing.LocationId == command.LocationId &&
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
