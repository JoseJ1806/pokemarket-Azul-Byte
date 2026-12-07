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
// consultarla (con el tablero) y rendirse (US #135 y #136). La consulta usa la caché de la partida
// (ADR-010).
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

        // Caché de los datos fijos de la partida (ADR-010). Singleton: no guarda nada de la partida
        // en memoria, solo usa IDistributedCache (Redis) y recuerda si debe pausarse tras una falla.
        services.AddOptions<MatchBoardCacheOptions>().BindConfiguration(MatchBoardCacheOptions.SectionName);
        services.AddSingleton<IMatchBoardCache, DistributedMatchBoardCache>();
        services.AddScoped<MatchBoardSource>();
        services.AddScoped<GetMatchUseCase>();
        services.AddScoped<SurrenderMatchUseCase>();
        return services;
    }

    public static IEndpointRouteBuilder MapMatchesEndpoints(this IEndpointRouteBuilder app) =>
        app.MapPlayerMatchEndpoints();
}
