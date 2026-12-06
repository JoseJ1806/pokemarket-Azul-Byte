using PokeArena.Api.Models;

namespace PokeArena.Api.Modules.Catalog.Application;

// PUERTO DE SALIDA DE LA BÚSQUEDA DE CARTAS.
// El caso de uso decide QUÉ buscar; el adaptador (EfCardSearchQuery) sabe CÓMO hacerlo en
// PostgreSQL. Así el caso de uso se prueba con un doble, sin base de datos.
public interface ICardSearchQuery
{
    // Mayor id de carta existente hoy (0 si el catálogo está vacío). Fija el snapshot.
    Task<int> GetLatestIdAsync(CancellationToken cancellationToken);

    // Cuántas cartas con id <= snapshotId cumplen todos los criterios.
    Task<int> CountAsync(CardSearchCriteria criteria, int snapshotId, CancellationToken cancellationToken);

    // Hasta "take" cartas que cumplen los criterios, con id <= snapshotId y id > afterId,
    // ordenadas por id ascendente. Un orden estable permite recorrer sin repetir ni omitir.
    Task<IReadOnlyList<Card>> FindPageAsync(
        CardSearchCriteria criteria,
        int snapshotId,
        int afterId,
        int take,
        CancellationToken cancellationToken);
}
