using PokeArena.Api.Modules.Matches.Application;
using PokeArena.Api.Modules.Matches.Http;
using PokeArena.Api.Modules.Matches.Infrastructure;
using PokeArena.GameEngine;

namespace PokeArena.Api.Modules.Matches;

// Registro del módulo Partida.
//
// La partida la crea el sistema (hoy, el emparejamiento) con StartMatchUseCase, nunca un cliente
// directamente (US #129). El motor de juego la prepara: elige las ubicaciones y baraja los decks
// con el azar del servidor. Los endpoints del módulo son solo para los jugadores de una partida:
// consultarla (con el tablero) y rendirse (US #135 y #136).
public static class MatchesModule
{
    public static IServiceCollection AddMatchesModule(this IServiceCollection services)
    {
        services.AddScoped<IMatchRepository, EfMatchRepository>();
        services.AddScoped<StartMatchUseCase>();
        services.AddScoped<IGameRandom, ServerGameRandom>();
        services.AddScoped<IGameEngine, MatchEngine>();

        services.AddScoped<IMatchResultRepository, EfMatchResultRepository>();
        services.AddScoped<MatchViewReader>();
        services.AddScoped<GetMatchUseCase>();
        services.AddScoped<SurrenderMatchUseCase>();
        return services;
    }

    public static IEndpointRouteBuilder MapMatchesEndpoints(this IEndpointRouteBuilder app) =>
        app.MapPlayerMatchEndpoints();
}
