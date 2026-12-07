using Microsoft.Extensions.Logging;
using PokeArena.Api.Modules.Matchmaking.Domain;
using PokeArena.Api.Shared;

namespace PokeArena.Api.Modules.Matchmaking.Application;

// Lo que pide el cliente: el deck. Subject es el claim "sub" del JWT, de ahí sale el jugador.
public sealed record SearchMatchCommand(string? Subject, Guid? DeckId);

// CASO DE USO: BUSCAR PARTIDA (US #127, módulo Emparejamiento).
//
// Orden del flujo:
// 1. Valida la entrada (MatchmakingValidator: jugador de la sesión y deck indicado) y después,
//    con lecturas, que el jugador exista y que el deck sea suyo y cumpla RN-14.
// 2. Con el candado del jugador (transacción en PostgreSQL):
//    a. Si ya tiene una búsqueda abierta con el MISMO deck, la devuelve (doble clic, dos
//       pestañas o un reintento dejan una sola búsqueda). Con otro deck o en otro contexto,
//       se rechaza indicando la búsqueda vigente (RN-16).
//    b. Rechaza si tiene una partida activa (RN-16) o menos de 8 cubos (RN-15).
//    c. Guarda la búsqueda nueva en espera.
// 3. Intenta emparejarla de inmediato (MatchmakingPairing).
//
// La regla de una sola búsqueda abierta tiene dos barreras, como Crear Deck: el candado por
// jugador y el índice único parcial de match_searches (ADR-007).
//
// Logs (ADR-008): cada rechazo deja UNA línea de nivel Information con su código, igual que Crear
// Deck; la búsqueda nueva y el reintento también se registran. Un error inesperado (por ejemplo,
// PostgreSQL caído) no se atrapa aquí: llega al manejador global, que lo registra una vez.
public sealed class SearchMatchUseCase(
    IMatchSearchRepository searches,
    ISearchDeckLookup decks,
    ICubeBalanceLookup cubes,
    IPlayerEloLookup players,
    IActiveMatchLookup activeMatches,
    MatchmakingPairing pairing,
    TimeProvider clock,
    ILogger<SearchMatchUseCase> logger)
{
    // Punto de entrada: ejecuta el flujo y deja una línea de log con el resultado.
    public async Task<MatchSearchResult> ExecuteAsync(SearchMatchCommand command, CancellationToken cancellationToken)
    {
        var result = await ExecuteCoreAsync(command, cancellationToken);

        if (result.Error is { } error)
            logger.LogInformation(
                "Búsqueda de partida rechazada: {ErrorCode} (campo {Field}).", error.Code, error.Field);
        else if (result.IsReplay)
            logger.LogInformation(
                "Reintento de buscar partida: se devuelve la búsqueda abierta {SearchId}.", result.Search!.SearchId);

        return result;
    }

    private async Task<MatchSearchResult> ExecuteCoreAsync(SearchMatchCommand command, CancellationToken cancellationToken)
    {
        // ---- PASO 1. Entrada, jugador y deck (solo lecturas) ----
        var request = MatchmakingValidator.Search(command);
        if (request.Error is { } invalid)
            return MatchSearchResult.Failed(invalid);

        var (playerId, deckId) = (request.Value!.PlayerId, request.Value.DeckId);

        var elo = await players.FindEloAsync(playerId, cancellationToken);
        if (elo is null)
            return MatchSearchResult.Failed(MatchmakingErrors.NotAPlayer());

        // Un deck de otro jugador se trata igual que uno inexistente (como en Crear Deck).
        var deck = await decks.FindAsync(playerId, deckId, cancellationToken);
        if (deck is null)
            return MatchSearchResult.Failed(DomainError.NotFound(
                "deck-not-found",
                "El deck no existe o no es tuyo.",
                "deckId"));

        var deckProblem = MatchmakingRules.DeckProblem(
            deck.CardIds.Count,
            deck.CardIds.Distinct().Count(),
            deck.OwnedCardCount);
        if (deckProblem is not null)
            return MatchSearchResult.Failed(DomainError.Validation("invalid-deck", deckProblem, "deckId"));

        // ---- PASO 2. Con el candado del jugador ----
        var now = clock.GetUtcNow();
        MatchSearch created;
        await using (var scope = await searches.BeginPlayerScopeAsync(playerId, cancellationToken))
        {
            var open = await scope.FindOpenAsync(cancellationToken);

            // Una búsqueda que el jugador abandonó ya no cuenta: se marca como expirada antes de
            // guardar la nueva. Se guarda primero porque el índice único de búsquedas abiertas
            // rechazaría la nueva mientras la vieja siga en espera.
            if (open is not null && open.IsInactive(now))
            {
                open.Expire(now);
                await scope.SaveAsync(cancellationToken);
                open = null;
            }

            if (open is not null)
            {
                if (open.Context == MatchmakingRules.RankedContext && open.DeckId == deck.DeckId)
                {
                    // La misma búsqueda otra vez: se devuelve la que ya existe.
                    open.Touch(now);
                    await scope.CommitAsync(cancellationToken);
                    return MatchSearchResult.Replayed(MatchSearchView.From(open, now));
                }

                return MatchSearchResult.Failed(OpenSearchConflict(open));
            }

            var activeMatchId = await activeMatches.FindActiveMatchIdAsync(playerId, cancellationToken);
            if (activeMatchId is { } matchId)
                return MatchSearchResult.Failed(MatchmakingErrors.Conflict(
                    "active-match",
                    $"Tienes una partida activa ({matchId}). No puedes buscar otra partida hasta terminarla."));

            var balance = await cubes.GetBalanceAsync(playerId, cancellationToken);
            if (balance < MatchmakingRules.MinimumCubes)
                return MatchSearchResult.Failed(DomainError.Validation(
                    "insufficient-cubes",
                    $"Tienes {balance} cubos y necesitas al menos {MatchmakingRules.MinimumCubes} para buscar " +
                    "partida clasificatoria. Compra cubos para continuar.",
                    "cubes"));

            created = MatchSearch.Open(
                playerId,
                MatchmakingRules.RankedContext,
                deck.DeckId,
                deck.CardIds,
                elo.Value,
                now);
            scope.Add(created);

            try
            {
                await scope.CommitAsync(cancellationToken);
            }
            catch (OpenSearchAlreadyExistsException)
            {
                // Última barrera: otra solicitud del jugador guardó una búsqueda abierta. Es un
                // rechazo esperado (no un error): se responde 409 y el punto de entrada lo registra.
                logger.LogInformation(
                    "El índice de búsquedas abiertas rechazó una segunda búsqueda del jugador {PlayerId}.", playerId);
                return MatchSearchResult.Failed(MatchmakingErrors.Conflict(
                    "search-already-open",
                    "Ya tienes una búsqueda abierta. Consulta tu búsqueda para ver su estado."));
            }
        }

        logger.LogInformation(
            "El jugador {PlayerId} abrió la búsqueda {SearchId} con el deck {DeckId} (Elo {Elo}).",
            playerId, created.Id, deck.DeckId, elo.Value);

        // ---- PASO 3. Intentar emparejar de una vez ----
        var current = await pairing.ProcessAsync(created.Id, markSeen: false, cancellationToken) ?? created;
        return MatchSearchResult.Ok(MatchSearchView.From(current, clock.GetUtcNow()));
    }

    // #127: el rechazo indica la búsqueda vigente.
    private static DomainError OpenSearchConflict(MatchSearch open)
    {
        var message = open.Context == MatchmakingRules.RankedContext
            ? $"Ya tienes una búsqueda abierta ({open.Id}) con otro deck. Para usar otro deck, sal de la " +
              "búsqueda y busca de nuevo."
            : $"Ya tienes una búsqueda abierta de tipo {open.Context} ({open.Id}). Solo puedes tener una " +
              "búsqueda abierta a la vez.";
        return MatchmakingErrors.Conflict("search-already-open", message);
    }
}
