using Microsoft.Extensions.Logging.Abstractions;
using PokeArena.Api.Modules.Collection.Application;
using PokeArena.Api.Modules.Matches.Application;
using PokeArena.Api.Modules.Matches.Domain;

namespace PokeArena.Tests;

// PRUEBAS UNITARIAS de RENDIRSE (SurrenderMatchUseCase, US #135 y #136).
//
// Un repositorio falso en memoria hace de base de datos: la partida, las cartas del catálogo
// por rareza y las cartas que ya tiene cada jugador. El azar es una lista fija de números.
public sealed class SurrenderMatchUseCaseTests
{
    private static readonly Guid Challenger = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Opponent = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid Outsider = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public async Task TheWinnerReceivesTheDrawnCard_WhenHeDoesNotOwnIt()
    {
        var repository = NewRepository();
        repository.CardsByRarity["Rara"] = [70, 71, 72];
        var useCase = NewUseCase(repository, 90, 1); // 90 = Rara; posición 1 = carta 71

        var result = await useCase.ExecuteAsync(Challenger.ToString(), repository.Match.Id, CancellationToken.None);

        Assert.Null(result.Error);
        Assert.False(result.IsReplay);
        Assert.Equal(MatchOutcome.Lost, result.Match!.Outcome);
        Assert.Equal(-MatchRules.InitialStake, result.Match.StakeCubes);
        Assert.Equal(71, repository.Match.RewardCardId);
        Assert.Equal(0, repository.Match.RewardCubes);
        Assert.Equal(1, repository.Commits);
    }

    [Fact]
    public async Task TheWinnerReceivesTwentyCubes_WhenHeAlreadyOwnsTheDrawnCard()
    {
        var repository = NewRepository();
        repository.CardsByRarity["Común"] = [1, 2, 3];
        repository.Owned.Add((Opponent, 2));
        var useCase = NewUseCase(repository, 0, 1); // Común, carta 2

        await useCase.ExecuteAsync(Challenger.ToString(), repository.Match.Id, CancellationToken.None);

        Assert.Null(repository.Match.RewardCardId);
        Assert.Equal(MatchRewardRules.CubesInsteadOfCard, repository.Match.RewardCubes);
    }

