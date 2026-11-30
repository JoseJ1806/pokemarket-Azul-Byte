using Microsoft.EntityFrameworkCore;
using PokeArena.Api.Data;
using PokeArena.Api.Modules.Matches.Application;
using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.Api.Modules.Matchmaking.Application;

namespace PokeArena.Api.Modules.Matchmaking.Infrastructure;

// ADAPTADORES HACIA OTROS MÓDULOS (módulo Emparejamiento, capa de infraestructura).
//
// Cada clase implementa un puerto de MatchmakingPorts.cs. Las lecturas usan el mismo
// PokeArenaDbContext que el resto de la API (un solo despliegue y una sola base, ADR-001), y
// la creación de la partida pasa por el caso de uso público del módulo Partida.

// Módulo Colección: el deck del jugador y cuántas de sus cartas siguen en su colección.
public sealed class CollectionSearchDeckLookup(PokeArenaDbContext db) : ISearchDeckLookup
{
    public async Task<SearchDeck?> FindAsync(Guid playerId, Guid deckId, CancellationToken cancellationToken)
    {
        // El filtro por PlayerId es lo que impide usar el deck de otro jugador.
        var deck = await db.Decks.AsNoTracking()
            .Include(item => item.Cards)
            .SingleOrDefaultAsync(item => item.Id == deckId && item.PlayerId == playerId, cancellationToken);
        if (deck is null)
            return null;

        var cardIds = deck.Cards.Select(card => card.CardId).ToList();
        var distinctIds = cardIds.Distinct().ToArray();
        var owned = await db.CardCopies.AsNoTracking()
            .Where(copy => copy.PlayerId == playerId && distinctIds.Contains(copy.CardId))
            .Select(copy => copy.CardId)
            .Distinct()
            .CountAsync(cancellationToken);

        return new SearchDeck(deck.Id, deck.Name, cardIds, owned);
    }
}

// Módulo Colección: saldo de cubos guardado en cube_balances.
public sealed class CollectionCubeBalanceLookup(PokeArenaDbContext db) : ICubeBalanceLookup
{
    public async Task<int> GetBalanceAsync(Guid playerId, CancellationToken cancellationToken) =>
        await db.CubeBalances.AsNoTracking()
            .Where(balance => balance.PlayerId == playerId)
            .Select(balance => (int?)balance.Balance)
            .SingleOrDefaultAsync(cancellationToken) ?? 0;
}

// Módulo Identidad: el Elo está en la cuenta del jugador (empieza en 0). Cuando exista el
// módulo Clasificación, solo cambia este adaptador.
public sealed class IdentityPlayerEloLookup(PokeArenaDbContext db) : IPlayerEloLookup
{
    public Task<int?> FindEloAsync(Guid playerId, CancellationToken cancellationToken) =>
        db.PlayerAccounts.AsNoTracking()
            .Where(account => account.Id == playerId)
            .Select(account => (int?)account.Elo)
            .SingleOrDefaultAsync(cancellationToken);
}

// Módulo Partida: una partida es activa mientras no esté terminada. Hoy una partida termina
// cuando uno de los jugadores se rinde (#135); desde ese momento los dos pueden buscar otra.
public sealed class MatchesActiveMatchLookup(PokeArenaDbContext db) : IActiveMatchLookup
{
    public const string FinishedStatus = MatchRules.FinishedStatus;

    public Task<Guid?> FindActiveMatchIdAsync(Guid playerId, CancellationToken cancellationToken) =>
        db.Matches.AsNoTracking()
            .Where(match => (match.ChallengerPlayerId == playerId || match.OpponentPlayerId == playerId)
                            && match.Status != FinishedStatus)
            .OrderByDescending(match => match.CreatedAt)
            .Select(match => (Guid?)match.Id)
            .FirstOrDefaultAsync(cancellationToken);
}

// Módulo Partida: crea la partida con su caso de uso público, StartMatchUseCase, pasándole el
// deck que indicó cada jugador. StartMatchUseCase vuelve a validar los decks (RN-14).
// Hoy un deck no se puede editar ni borrar y una carta no sale de la colección, así que un deck
// válido al buscar sigue válido al emparejar. Si un deck dejara de ser válido, la partida no se
// crea y los dos jugadores siguen en la búsqueda con el motivo.
//
// Llave de idempotencia: "matchmaking:" + PairingId. Si el emparejamiento se reintenta, se
// recupera la misma partida (con las mismas ubicaciones y el mismo orden de los decks) en lugar de
// crear otra.
//
// Ubicaciones, orden de los decks y mano inicial: los decide StartMatchUseCase con el motor de
// juego y el azar del servidor (US #129). Aquí solo se pasan los jugadores y sus decks. Si no hay
// 3 ubicaciones que cumplan las reglas, la partida no se crea y los dos jugadores vuelven a la
// búsqueda con un mensaje que explica la causa.
public sealed class MatchesPairedMatchStarter(PokeArenaDbContext db, StartMatchUseCase startMatch)
    : IPairedMatchStarter
{
    public async Task<PairedMatchOutcome> StartAsync(PairedMatchRequest request, CancellationToken cancellationToken)
    {
        var idempotencyKey = "matchmaking:" + request.PairingId.ToString("N");

        // ¿Un intento anterior ya creó la partida? Entonces es esa.
        var existingId = await db.Matches.AsNoTracking()
            .Where(match => match.IdempotencyKey == idempotencyKey)
            .Select(match => (Guid?)match.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (existingId is { } id)
            return PairedMatchOutcome.Started(id);

        var result = await startMatch.ExecuteAsync(
            new StartMatchCommand(
                idempotencyKey,
                request.ChallengerId,
                request.ChallengerDeckId,
                request.OpponentId,
                request.OpponentDeckId),
            cancellationToken);

        return result.Error is { } error
            ? PairedMatchOutcome.Failed($"Se encontró rival, pero la partida no se pudo crear: {error.Message} Sigues en la búsqueda.")
            : PairedMatchOutcome.Started(result.Match!.Id);
    }
}
