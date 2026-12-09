using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PokeArena.Api.Data;
using PokeArena.Api.Modules.Catalog.Application;
using PokeArena.Api.Modules.Collection.Domain;
using PokeArena.Api.Modules.Matches.Application;
using PokeArena.Api.Modules.Matches.Domain;

namespace PokeArena.Api.Modules.Matches.Infrastructure;

// ADAPTADOR DE SALIDA: TERMINAR LA PARTIDA EN POSTGRESQL (US #135 y #136, módulo Partida).
//
// Terminar una partida cambia datos de tres módulos: la partida (Partida), el Elo y las
// estadísticas (Identidad) y los cubos y la carta (Colección). La US #136 exige que cambien
// juntos o no cambien, así que todo va en UNA transacción sobre el mismo PokeArenaDbContext
// (un solo despliegue y una sola base, ADR-001). Para escribir en Colección se usan sus
// fábricas (CubeMovement.CreateForMatch, CardCopy.CreateReward) y la misma sentencia de saldo
// que EfCollectionRepository, para que el saldo siga coincidiendo con el historial.
//
// Exactamente una vez, con dos barreras:
// 1. La fila de la partida se BLOQUEA (SELECT ... FOR UPDATE) y se vuelve a comprobar que siga
//    en curso. Si los dos jugadores se rinden al mismo tiempo, el segundo espera y luego ve la
//    partida terminada.
// 2. El índice único de cube_movements sobre (MatchId, PlayerId, Reason): si algún camino se
//    saltara el bloqueo, la base rechazaría aplicar dos veces la apuesta de la misma partida.
public sealed class EfMatchResultRepository(
    PokeArenaDbContext db,
    ICatalogCache catalogCache) : IMatchResultRepository
{
    // Solo las columnas que cambian (estado y resultado), sin las columnas jsonb de la preparación:
    // es la lectura que se hace en cada consulta de la partida (ADR-010).
    public Task<MatchProgress?> FindProgressAsync(Guid matchId, CancellationToken cancellationToken) =>
        db.Matches.AsNoTracking()
            .Where(match => match.Id == matchId)
            .Select(match => new MatchProgress(
                match.Id,
                match.ChallengerPlayerId,
                match.OpponentPlayerId,
                match.Status,
                match.Stake,
                match.StartsAt,
                match.FinishedAt,
                match.FinishReason,
                match.WinnerPlayerId,
                match.LoserPlayerId,
                match.RewardCardId,
                match.RewardCubes))
            .SingleOrDefaultAsync(cancellationToken);

    // Los datos fijos del tablero, cuando la caché no los tiene: la fila de la partida y UNA
    // consulta con las cartas de los dos decks.
    public async Task<MatchBoardData?> FindBoardDataAsync(Guid matchId, CancellationToken cancellationToken)
    {
        var match = await db.Matches.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == matchId, cancellationToken);
        if (match is null)
            return null;

        var setup = match.ReadSetup();
        var cardIds = setup.ChallengerDeckOrder.Concat(setup.OpponentDeckOrder).Distinct().ToList();
        var cards = await FindCardsAsync(cardIds, cancellationToken);

        return new MatchBoardData(
            match.Id,
            match.ReadLocations(),
            setup.ChallengerDeckOrder,
            setup.OpponentDeckOrder,
            cards.Values.OrderBy(card => card.CardId).ToList());
    }

    public Task<RewardCardSummary?> FindCardAsync(int cardId, CancellationToken cancellationToken) =>
        db.Cards.AsNoTracking()
            .Where(card => card.Id == cardId)
            .Select(card => new RewardCardSummary(card.Id, card.Name, card.Rarity, card.ThumbnailUrl))
            .SingleOrDefaultAsync(cancellationToken);

    // Una sola consulta para varias cartas del catálogo, por id.
    private async Task<IReadOnlyDictionary<int, MatchCardView>> FindCardsAsync(
        IReadOnlyCollection<int> cardIds,
        CancellationToken cancellationToken)
    {
        if (cardIds.Count == 0)
            return new Dictionary<int, MatchCardView>();

        var ids = cardIds.Distinct().ToArray();
        return await db.Cards.AsNoTracking()
            .Where(card => ids.Contains(card.Id))
            .Select(card => new MatchCardView(
                card.Id,
                card.Code,
                card.Name,
                card.Cost,
                card.Power,
                card.Type,
                card.Rarity,
                card.ThumbnailUrl,
                card.AbilityTrigger,
                card.AbilityEffect))
            .ToDictionaryAsync(card => card.CardId, cancellationToken);
    }

    public async Task<IMatchFinishScope> BeginFinishAsync(Guid matchId, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var locked = await db.Matches
                .FromSqlInterpolated($@"SELECT * FROM matches WHERE ""Id"" = {matchId} FOR UPDATE")
                .ToListAsync(cancellationToken);
            return new FinishScope(db, transaction, catalogCache, locked.SingleOrDefault());
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private sealed class FinishScope(
        PokeArenaDbContext db,
        IDbContextTransaction transaction,
        ICatalogCache catalogCache,
        Match? match) : IMatchFinishScope
    {
        public Match? Match { get; } = match;

        public async Task<IReadOnlyList<int>> GetAvailableCardIdsAsync(string rarity, CancellationToken cancellationToken) =>
            await db.Cards.AsNoTracking()
                .Where(card => card.IsAvailable && card.Rarity == rarity)
                .OrderBy(card => card.Id)
                .Select(card => card.Id)
                .ToListAsync(cancellationToken);

        public Task<bool> PlayerOwnsCardAsync(Guid playerId, int cardId, CancellationToken cancellationToken) =>
            db.CardCopies.AsNoTracking()
                .AnyAsync(copy => copy.PlayerId == playerId && copy.CardId == cardId, cancellationToken);

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            var finished = Match ?? throw new InvalidOperationException("No hay partida que terminar.");
            if (!finished.IsFinished)
                throw new InvalidOperationException("La partida todavía no terminó.");

            var now = finished.FinishedAt ?? DateTimeOffset.UtcNow;
            var settlements = finished.Settlements();

            // Movimientos de cubos y carta de recompensa (Colección).
            foreach (var settlement in settlements)
            {
                if (settlement.StakeCubes != 0)
                    db.CubeMovements.Add(CubeMovement.CreateForMatch(
                        settlement.PlayerId,
                        settlement.StakeCubes,
                        settlement.StakeCubes > 0 ? CubeMovementReason.MatchStakeWon : CubeMovementReason.MatchStakeLost,
                        finished.Id,
                        now));

                if (settlement.RewardCubes != 0)
                    db.CubeMovements.Add(CubeMovement.CreateForMatch(
                        settlement.PlayerId,
                        settlement.RewardCubes,
                        CubeMovementReason.MatchRewardCubes,
                        finished.Id,
                        now));

                if (settlement.RewardCardId is { } cardId)
                    db.CardCopies.Add(CardCopy.CreateReward(settlement.PlayerId, cardId, now));
            }

            // UPDATE de la partida (está siendo seguida por EF desde el bloqueo) e INSERT de los
            // movimientos y la carta.
            await db.SaveChangesAsync(cancellationToken);

            foreach (var settlement in settlements)
            {
                // SALDO: se suma en una sola sentencia atómica, en la misma transacción que los
                // movimientos. La restricción de la base (saldo >= 0) rechaza cualquier resultado
                // negativo y deshace todo.
                //
                // No se usa el UPSERT de EfCollectionRepository: PostgreSQL revisa la restricción
                // sobre la fila propuesta del INSERT ANTES de ver el conflicto, así que restar
                // la apuesta con un UPSERT siempre fallaría (-4 < 0). Todo jugador que llega a una
                // partida ya tiene su fila de saldo (la crea la entrega inicial); el INSERT solo
                // cubre una fila faltante con un monto positivo.
                var cubes = settlement.StakeCubes + settlement.RewardCubes;
                if (cubes != 0)
                {
                    var updated = await db.Database.ExecuteSqlRawAsync(
                        "UPDATE cube_balances SET \"Balance\" = \"Balance\" + {1}, \"UpdatedAt\" = {2} " +
                        "WHERE \"PlayerId\" = {0}",
                        new object[] { settlement.PlayerId, cubes, now },
                        cancellationToken);
                    if (updated == 0)
                        await db.Database.ExecuteSqlRawAsync(
                            "INSERT INTO cube_balances (\"PlayerId\", \"Balance\", \"UpdatedAt\") VALUES ({0}, {1}, {2})",
                            new object[] { settlement.PlayerId, cubes, now },
                            cancellationToken);
                }

                // ELO Y ESTADÍSTICAS (Identidad), sumando en la misma sentencia.
                await db.Database.ExecuteSqlRawAsync(
                    "UPDATE player_accounts SET " +
                    "\"Elo\" = \"Elo\" + {0}, " +
                    "\"Wins\" = \"Wins\" + {1}, " +
                    "\"Losses\" = \"Losses\" + {2}, " +
                    "\"Draws\" = \"Draws\" + {3} " +
                    "WHERE \"Id\" = {4}",
                    new object[]
                    {
                        settlement.EloChange,
                        settlement.Outcome == MatchOutcome.Won ? 1 : 0,
                        settlement.Outcome == MatchOutcome.Lost ? 1 : 0,
                        settlement.Outcome == MatchOutcome.Draw ? 1 : 0,
                        settlement.PlayerId,
                    },
                    cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            // La carta nueva cambia la colección que ve el ganador en el catálogo.
            foreach (var settlement in settlements.Where(item => item.RewardCardId is not null))
                await catalogCache.InvalidatePlayerAsync(settlement.PlayerId, cancellationToken);
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
