using PokeArena.Api.Modules.Matches.Application;
using PokeArena.Api.Modules.Matches.Infrastructure;
using PokeArena.GameEngine;

namespace PokeArena.Api.Modules.Matches;

// Registro del módulo Partida. No publica endpoints: la partida la crea el sistema (hoy, el
// emparejamiento) con StartMatchUseCase, nunca un cliente directamente (US #129).
public static class MatchesModule
{
    public static IServiceCollection AddMatchesModule(this IServiceCollection services)
    {
        services.AddScoped<IMatchRepository, EfMatchRepository>();
        services.AddScoped<StartMatchUseCase>();
        services.AddScoped<IGameEngine, InitialMatchGameEngine>();
        return services;
    }
}
