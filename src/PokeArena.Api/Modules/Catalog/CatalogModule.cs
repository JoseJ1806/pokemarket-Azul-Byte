using PokeArena.Api.Modules.Catalog.Application;
using PokeArena.Api.Modules.Catalog.Http;
using PokeArena.Api.Modules.Catalog.Infrastructure;
using Microsoft.Extensions.Caching.Distributed;

namespace PokeArena.Api.Modules.Catalog;

// Registro del módulo Catálogo de Cartas: une el puerto con su adaptador,
// registra los casos de uso y publica sus endpoints.
public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services)
    {
        services.AddScoped<ICardRepository, EfCardRepository>();
        services.AddScoped<ICatalogCache, DistributedCatalogCache>();
        // Interfaz pública de consulta: la usan otros módulos (hoy, Colección).
        services.AddScoped<ICardCatalogQuery, EfCardCatalogQuery>();
        services.AddScoped<CreateCardUseCase>();
        services.AddScoped<GetCardUseCase>();
        // Buscar carta (US 2.1.2): el puerto con su adaptador y el caso de uso.
        services.AddScoped<ICardSearchQuery, EfCardSearchQuery>();
        services.AddScoped<SearchCardsUseCase>();
        services.AddScoped<GetCatalogQueryHandler>();
        services.AddScoped<ICatalogService>(serviceProvider =>
            new CachedCatalogService(
                serviceProvider.GetRequiredService<GetCatalogQueryHandler>(),
                serviceProvider.GetRequiredService<ICatalogCache>(),
                serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<CatalogCacheOptions>>()));
        return services;
    }

    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapCreateCard();
        app.MapGetCard();
        app.MapSearchCards();
        app.MapExploreCatalog();
        return app;
    }
}
