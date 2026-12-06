using PokeArena.Api.Models;
using PokeArena.Api.Modules.Catalog.Application;
using PokeArena.Api.Shared;
using Xunit;

namespace PokeArena.Tests;

// PRUEBAS UNITARIAS DE BUSCAR CARTA (US 2.1.2).
// Usan un doble del puerto ICardSearchQuery: no necesitan base de datos. Cubren las
// validaciones, el formato de error, el cursor y que el total se cuente una sola vez.
public class SearchCardsUseCaseTests
{
    [Fact]
    public async Task RejectsMinCostGreaterThanMaxCost_NamingTheCriterion()
    {
        var search = new FakeSearch();

        var result = await UseCase(search).ExecuteAsync(Query(minCost: 5, maxCost: 2), CancellationToken.None);

        Assert.Equal("invalid-range", result.Error!.Code);
        Assert.Equal("minCost", result.Error.Field);
        // Se rechaza antes de tocar la base de datos.
        Assert.Equal(0, search.CountCalls);
    }

    [Theory]
    [InlineData("cost", 11)]
    [InlineData("cost", -1)]
    [InlineData("power", 21)]
    [InlineData("power", -21)]
    public async Task RejectsValuesOutsideTheAllowedRange(string field, int value)
    {
        var query = field == "cost" ? Query(cost: value) : Query(power: value);

        var result = await UseCase(new FakeSearch()).ExecuteAsync(query, CancellationToken.None);

        Assert.Equal(field, result.Error!.Field);
        Assert.Equal(DomainErrorKind.Validation, result.Error.Kind);
    }

    [Theory]
    [InlineData("Dragon", "type")]
    [InlineData("Mitica", "rarity")]
    public async Task RejectsUnknownTypeOrRarity(string value, string field)
    {
        var query = field == "type" ? Query(type: value) : Query(rarity: value);

        var result = await UseCase(new FakeSearch()).ExecuteAsync(query, CancellationToken.None);

        Assert.Equal(field, result.Error!.Field);
    }

    [Fact]
    public async Task AcceptsTypeWithoutAccents()
    {
        var result = await UseCase(new FakeSearch()).ExecuteAsync(Query(type: "electrico"), CancellationToken.None);

        Assert.Null(result.Error);
    }

    [Fact]
    public async Task RejectsPageGreaterThanOneAndPageWithCursor()
    {
        var pageResult = await UseCase(new FakeSearch()).ExecuteAsync(Query(page: 2), CancellationToken.None);
        Assert.Equal("page", pageResult.Error!.Field);

        var both = await UseCase(new FakeSearch()).ExecuteAsync(Query(page: 1, cursor: "abc"), CancellationToken.None);
        Assert.Equal("page", both.Error!.Field);
    }

    [Fact]
    public async Task RejectsPageSizeOutOfRange()
    {
        var result = await UseCase(new FakeSearch()).ExecuteAsync(Query(pageSize: 101), CancellationToken.None);

        Assert.Equal("pageSize", result.Error!.Field);
    }

    [Fact]
    public async Task RejectsGarbageCursor()
    {
        var result = await UseCase(new FakeSearch()).ExecuteAsync(Query(cursor: "no-es-un-cursor"), CancellationToken.None);

        Assert.Equal("invalid-cursor", result.Error!.Code);
    }

    [Fact]
    public async Task RejectsCursorUsedWithDifferentCriteria()
    {
        var search = new FakeSearch(cardCount: 5);
        var first = await UseCase(search).ExecuteAsync(Query(pageSize: 2), CancellationToken.None);

        // Mismo cursor pero con un filtro distinto: no corresponde a la búsqueda original.
        var result = await UseCase(search).ExecuteAsync(Query(pageSize: 2, cost: 3, cursor: first.NextCursor), CancellationToken.None);

        Assert.Equal("invalid-cursor", result.Error!.Code);
    }

    [Fact]
    public async Task EmptyResultIsAnEmptyListNotAnError()
    {
        var result = await UseCase(new FakeSearch(cardCount: 0)).ExecuteAsync(Query(), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal(0, result.Total);
        Assert.Empty(result.Items);
        Assert.Null(result.NextCursor);
    }

    [Fact]
    public async Task WalksAllCardsWithoutRepeatsAndCountsOnlyOnce()
    {
        var search = new FakeSearch(cardCount: 5);
        var ids = new List<int>();
        string? cursor = null;

        do
        {
            var page = await UseCase(search).ExecuteAsync(Query(pageSize: 2, cursor: cursor), CancellationToken.None);
            Assert.Null(page.Error);
            Assert.Equal(5, page.Total);
            ids.AddRange(page.Items.Select(card => card.Id));
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, ids);
        // El COUNT se hizo en la primera página; las otras dos reutilizaron el total del cursor.
        Assert.Equal(1, search.CountCalls);
    }

    [Fact]
    public async Task CardsCreatedAfterTheFirstPageStayOutOfTheTraversal()
    {
        var search = new FakeSearch(cardCount: 4);
        var first = await UseCase(search).ExecuteAsync(Query(pageSize: 2), CancellationToken.None);

        // Otro administrador crea una carta mientras este recorre los resultados.
        search.Add(99);
        var second = await UseCase(search).ExecuteAsync(Query(pageSize: 2, cursor: first.NextCursor), CancellationToken.None);

        Assert.DoesNotContain(second.Items, card => card.Id == 99);
        Assert.Null(second.NextCursor);
    }

    private static SearchCardsUseCase UseCase(FakeSearch search) => new(search);

    private static SearchCardsQuery Query(
        int? cost = null, int? minCost = null, int? maxCost = null,
        int? power = null, string? type = null, string? rarity = null,
        int? page = null, int? pageSize = null, string? cursor = null) =>
        new(null, null, cost, minCost, maxCost, power, null, null, type, rarity, null, null, null, page, pageSize, cursor);

    // Doble del puerto: guarda ids en memoria y aplica el snapshot y el "después de" como la base real.
    private sealed class FakeSearch : ICardSearchQuery
    {
        private readonly List<int> ids;

        public FakeSearch(int cardCount = 3) => ids = Enumerable.Range(1, cardCount).ToList();

        public int CountCalls { get; private set; }

        public void Add(int id) => ids.Add(id);

        public Task<int> GetLatestIdAsync(CancellationToken cancellationToken) =>
            Task.FromResult(ids.Count == 0 ? 0 : ids.Max());

        public Task<int> CountAsync(CardSearchCriteria criteria, int snapshotId, CancellationToken cancellationToken)
        {
            CountCalls++;
            return Task.FromResult(ids.Count(id => id <= snapshotId));
        }

        public Task<IReadOnlyList<Card>> FindPageAsync(
            CardSearchCriteria criteria, int snapshotId, int afterId, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Card>>(ids
                .Where(id => id <= snapshotId && id > afterId)
                .OrderBy(id => id)
                .Take(take)
                .Select(id => new Card { Id = id, Code = $"C-{id}", Name = $"Carta {id}" })
                .ToList());
    }
}
