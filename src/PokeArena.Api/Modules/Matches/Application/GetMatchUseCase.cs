using Microsoft.Extensions.Logging;

namespace PokeArena.Api.Modules.Matches.Application;

// CASO DE USO: CONSULTAR LA PARTIDA (parte de #129, #130 y #135, módulo Partida).
//
// Devuelve la partida vista por el jugador de la sesión: el tablero (cuenta regresiva, turno en
// curso con su tiempo, ubicaciones, mano, energía y cementerios, US #129) y, si terminó, su
// resultado y lo que ganó o perdió. Así los dos jugadores ven lo mismo del tablero y el resultado
// final: el que se rinde lo recibe en la respuesta y el rival lo ve en su siguiente consulta.
//
// Un jugador que no participa no puede consultarla, aunque conozca su id (#130).
//
// Logs (ADR-008): la pantalla consulta cada 2 segundos, así que una consulta normal no deja log;
// solo los rechazos, con su código.
public sealed class GetMatchUseCase(
    IMatchResultRepository matches,
    MatchViewReader views,
    ILogger<GetMatchUseCase> logger)
{
    public async Task<MatchQueryResult> ExecuteAsync(
        string? subject,
        Guid matchId,
        CancellationToken cancellationToken)
    {
        var result = await ExecuteCoreAsync(subject, matchId, cancellationToken);

        if (result.Error is { } error)
            logger.LogInformation(
                "Consulta de la partida {MatchId} rechazada: {ErrorCode}.", matchId, error.Code);

        return result;
    }

    private async Task<MatchQueryResult> ExecuteCoreAsync(
        string? subject,
        Guid matchId,
        CancellationToken cancellationToken)
    {
        var request = MatchPlayerValidator.Validate(subject, matchId);
        if (request.Error is { } invalid)
            return new MatchQueryResult(null, invalid);

        var playerId = request.Value!.PlayerId;
        // Solo el estado y el resultado, siempre de PostgreSQL; el resto sale de la caché (ADR-010).
        var match = await matches.FindProgressAsync(matchId, cancellationToken);
        if (match is null || !match.HasPlayer(playerId))
            return new MatchQueryResult(null, MatchErrors.MatchNotFound());

        return new MatchQueryResult(await views.ReadAsync(match, playerId, cancellationToken), null);
    }
}
