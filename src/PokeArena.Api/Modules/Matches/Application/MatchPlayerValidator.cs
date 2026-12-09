using PokeArena.Api.Shared;

namespace PokeArena.Api.Modules.Matches.Application;

// El jugador de la sesión y la partida que pide, ya validados.
public sealed record ValidMatchRequest(Guid PlayerId, Guid MatchId);

// VALIDACIONES DE ENTRADA de Consultar la partida y Rendirse, separadas del flujo de los casos de
// uso (igual que StartMatchValidator). Solo revisan la solicitud; que el jugador participe en la
// partida lo decide el caso de uso con la partida leída.
public static class MatchPlayerValidator
{
    public static Validated<ValidMatchRequest> Validate(string? subject, Guid matchId)
    {
        if (!Guid.TryParse(subject, out var playerId) || playerId == Guid.Empty)
            return Validated<ValidMatchRequest>.Invalid(MatchErrors.NotAPlayer());

        // La ruta ya exige un GUID; el GUID vacío nunca es una partida.
        if (matchId == Guid.Empty)
            return Validated<ValidMatchRequest>.Invalid(MatchErrors.MatchNotFound());

        return Validated<ValidMatchRequest>.Valid(new ValidMatchRequest(playerId, matchId));
    }
}
