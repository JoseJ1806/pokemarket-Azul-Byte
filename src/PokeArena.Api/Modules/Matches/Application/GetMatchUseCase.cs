namespace PokeArena.Api.Modules.Matches.Application;

// CASO DE USO: CONSULTAR LA PARTIDA (parte de #129, #130 y #135, módulo Partida).
//
// Devuelve la partida vista por el jugador de la sesión: el tablero (cuenta regresiva, turno en
// curso con su tiempo, ubicaciones, mano, energía y cementerios, US #129) y, si terminó, su
// resultado y lo que ganó o perdió. Así los dos jugadores ven lo mismo del tablero y el resultado
// final: el que se rinde lo recibe en la respuesta y el rival lo ve en su siguiente consulta.
//
// Un jugador que no participa no puede consultarla, aunque conozca su id (#130).
public sealed class GetMatchUseCase(IMatchResultRepository matches, MatchViewReader views)
{
    public async Task<MatchQueryResult> ExecuteAsync(
        string? subject,
        Guid matchId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(subject, out var playerId))
            return new MatchQueryResult(null, MatchErrors.NotAPlayer());

        var match = await matches.FindAsync(matchId, cancellationToken);
        if (match is null || !match.HasPlayer(playerId))
            return new MatchQueryResult(null, MatchErrors.MatchNotFound());

        return new MatchQueryResult(await views.ReadAsync(match, playerId, cancellationToken), null);
    }
}
