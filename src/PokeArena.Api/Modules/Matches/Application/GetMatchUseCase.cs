namespace PokeArena.Api.Modules.Matches.Application;

// CASO DE USO: CONSULTAR LA PARTIDA (parte de #130 y #135, módulo Partida).
//
// Devuelve la partida vista por el jugador de la sesión: si sigue en curso o, si terminó, su
// resultado y lo que ganó o perdió. Así los dos jugadores ven el resultado final: el que se
// rinde lo recibe en la respuesta y el rival lo ve en su siguiente consulta.
//
// Un jugador que no participa no puede consultarla, aunque conozca su id (#130).
public sealed class GetMatchUseCase(IMatchResultRepository matches)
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

        var card = match.RewardCardId is { } cardId
            ? await matches.FindCardAsync(cardId, cancellationToken)
            : null;
        return new MatchQueryResult(MatchView.From(match, playerId, card), null);
    }
}
