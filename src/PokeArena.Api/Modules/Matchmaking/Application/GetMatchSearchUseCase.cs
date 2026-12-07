using Microsoft.Extensions.Logging;

namespace PokeArena.Api.Modules.Matchmaking.Application;

// CASO DE USO: CONSULTAR LA BÚSQUEDA (US #128, módulo Emparejamiento).
//
// Devuelve la búsqueda más reciente del jugador: en espera, partida encontrada (con su id),
// cancelada o expirada. Si sigue abierta, la consulta también:
// - renueva la última consulta del jugador (si deja de consultar, la búsqueda expira);
// - intenta emparejarla, con el rango de Elo que corresponde al tiempo de espera.
//
// Logs (ADR-008): la pantalla consulta cada 2 segundos, así que una consulta normal NO deja log
// (serían miles de líneas sin información). Solo se registran los rechazos y, en
// MatchmakingPairing, lo que cambia: emparejar, vencer o no poder crear la partida.
public sealed class GetMatchSearchUseCase(
    IMatchSearchRepository searches,
    MatchmakingPairing pairing,
    TimeProvider clock,
    ILogger<GetMatchSearchUseCase> logger)
{
    public async Task<MatchSearchResult> ExecuteAsync(string? subject, CancellationToken cancellationToken)
    {
        var result = await ExecuteCoreAsync(subject, cancellationToken);

        if (result.Error is { } error)
            logger.LogInformation("Consulta de la búsqueda rechazada: {ErrorCode}.", error.Code);

        return result;
    }

    private async Task<MatchSearchResult> ExecuteCoreAsync(string? subject, CancellationToken cancellationToken)
    {
        var player = MatchmakingValidator.Player(subject);
        if (player.Error is { } invalid)
            return MatchSearchResult.Failed(invalid);

        var latest = await searches.FindLatestAsync(player.Value!.PlayerId, cancellationToken);
        if (latest is null)
            return MatchSearchResult.Failed(MatchmakingErrors.NoSearch());

        if (latest.IsOpen)
            latest = await pairing.ProcessAsync(latest.Id, markSeen: true, cancellationToken) ?? latest;

        return MatchSearchResult.Ok(MatchSearchView.From(latest, clock.GetUtcNow()));
    }
}
