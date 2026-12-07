using Microsoft.Extensions.Logging;
using PokeArena.Api.Modules.Matchmaking.Domain;

namespace PokeArena.Api.Modules.Matchmaking.Application;

// EMPAREJAMIENTO (módulo Emparejamiento, capa de aplicación).
//
// No hay un proceso aparte que recorra la fila: cada vez que un jugador busca o consulta su
// búsqueda, esta clase intenta emparejarlo. Como todas las instancias de la API leen la misma
// tabla y los bloqueos viven en PostgreSQL, funciona igual con una o con varias instancias.
//
// Tres pasos (ADR-007):
// 1. EMPAREJAR (transacción corta): se elige un rival, se bloquean las DOS filas en orden de Id
//    y se vuelve a comprobar que las dos siguen en espera. Solo entonces las dos pasan a
//    Pairing con un PairingId compartido. Una fila bloqueada solo la puede cambiar una
//    transacción a la vez, así que un jugador nunca queda en dos emparejamientos.
// 2. CREAR LA PARTIDA (fuera de la transacción): se pide al módulo Partida con la llave de
//    idempotencia del emparejamiento.
// 3. CERRAR: si la partida se creó, las dos búsquedas pasan a MatchFound con su id; si no, las
//    dos vuelven a Waiting con el motivo. Nunca queda un jugador con partida y el otro sin ella.
//    Las dos filas se bloquean en el mismo orden de Id que en el paso 1.
//
// Si la instancia se cae entre el paso 1 y el 3, las búsquedas quedan en Pairing. La siguiente
// consulta de cualquiera de los dos, pasados 10 segundos, repite los pasos 2 y 3 con la misma
// llave: o recupera la partida ya creada o la crea por primera vez.
//
// Como todos bloquean en orden de Id, dos solicitudes no deberían esperarse mutuamente. Si
// PostgreSQL igual cancela el paso 1 por un bloqueo mutuo, no se cambió nada: se responde con el
// estado actual de la búsqueda y la siguiente consulta lo vuelve a intentar.
//
// EXCEPCIONES Y LOGS (ADR-008). Lo que cambia el estado deja una línea: emparejar y vencer como
// Information; reintentar un emparejamiento a medias y no poder crear la partida como Warning.
// Solo hay dos excepciones que este paso atrapa a propósito, cada una registrada UNA vez:
// - MatchSearchDeadlockException (paso 1): la transacción se deshizo entera, se reintenta en la
//   siguiente consulta;
// - cualquier falla de los pasos 2 y 3: las dos búsquedas quedan en Pairing y se recuperan a
//   los 10 segundos, así que no se le muestra un 500 al jugador por algo que se arregla solo.
// Cualquier otra excepción del paso 1 (por ejemplo, PostgreSQL caído) no se atrapa: llega al
// manejador global, que la registra con el identificador de correlación.
public sealed class MatchmakingPairing(
    IMatchSearchRepository searches,
    IPairedMatchStarter matchStarter,
    TimeProvider clock,
    ILogger<MatchmakingPairing> logger)
{
    // markSeen indica que el jugador está consultando: renueva su última consulta.
    public async Task<MatchSearch?> ProcessAsync(Guid searchId, bool markSeen, CancellationToken cancellationToken)
    {
        MatchSearch? search;
        PairedMatchRequest? request;
        try
        {
            (search, request) = await PairAsync(searchId, markSeen, cancellationToken);
        }
        catch (MatchSearchDeadlockException exception)
        {
            // PostgreSQL canceló este intento para deshacer un bloqueo mutuo con otra solicitud.
            // Su transacción se deshizo entera: se responde con el estado actual (no un error 500)
            // y la siguiente consulta lo vuelve a intentar.
            logger.LogWarning(
                exception,
                "Búsqueda {SearchId}: PostgreSQL canceló el emparejamiento por un bloqueo mutuo. Se reintenta en la siguiente consulta.",
                searchId);
            return await searches.FindAsync(searchId, cancellationToken);
        }

        // Sin rival por ahora: la búsqueda queda como se guardó en el paso 1.
        if (request is null)
            return search;

        // PASOS 2 Y 3. Crear la partida y cerrar el emparejamiento. Después se vuelve a leer la
        // búsqueda, porque el paso 3 la cambió en la base de datos.
        await FinishPairingAsync(request, cancellationToken);
        return await searches.FindAsync(searchId, cancellationToken);
    }

    // PASO 1. EMPAREJAR (o preparar el reintento de un emparejamiento a medias), en una
    // transacción. Devuelve la búsqueda como quedó y, si hay que crear la partida, lo que se le
    // pide al módulo Partida.
    private async Task<(MatchSearch? Search, PairedMatchRequest? Request)> PairAsync(
        Guid searchId,
        bool markSeen,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var scope = await searches.BeginPairingScopeAsync(searchId, cancellationToken);

        var snapshot = scope.Snapshot;
        if (snapshot is null || !snapshot.IsOpen)
            return (snapshot, null);

        // Se elige rival con lo leído, sin bloquear. Después se bloquean las dos filas y se
        // vuelve a comprobar todo, porque otra instancia pudo cambiarlas mientras tanto.
        MatchSearch? candidate = null;
        if (snapshot.Status == MatchSearchStatus.Waiting && !snapshot.IsInactive(now))
            candidate = await scope.FindCandidateAsync(snapshot, now, cancellationToken);

        var ids = candidate is null ? new[] { searchId } : new[] { searchId, candidate.Id };
        var locked = await scope.LockAsync(ids, cancellationToken);
        var search = locked.SingleOrDefault(item => item.Id == searchId);
        var rival = candidate is null ? null : locked.SingleOrDefault(item => item.Id == candidate.Id);
        if (search is null)
            return (null, null);

        PairedMatchRequest? request = null;
        if (search.Status == MatchSearchStatus.Waiting)
        {
            if (search.IsInactive(now))
            {
                // Dejó de consultar: queda fuera de la búsqueda y nunca se empareja (#128).
                search.Expire(now);
                await scope.CommitAsync(cancellationToken);
                logger.LogInformation(
                    "La búsqueda {SearchId} del jugador {PlayerId} venció por inactividad (última consulta {LastSeenAt}).",
                    search.Id, search.PlayerId, search.LastSeenAt);
                return (search, null);
            }

            if (markSeen)
                search.Touch(now);

            // El rival sigue en espera y activo (pudo emparejarse, salir o vencer).
            if (rival is not null && rival.Status == MatchSearchStatus.Waiting && !rival.IsInactive(now))
            {
                var pairingId = Guid.CreateVersion7();
                search.BeginPairing(pairingId, now);
                rival.BeginPairing(pairingId, now);
                request = BuildRequest(pairingId, search, rival);
            }

            await scope.CommitAsync(cancellationToken);
            if (request is not null)
                logger.LogInformation(
                    "Emparejamiento {PairingId}: búsquedas {SearchId} (Elo {Elo}) y {RivalSearchId} (Elo {RivalElo}).",
                    request.PairingId, search.Id, search.Elo, rival!.Id, rival.Elo);
        }
        else if (search.Status == MatchSearchStatus.Pairing)
        {
            if (markSeen)
                search.Touch(now);

            // Otra solicitud ya está creando la partida. Solo se reintenta si el
            // emparejamiento lleva demasiado tiempo sin cerrarse.
            if (search.PairedAt is { } pairedAt && now - pairedAt >= MatchmakingRules.PairingRetryAfter)
            {
                var pairingId = search.PairingId!.Value;
                var partner = await scope.FindPartnerAsync(search, cancellationToken);
                if (partner is null)
                {
                    search.ReturnToWaiting("No se pudo completar el emparejamiento. Sigues en la búsqueda.");
                    logger.LogWarning(
                        "Emparejamiento {PairingId}: no se encontró la otra búsqueda; {SearchId} vuelve a la espera.",
                        pairingId, search.Id);
                }
                else
                {
                    logger.LogWarning(
                        "Emparejamiento {PairingId} sin cerrar desde {PairedAt}: se reintenta crear la partida.",
                        pairingId, pairedAt);
                    search.BeginPairing(pairingId, now);
                    request = BuildRequest(pairingId, search, partner);
                }
            }

            await scope.CommitAsync(cancellationToken);
        }
        else
        {
            // Mientras se esperaba el bloqueo, la búsqueda encontró partida, se canceló o
            // expiró: no hay nada que hacer.
            return (search, null);
        }

        return (search, request);
    }

    private async Task FinishPairingAsync(PairedMatchRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var outcome = await matchStarter.StartAsync(request, cancellationToken);
            if (outcome.MatchId is { } matchId)
            {
                await searches.CompletePairingAsync(request.PairingId, matchId, clock.GetUtcNow(), cancellationToken);
                logger.LogInformation(
                    "Emparejamiento {PairingId}: partida {MatchId} entre {Challenger} y {Opponent}.",
                    request.PairingId, matchId, request.ChallengerId, request.OpponentId);
            }
            else
            {
                var reason = outcome.FailureReason ?? "No se pudo crear la partida.";
                await searches.ReturnPairingToWaitingAsync(request.PairingId, reason, cancellationToken);
                logger.LogWarning(
                    "Emparejamiento {PairingId}: la partida no se creó ({Reason}). Ambos vuelven a la búsqueda.",
                    request.PairingId, reason);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A propósito NO se relanza: las dos búsquedas quedan en Pairing y se reintenta en una
            // consulta posterior (10 s). Se registra aquí, una sola vez, porque el manejador
            // global no la va a ver.
            logger.LogError(
                exception,
                "Emparejamiento {PairingId}: falla al crear la partida o al cerrar el emparejamiento.",
                request.PairingId);
        }
    }

    // La búsqueda más antigua es la del desafiante. El orden es fijo para que un reintento
    // pida exactamente la misma partida.
    private static PairedMatchRequest BuildRequest(Guid pairingId, MatchSearch first, MatchSearch second)
    {
        var (challenger, opponent) =
            (first.CreatedAt, first.Id).CompareTo((second.CreatedAt, second.Id)) <= 0
                ? (first, second)
                : (second, first);

        return new PairedMatchRequest(
            pairingId,
            challenger.PlayerId,
            challenger.DeckId,
            opponent.PlayerId,
            opponent.DeckId);
    }
}
