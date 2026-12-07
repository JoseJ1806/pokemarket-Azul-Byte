using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;
using PokeArena.Api.Modules.Matches.Application;
using PokeArena.Api.Shared;

namespace PokeArena.Api.Modules.Matches.Http;

// ADAPTADOR DE ENTRADA HTTP de la partida para sus jugadores (US #129, #135 y #136).
//
// La partida no se crea por HTTP (la crea el emparejamiento, US #129). Estas rutas solo sirven
// a los dos jugadores de una partida: consultarla y rendirse. El jugador sale del token y una
// partida de otros jugadores responde 404, como si no existiera.
//
// GET  /api/me/matches/{matchId}             La partida vista por el jugador: el tablero (cuenta
//                                             regresiva, turno y su tiempo, ubicaciones, mano,
//                                             energía y cementerios) y, si terminó, lo que ganó
//                                             o perdió. La pantalla la consulta cada pocos
//                                             segundos.
// POST /api/me/matches/{matchId}/surrender   Rendirse. El primero que se rinde pierde.
//                                             200 con el resultado; 200 otra vez si el mismo
//                                             jugador repite (doble clic); 409 si el rival se
//                                             rindió antes o la partida ya terminó.
// Errores: los rechazos salen como ProblemDetails con su código (ProblemResults); un error
// inesperado lo responde el manejador global como 500 internal-error con su identificador de
// correlación (ADR-008). Aquí no hay try/catch.
public static class PlayerMatchEndpoints
{
    public static IEndpointRouteBuilder MapPlayerMatchEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/me/matches")
            .RequireAuthorization()
            .WithTags("Matches");

        group.MapGet("/{matchId:guid}", GetAsync)
            .WithName("GetMyMatch")
            .WithSummary("Consulta una partida propia: su tablero y, si terminó, su resultado.")
            .Produces<PlayerMatchResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        group.MapPost("/{matchId:guid}/surrender", SurrenderAsync)
            .WithName("SurrenderMyMatch")
            .WithSummary("Se rinde: termina la partida, el rival gana y recibe sus recompensas.")
            .Produces<PlayerMatchResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        return app;
    }

    private static async Task<IResult> GetAsync(
        Guid matchId,
        ClaimsPrincipal user,
        GetMatchUseCase useCase,
        CancellationToken cancellationToken)
    {
        var result = await useCase.ExecuteAsync(GetSubject(user), matchId, cancellationToken);
        return result.Error is { } error
            ? ProblemResults.From(error)
            : Results.Ok(PlayerMatchResponse.From(result.Match!));
    }

    private static async Task<IResult> SurrenderAsync(
        Guid matchId,
        ClaimsPrincipal user,
        SurrenderMatchUseCase useCase,
        CancellationToken cancellationToken)
    {
        var result = await useCase.ExecuteAsync(GetSubject(user), matchId, cancellationToken);
        return result.Error is { } error
            ? ProblemResults.From(error)
            : Results.Ok(PlayerMatchResponse.From(result.Match!));
    }

    // Al validar el token, ASP.NET renombra el claim "sub" a ClaimTypes.NameIdentifier.
    // Se buscan los dos nombres, igual que en DeckEndpoints y MatchmakingEndpoints.
    private static string? GetSubject(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? user.FindFirstValue(JwtRegisteredClaimNames.Sub);
}
