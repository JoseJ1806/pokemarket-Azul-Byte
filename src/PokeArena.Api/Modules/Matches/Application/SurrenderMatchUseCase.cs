using Microsoft.Extensions.Logging;
using PokeArena.Api.Modules.Collection.Application;
using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.Api.Shared;

namespace PokeArena.Api.Modules.Matches.Application;

// CASO DE USO: RENDIRSE (Run de #134, que termina la partida según #135 y asigna recompensas
// y castigos según #136).
//
// El primer jugador que se rinde pierde: la partida termina de inmediato y el rival gana.
//
// Orden del flujo:
// 1. Identifica al jugador por su sesión.
// 2. Abre la transacción y BLOQUEA la partida. Si el rival se está rindiendo al mismo tiempo,
//    esta solicitud espera a que él termine.
// 3. Comprueba que el jugador participe y que la partida siga en curso. Si ya terminó:
//    - la terminó él mismo (doble clic o reintento): devuelve el mismo resultado;
//    - se rindió el rival primero: se rechaza y el jugador ve que ganó.
// 4. Sortea la recompensa del ganador en el servidor: rareza según las probabilidades
//    publicadas y luego una carta de esa rareza. Si no hay cartas de esa rareza, o el ganador
//    ya tiene la carta sorteada, recibe 20 cubos. Ningún dato del cliente influye.
// 5. Termina la partida y aplica a los dos jugadores Elo, estadísticas, cubos y carta en la
//    misma transacción: si algo falla, no queda ningún cambio a medias.
//
// El azar viene de IRandomSource, el mismo puerto que usa la colección inicial: en producción
// es el generador criptográfico del sistema y en las pruebas un doble controlado.
//
// La respuesta es la misma que la de Consultar la partida (MatchViewReader): el resultado y el
// tablero tal como quedó al rendirse.
//
// Logs (ADR-008): el término de la partida deja una línea con el ganador y lo que recibió; los
// rechazos y los reintentos, una línea de nivel Information. Una falla al guardar (por ejemplo,
// PostgreSQL caído) deshace la transacción entera y llega al manejador global.
public sealed class SurrenderMatchUseCase(
    IMatchResultRepository matches,
    IRandomSource random,
    TimeProvider clock,
    MatchViewReader views,
    ILogger<SurrenderMatchUseCase> logger)
{
    // Punto de entrada: ejecuta el flujo y deja una línea de log con el rechazo o el reintento.
    public async Task<SurrenderMatchResult> ExecuteAsync(
        string? subject,
        Guid matchId,
        CancellationToken cancellationToken)
    {
        var result = await ExecuteCoreAsync(subject, matchId, cancellationToken);

        if (result.Error is { } error)
            logger.LogInformation(
                "Rendición rechazada en la partida {MatchId}: {ErrorCode}.", matchId, error.Code);
        else if (result.IsReplay)
            logger.LogInformation(
                "Reintento de rendirse: la partida {MatchId} ya había terminado con esta rendición.", matchId);

        return result;
    }

    private async Task<SurrenderMatchResult> ExecuteCoreAsync(
        string? subject,
        Guid matchId,
        CancellationToken cancellationToken)
    {
        // ---- PASO 1. Jugador ----
        var request = MatchPlayerValidator.Validate(subject, matchId);
        if (request.Error is { } invalid)
            return Failed(invalid);

        var playerId = request.Value!.PlayerId;

        // ---- PASO 2. Bloquear la partida ----
        await using var scope = await matches.BeginFinishAsync(matchId, cancellationToken);
        var match = scope.Match;

        // ---- PASO 3. ¿Participa? ¿Sigue en curso? ----
        if (match is null || !match.HasPlayer(playerId))
            return Failed(MatchErrors.MatchNotFound());

        if (match.IsFinished)
        {
            var surrenderedBefore =
                match.FinishReason == MatchRules.SurrenderReason && match.LoserPlayerId == playerId;
            return surrenderedBefore
                ? new SurrenderMatchResult(await views.ReadAsync(match.Progress(), playerId, cancellationToken), true, null)
                : Failed(MatchErrors.AlreadyFinished(match, playerId));
        }

        // ---- PASO 4. Recompensa del ganador ----
        var winnerId = match.RivalOf(playerId);
        var reward = await DrawRewardAsync(scope, winnerId, cancellationToken);

        // ---- PASO 5. Terminar y aplicar todo junto ----
        match.Surrender(playerId, reward, clock.GetUtcNow());
        await scope.CommitAsync(cancellationToken);
        logger.LogInformation(
            "El jugador {PlayerId} se rindió en la partida {MatchId}. Gana {WinnerPlayerId}: apuesta de {Stake} cubos, " +
            "carta {CardId} o {RewardCubes} cubos de recompensa.",
            playerId, match.Id, winnerId, match.Stake, match.RewardCardId, match.RewardCubes);

        return new SurrenderMatchResult(await views.ReadAsync(match.Progress(), playerId, cancellationToken), false, null);
    }

    private async Task<WinnerReward> DrawRewardAsync(
        IMatchFinishScope scope,
        Guid winnerId,
        CancellationToken cancellationToken)
    {
        var rarity = MatchRewardRules.RarityFor(random.Next(MatchRewardRules.TotalWeight));
        var candidates = await scope.GetAvailableCardIdsAsync(rarity, cancellationToken);
        if (candidates.Count == 0)
            return WinnerReward.CubesInstead();

        var cardId = candidates[random.Next(candidates.Count)];
        return await scope.PlayerOwnsCardAsync(winnerId, cardId, cancellationToken)
            ? WinnerReward.CubesInstead()
            : WinnerReward.Card(cardId);
    }

    private static SurrenderMatchResult Failed(DomainError error) => new(null, false, error);
}
