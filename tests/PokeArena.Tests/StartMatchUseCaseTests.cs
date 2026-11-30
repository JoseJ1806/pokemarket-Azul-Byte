using PokeArena.Api.Modules.Matches.Application;
using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.GameEngine;

namespace PokeArena.Tests;

// PRUEBAS UNITARIAS de Iniciar la partida (US #129, módulo Partida).
//
// La partida se crea con el deck de cada jugador. Un repositorio falso en memoria hace de base de
// datos: cada jugador tiene sus decks y las cartas que posee.
public sealed class StartMatchUseCaseTests
{
    private static readonly Guid Challenger = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Opponent = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ChallengerDeck = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ChallengerOtherDeck = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid OpponentDeck = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const int Location = 10;

    // Cartas 1 a 12 para el desafiante, 101 a 112 para el rival.
    private static readonly int[] ChallengerCards = Enumerable.Range(1, 12).ToArray();
    private static readonly int[] OpponentCards = Enumerable.Range(101, 12).ToArray();

    [Fact]
    public async Task StartMatch_CreatesTheMatchWithTheCardsOfEachDeck()
    {
        var repository = NewRepository();
        var useCase = new StartMatchUseCase(repository, new InitialMatchGameEngine());

        var result = await useCase.ExecuteAsync(Command("match-key-1"), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.False(result.IsReplay);
        Assert.NotNull(result.Match);
        Assert.Equal("Created", result.Match.Status);
        Assert.Equal(Challenger, result.Match.CurrentTurnPlayerId);
        Assert.Equal("[1,2,3,4,5,6,7,8,9,10,11,12]", result.Match.ChallengerDeckCardIds);
        Assert.Equal("[101,102,103,104,105,106,107,108,109,110,111,112]", result.Match.OpponentDeckCardIds);
        Assert.True(repository.Committed);
    }

    // Un deck de otro jugador se trata igual que uno inexistente (#125).
    [Fact]
    public async Task StartMatch_RejectsADeckThatBelongsToAnotherPlayer()
    {
        var repository = NewRepository();
        var useCase = new StartMatchUseCase(repository, new InitialMatchGameEngine());

        var result = await useCase.ExecuteAsync(
            Command("match-key-2", opponentDeck: ChallengerDeck),
            CancellationToken.None);

        Assert.Equal("deck-not-found", result.Error?.Code);
        Assert.Equal("opponentDeckId", result.Error?.Field);
        Assert.False(repository.Committed);
    }

    [Fact]
    public async Task StartMatch_RejectsAMissingDeck()
    {
        var repository = NewRepository();
        var useCase = new StartMatchUseCase(repository, new InitialMatchGameEngine());

        var result = await useCase.ExecuteAsync(
            Command("match-key-3", challengerDeck: Guid.Empty),
            CancellationToken.None);

        Assert.Equal("deck-required", result.Error?.Code);
        Assert.False(repository.Committed);
    }

    // RN-14: exactamente 12 cartas.
    [Fact]
    public async Task StartMatch_RejectsADeckWithoutTwelveCards()
    {
        var repository = NewRepository();
        repository.Decks[(Challenger, ChallengerDeck)] = ChallengerCards.Take(11).ToArray();
        var useCase = new StartMatchUseCase(repository, new InitialMatchGameEngine());

        var result = await useCase.ExecuteAsync(Command("match-key-4"), CancellationToken.None);

        Assert.Equal("invalid-deck", result.Error?.Code);
        Assert.Contains("tiene 11", result.Error?.Message);
        Assert.False(repository.Committed);
    }

    // RN-14: cartas que el jugador todavía posee.
    [Fact]
    public async Task StartMatch_RejectsADeckWithCardsNoLongerOwned()
    {
        var repository = NewRepository();
        repository.Owned[Opponent] = OpponentCards.Take(10).ToHashSet();
        var useCase = new StartMatchUseCase(repository, new InitialMatchGameEngine());

        var result = await useCase.ExecuteAsync(Command("match-key-5"), CancellationToken.None);

        Assert.Equal("invalid-deck", result.Error?.Code);
        Assert.Equal("opponentDeckId", result.Error?.Field);
        Assert.False(repository.Committed);
    }

    [Fact]
    public async Task RepeatedIdempotencyKey_ReturnsTheSameMatch()
    {
        var repository = NewRepository();
        var useCase = new StartMatchUseCase(repository, new InitialMatchGameEngine());
        var command = Command("match-key-6");

        var first = await useCase.ExecuteAsync(command, CancellationToken.None);
        var replay = await useCase.ExecuteAsync(command, CancellationToken.None);

        Assert.False(first.IsReplay);
        Assert.True(replay.IsReplay);
        Assert.Equal(first.Match?.Id, replay.Match?.Id);
    }

    [Fact]
    public async Task RepeatedIdempotencyKey_WithAnotherDeck_IsRejected()
    {
        var repository = NewRepository();
        var useCase = new StartMatchUseCase(repository, new InitialMatchGameEngine());

        await useCase.ExecuteAsync(Command("match-key-7"), CancellationToken.None);
        var conflict = await useCase.ExecuteAsync(
            Command("match-key-7", challengerDeck: ChallengerOtherDeck),
            CancellationToken.None);

        Assert.Equal("idempotency-key-conflict", conflict.Error?.Code);
    }

    [Fact]
    public async Task EngineFailure_ReturnsUnavailableAndDoesNotCommit()
    {
        var repository = NewRepository();
        var useCase = new StartMatchUseCase(repository, new FailingGameEngine());

        var result = await useCase.ExecuteAsync(Command("match-key-8"), CancellationToken.None);

        Assert.Equal("game-engine-unavailable", result.Error?.Code);
        Assert.False(repository.Committed);
    }

    private static StartMatchCommand Command(
        string key,
        Guid? challengerDeck = null,
        Guid? opponentDeck = null) =>
        new(key, Challenger, challengerDeck ?? ChallengerDeck, Opponent, opponentDeck ?? OpponentDeck, Location);

    // Cada jugador con su deck principal y las cartas que posee. El desafiante tiene además un
    // segundo deck con las cartas en otro orden y una distinta.
    private static FakeMatchRepository NewRepository()
    {
        var repository = new FakeMatchRepository();
        repository.Decks[(Challenger, ChallengerDeck)] = ChallengerCards;
        repository.Decks[(Challenger, ChallengerOtherDeck)] = ChallengerCards.Skip(1).Append(13).ToArray();
        repository.Decks[(Opponent, OpponentDeck)] = OpponentCards;
        repository.Owned[Challenger] = ChallengerCards.Append(13).ToHashSet();
        repository.Owned[Opponent] = OpponentCards.ToHashSet();
        return repository;
    }

    private sealed class FailingGameEngine : IGameEngine
    {
        public Task<MatchSnapshot> StartAsync(
            StartMatchRequest request,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Motor simulado.");
    }

    private sealed class FakeMatchRepository : IMatchRepository
    {
        private readonly Dictionary<string, Match> matches = new();
        public Dictionary<(Guid Player, Guid Deck), IReadOnlyList<int>> Decks { get; } = new();
        public Dictionary<Guid, HashSet<int>> Owned { get; } = new();
        public bool Committed { get; private set; }

        public Task<Match?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(matches.GetValueOrDefault(idempotencyKey));

        public Task<bool> PlayerExistsAsync(Guid playerId, CancellationToken cancellationToken) =>
            Task.FromResult(playerId == Challenger || playerId == Opponent);

        public Task<bool> LocationIsAvailableAsync(int locationId, CancellationToken cancellationToken) =>
            Task.FromResult(locationId == Location);

        public Task<IReadOnlyList<int>?> FindDeckCardIdsAsync(
            Guid playerId,
            Guid deckId,
            CancellationToken cancellationToken) =>
            Task.FromResult(
                Decks.TryGetValue((playerId, deckId), out var cards)
                    ? (IReadOnlyList<int>?)cards.Order().ToList()
                    : null);

        public Task<IReadOnlyList<int>> GetOwnedCardIdsAsync(
            Guid playerId,
            IReadOnlyList<int> cardIds,
            CancellationToken cancellationToken)
        {
            var owned = Owned.GetValueOrDefault(playerId) ?? [];
            return Task.FromResult<IReadOnlyList<int>>(cardIds.Distinct().Where(owned.Contains).ToArray());
        }

        public Task<IMatchCreationScope> BeginCreationAsync(
            string idempotencyKey,
            CancellationToken cancellationToken) =>
            Task.FromResult<IMatchCreationScope>(new FakeScope(this, idempotencyKey));

        private sealed class FakeScope(FakeMatchRepository owner, string idempotencyKey) : IMatchCreationScope
        {
            public Task<Match?> FindExistingAsync(CancellationToken cancellationToken) =>
                Task.FromResult(owner.matches.GetValueOrDefault(idempotencyKey));

            public Task CommitAsync(Match match, CancellationToken cancellationToken)
            {
                owner.matches[idempotencyKey] = match;
                owner.Committed = true;
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