    [Fact]
    public async Task TheWinnerReceivesTwentyCubes_WhenThereAreNoCardsOfTheDrawnRarity()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository, 98); // Legendaria, sin cartas

        await useCase.ExecuteAsync(Opponent.ToString(), repository.Match.Id, CancellationToken.None);

        Assert.Equal(Challenger, repository.Match.WinnerPlayerId);
        Assert.Equal(MatchRewardRules.CubesInsteadOfCard, repository.Match.RewardCubes);
    }

    // Doble clic o reintento: el mismo resultado, sin volver a aplicar nada.
    [Fact]
    public async Task SurrenderingAgain_ReturnsTheSameResult_WithoutCommittingTwice()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository, 98);

        await useCase.ExecuteAsync(Challenger.ToString(), repository.Match.Id, CancellationToken.None);
        var again = await useCase.ExecuteAsync(Challenger.ToString(), repository.Match.Id, CancellationToken.None);

        Assert.True(again.IsReplay);
        Assert.Equal(MatchOutcome.Lost, again.Match!.Outcome);
        Assert.Equal(1, repository.Commits);
    }

    // El primero que se rinde pierde; el rival ya no puede rendirse.
    [Fact]
    public async Task TheRival_CannotSurrenderAfterTheMatchEnded()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository, 98);

        await useCase.ExecuteAsync(Challenger.ToString(), repository.Match.Id, CancellationToken.None);
        var late = await useCase.ExecuteAsync(Opponent.ToString(), repository.Match.Id, CancellationToken.None);

        Assert.Equal("match-already-finished", late.Error?.Code);
        Assert.Contains("ganaste", late.Error?.Message);
        Assert.Equal(Opponent, repository.Match.WinnerPlayerId);
        Assert.Equal(1, repository.Commits);
    }

    [Fact]
    public async Task APlayerWhoIsNotInTheMatch_GetsNotFound()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository);

        var result = await useCase.ExecuteAsync(Outsider.ToString(), repository.Match.Id, CancellationToken.None);

        Assert.Equal("match-not-found", result.Error?.Code);
        Assert.False(repository.Match.IsFinished);
        Assert.Equal(0, repository.Commits);
    }

    [Fact]
    public async Task ASessionWithoutAPlayer_IsRejected()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository);

        var result = await useCase.ExecuteAsync("no-es-un-guid", repository.Match.Id, CancellationToken.None);

        Assert.Equal("player-not-found", result.Error?.Code);
    }

    private static SurrenderMatchUseCase NewUseCase(FakeRepository repository, params int[] randomNumbers) =>
        new(
            repository,
            new FixedRandom(randomNumbers),
            TimeProvider.System,
            new MatchViewReader(repository, new MatchBoardSource(repository, new NoBoardCache()), TimeProvider.System),
            NullLogger<SurrenderMatchUseCase>.Instance);

    private static FakeRepository NewRepository() => new(MatchRewardRulesTests.NewMatch());

    // Una caché que nunca tiene nada: el tablero se arma siempre desde el repositorio falso.
    private sealed class NoBoardCache : IMatchBoardCache
    {
        public Task<MatchBoardData?> GetAsync(Guid matchId, CancellationToken cancellationToken) =>
            Task.FromResult<MatchBoardData?>(null);

        public Task SetAsync(MatchBoardData board, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FixedRandom(params int[] numbers) : IRandomSource
    {
        private readonly Queue<int> queue = new(numbers);

        public int Next(int maxExclusive) => queue.Dequeue();
    }

    private sealed class FakeRepository(Match match) : IMatchResultRepository
    {
        public Match Match { get; } = match;
        public Dictionary<string, IReadOnlyList<int>> CardsByRarity { get; } = new();
        public HashSet<(Guid Player, int Card)> Owned { get; } = [];
        public int Commits { get; private set; }

        public Task<MatchProgress?> FindProgressAsync(Guid matchId, CancellationToken cancellationToken) =>
            Task.FromResult(matchId == Match.Id ? Match.Progress() : null);

        public Task<MatchBoardData?> FindBoardDataAsync(Guid matchId, CancellationToken cancellationToken)
        {
            if (matchId != Match.Id)
                return Task.FromResult<MatchBoardData?>(null);

            var setup = Match.ReadSetup();
            var cards = setup.ChallengerDeckOrder.Concat(setup.OpponentDeckOrder)
                .Select(cardId => new MatchCardView(cardId, $"C-{cardId}", $"Carta {cardId}", 1, 1, "Agua", "Común", null, null, null))
                .ToList();
            return Task.FromResult<MatchBoardData?>(new MatchBoardData(
                Match.Id, Match.ReadLocations(), setup.ChallengerDeckOrder, setup.OpponentDeckOrder, cards));
        }

        public Task<RewardCardSummary?> FindCardAsync(int cardId, CancellationToken cancellationToken) =>
            Task.FromResult<RewardCardSummary?>(new RewardCardSummary(cardId, $"Carta {cardId}", "Rara", null));


        public Task<IMatchFinishScope> BeginFinishAsync(Guid matchId, CancellationToken cancellationToken) =>
            Task.FromResult<IMatchFinishScope>(new Scope(this, matchId == Match.Id ? Match : null));

        private sealed class Scope(FakeRepository owner, Match? match) : IMatchFinishScope
        {
            public Match? Match { get; } = match;

            public Task<IReadOnlyList<int>> GetAvailableCardIdsAsync(string rarity, CancellationToken cancellationToken) =>
                Task.FromResult(owner.CardsByRarity.GetValueOrDefault(rarity) ?? []);

            public Task<bool> PlayerOwnsCardAsync(Guid playerId, int cardId, CancellationToken cancellationToken) =>
                Task.FromResult(owner.Owned.Contains((playerId, cardId)));

            public Task CommitAsync(CancellationToken cancellationToken)
            {
                owner.Commits++;
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
