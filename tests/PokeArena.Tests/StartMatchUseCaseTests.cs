using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PokeArena.Api.Modules.Matches.Application;
using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.GameEngine;

namespace PokeArena.Tests;

// PRUEBAS UNITARIAS de Iniciar la partida (US #129, módulo Partida).
//
// La partida se crea con el deck de cada jugador y la prepara el motor de juego: 3 ubicaciones al
// azar y los decks barajados. Un repositorio falso en memoria hace de base de datos: cada jugador
// tiene sus decks y las cartas que posee, y hay un catálogo de ubicaciones.
public sealed class StartMatchUseCaseTests
{
    private static readonly Guid Challenger = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Opponent = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ChallengerDeck = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ChallengerOtherDeck = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid OpponentDeck = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 20, 0, 0, TimeSpan.Zero);

    // Cartas 1 a 12 para el desafiante, 101 a 112 para el rival.
    private static readonly int[] ChallengerCards = Enumerable.Range(1, 12).ToArray();
    private static readonly int[] OpponentCards = Enumerable.Range(101, 12).ToArray();

    // ÉXITO: 3 ubicaciones distintas con al menos 2 que permiten jugar, los decks barajados (con
    // las mismas cartas), la apuesta de 4 y el turno 1 a los 5 segundos de crearla.
    [Fact]
    public async Task StartMatch_PreparesThreeLocations_ShuffledDecks_TheStakeAndTheCountdown()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository, new SystemGameRandom());

        var result = await useCase.ExecuteAsync(Command("match-key-1"), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.False(result.IsReplay);
        var match = Assert.IsType<Match>(result.Match);
        Assert.Equal(MatchRules.CreatedStatus, match.Status);
        Assert.Equal(MatchRules.InitialStake, match.Stake);
        Assert.Equal(Now, match.CreatedAt);
        Assert.Equal(Now.AddSeconds(5), match.StartsAt);

        var locations = match.ReadLocations();
        Assert.Equal(3, locations.Count);
        Assert.Equal(3, locations.Select(location => location.LocationId).Distinct().Count());
        Assert.True(locations.Count(location => location.ToEngine().AllowsPlayingCards) >= 2);

        var setup = match.ReadSetup();
        Assert.Equal(ChallengerCards, setup.ChallengerDeckOrder.Order());
        Assert.Equal(OpponentCards, setup.OpponentDeckOrder.Order());
        Assert.Equal("[1,2,3,4,5,6,7,8,9,10,11,12]", match.ChallengerDeckCardIds);
        Assert.True(repository.Committed);
    }

    // ÉXITO: todo el azar sale del generador del servidor. Con el azar en 0, las ubicaciones son
    // las primeras del catálogo que cumplen las reglas y cada mano son las 3 primeras cartas.
    [Fact]
    public async Task StartMatch_UsesOnlyTheServerRandom()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository, new QueueGameRandom());

        var result = await useCase.ExecuteAsync(Command("match-key-2"), CancellationToken.None);

        var match = result.Match!;
        Assert.Equal([10, 11, 12], match.ReadLocations().Select(location => location.LocationId));
        var initial = TurnRules.StateAt(match.ReadSetup(), 0);
        Assert.Equal([1, 2, 3], initial.Challenger.Hand);
        Assert.Equal([101, 102, 103], initial.Opponent.Hand);
    }

    // ÉXITO: la copia de cada ubicación guarda su configuración, para que la repetición no dependa
    // de cambios posteriores del catálogo.
    [Fact]
    public async Task StartMatch_CopiesTheConfigurationOfEachChosenLocation()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository, new QueueGameRandom());

        var match = (await useCase.ExecuteAsync(Command("match-key-3"), CancellationToken.None)).Match!;

        Assert.Equal(repository.Locations.Take(3), match.ReadLocations(), new SnapshotComparer());
    }

    // ERROR: con menos de 3 ubicaciones disponibles, la partida no se crea y se dice por qué.
    [Fact]
    public async Task StartMatch_WithoutThreeLocations_IsNotCreated()
    {
        var repository = NewRepository();
        repository.Locations.RemoveRange(2, repository.Locations.Count - 2);
        var useCase = NewUseCase(repository, new SystemGameRandom());

        var result = await useCase.ExecuteAsync(Command("match-key-4"), CancellationToken.None);

        Assert.Equal("not-enough-locations", result.Error?.Code);
        Assert.Contains("tiene 2", result.Error?.Message);
        Assert.Null(result.Match);
        Assert.False(repository.Committed);
    }

    // ERROR: con menos de 2 ubicaciones que permitan jugar cartas, la partida no se crea.
    [Fact]
    public async Task StartMatch_WithoutTwoPlayableLocations_IsNotCreated()
    {
        var repository = NewRepository();
        repository.Locations.Clear();
        repository.Locations.AddRange(
        [
            TestLocations.Playable(10),
            TestLocations.WithoutRoom(20),
            TestLocations.Restricted(21),
            TestLocations.WithoutRoom(22),
        ]);
        var useCase = NewUseCase(repository, new SystemGameRandom());

        var result = await useCase.ExecuteAsync(Command("match-key-5"), CancellationToken.None);

        Assert.Equal("not-enough-playable-locations", result.Error?.Code);
        Assert.Contains("permitan jugar cartas", result.Error?.Message);
        Assert.False(repository.Committed);
    }

    // Un deck de otro jugador se trata igual que uno inexistente (#125).
    [Fact]
    public async Task StartMatch_RejectsADeckThatBelongsToAnotherPlayer()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository, new SystemGameRandom());

        var result = await useCase.ExecuteAsync(
            Command("match-key-6", opponentDeck: ChallengerDeck),
            CancellationToken.None);

        Assert.Equal("deck-not-found", result.Error?.Code);
        Assert.Equal("opponentDeckId", result.Error?.Field);
        Assert.False(repository.Committed);
    }

    [Fact]
    public async Task StartMatch_RejectsAMissingDeck()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository, new SystemGameRandom());

        var result = await useCase.ExecuteAsync(
            Command("match-key-7", challengerDeck: Guid.Empty),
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
        var useCase = NewUseCase(repository, new SystemGameRandom());

        var result = await useCase.ExecuteAsync(Command("match-key-8"), CancellationToken.None);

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
        var useCase = NewUseCase(repository, new SystemGameRandom());

        var result = await useCase.ExecuteAsync(Command("match-key-9"), CancellationToken.None);

        Assert.Equal("invalid-deck", result.Error?.Code);
        Assert.Equal("opponentDeckId", result.Error?.Field);
        Assert.False(repository.Committed);
    }

    // Un reintento con la misma llave devuelve la MISMA partida: no se vuelve a sortear nada.
    [Fact]
    public async Task RepeatedIdempotencyKey_ReturnsTheSameMatch_WithTheSamePreparation()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository, new SystemGameRandom());
        var command = Command("match-key-10");

        var first = await useCase.ExecuteAsync(command, CancellationToken.None);
        var replay = await useCase.ExecuteAsync(command, CancellationToken.None);

        Assert.False(first.IsReplay);
        Assert.True(replay.IsReplay);
        Assert.Equal(first.Match?.Id, replay.Match?.Id);
        Assert.Equal(first.Match!.Locations, replay.Match!.Locations);
        Assert.Equal(first.Match.ChallengerDeckOrder, replay.Match.ChallengerDeckOrder);
        Assert.Equal(first.Match.OpponentDeckOrder, replay.Match.OpponentDeckOrder);
    }

    [Fact]
    public async Task RepeatedIdempotencyKey_WithAnotherDeck_IsRejected()
    {
        var repository = NewRepository();
        var useCase = NewUseCase(repository, new SystemGameRandom());

        await useCase.ExecuteAsync(Command("match-key-11"), CancellationToken.None);
        var conflict = await useCase.ExecuteAsync(
            Command("match-key-11", challengerDeck: ChallengerOtherDeck),
            CancellationToken.None);

        Assert.Equal("idempotency-key-conflict", conflict.Error?.Code);
    }

    // ERROR: si la preparación falla a mitad del proceso, no queda ninguna partida. La falla del
    // motor no se traga en silencio: queda UN log de nivel Error con la excepción (ADR-008).
    [Fact]
    public async Task EngineFailure_ReturnsUnavailable_IsLoggedOnceAsError_AndDoesNotCommit()
    {
        var repository = NewRepository();
        var logs = new RecordingLoggerProvider();
        var useCase = new StartMatchUseCase(
            repository, new FailingGameEngine(), new FixedClock(Now), logs.LoggerFor<StartMatchUseCase>());

        var result = await useCase.ExecuteAsync(Command("match-key-12"), CancellationToken.None);

        Assert.Equal("game-engine-unavailable", result.Error?.Code);
        Assert.False(repository.Committed);
        var error = Assert.Single(logs.Entries, entry => entry.Level == LogLevel.Error);
        Assert.IsType<InvalidOperationException>(error.Exception);
        Assert.Equal("match-key-12", error["IdempotencyKey"]);
        var rejection = Assert.Single(logs.Entries, entry => entry.Level == LogLevel.Information);
        Assert.Equal("game-engine-unavailable", rejection["ErrorCode"]);
    }

    // ÉXITO: crear la partida deja una línea con la partida y los dos jugadores, nunca el orden de
    // los decks ni la mano inicial.
    [Fact]
    public async Task CreatingTheMatch_LogsTheMatchAndPlayers_WithoutTheDeckOrder()
    {
        var repository = NewRepository();
        var logs = new RecordingLoggerProvider();
        var useCase = new StartMatchUseCase(
            repository, new MatchEngine(new SystemGameRandom()), new FixedClock(Now), logs.LoggerFor<StartMatchUseCase>());

        var result = await useCase.ExecuteAsync(Command("match-key-14"), CancellationToken.None);

        var created = Assert.Single(logs.Entries);
        Assert.Equal(LogLevel.Information, created.Level);
        Assert.Equal(result.Match!.Id, created["MatchId"]);
        Assert.Equal(Challenger, created["PlayerId"]);
        Assert.Equal(Opponent, created["RivalPlayerId"]);
        Assert.DoesNotContain(result.Match.ChallengerDeckOrder, created.Message);
    }

    // ERROR: una preparación incompleta (por ejemplo, un deck barajado al que le falta una carta)
    // se rechaza antes de guardar: nunca queda una partida con datos parciales.
    [Fact]
    public async Task AnIncompletePreparation_IsRejected_AndNothingIsSaved()
    {
        var repository = NewRepository();
        var useCase = new StartMatchUseCase(
            repository, new IncompleteGameEngine(), new FixedClock(Now), NullLogger<StartMatchUseCase>.Instance);

        var result = await useCase.ExecuteAsync(Command("match-key-13"), CancellationToken.None);

        Assert.Equal("invalid-match-state", result.Error?.Code);
        Assert.Null(result.Match);
        Assert.False(repository.Committed);
    }

    private static StartMatchUseCase NewUseCase(FakeMatchRepository repository, IGameRandom random) =>
        new(repository, new MatchEngine(random), new FixedClock(Now), NullLogger<StartMatchUseCase>.Instance);

    private static StartMatchCommand Command(
        string key,
        Guid? challengerDeck = null,
        Guid? opponentDeck = null) =>
        new(key, Challenger, challengerDeck ?? ChallengerDeck, Opponent, opponentDeck ?? OpponentDeck);

    // Cada jugador con su deck principal y las cartas que posee. El desafiante tiene además un
    // segundo deck con las cartas en otro orden y una distinta. El catálogo tiene 3 ubicaciones
    // que permiten jugar cartas y 2 que no.
    private static FakeMatchRepository NewRepository()
    {
        var repository = new FakeMatchRepository();
        repository.Decks[(Challenger, ChallengerDeck)] = ChallengerCards;
        repository.Decks[(Challenger, ChallengerOtherDeck)] = ChallengerCards.Skip(1).Append(13).ToArray();
        repository.Decks[(Opponent, OpponentDeck)] = OpponentCards;
        repository.Owned[Challenger] = ChallengerCards.Append(13).ToHashSet();
        repository.Owned[Opponent] = OpponentCards.ToHashSet();
        repository.Locations.AddRange(
        [
            TestLocations.Playable(10, fixedEnergy: 1),
            TestLocations.PerCard(11, energyPerCard: 2),
            TestLocations.Playable(12),
            TestLocations.WithoutRoom(20, fixedEnergy: 3),
            TestLocations.Restricted(21),
        ]);
        return repository;
    }

    private sealed class FailingGameEngine : IGameEngine
    {
        public MatchPreparation Prepare(
            IReadOnlyCollection<int> challengerDeck,
            IReadOnlyCollection<int> opponentDeck,
            IReadOnlyCollection<MatchLocation> locationCatalog) =>
            throw new InvalidOperationException("Motor simulado.");
    }

    // Devuelve las ubicaciones bien, pero al deck barajado del rival le falta una carta.
    private sealed class IncompleteGameEngine : IGameEngine
    {
        public MatchPreparation Prepare(
            IReadOnlyCollection<int> challengerDeck,
            IReadOnlyCollection<int> opponentDeck,
            IReadOnlyCollection<MatchLocation> locationCatalog) =>
            MatchPreparation.Ready(new MatchSetup(
                locationCatalog.Take(3).ToList(),
                challengerDeck.ToList(),
                opponentDeck.Skip(1).ToList()));
    }

    // Compara dos copias de ubicación por sus valores. Un record compara sus listas por referencia,
    // así que los turnos se comparan aparte y el resto con la misma lista vacía en los dos.
    private sealed class SnapshotComparer : IEqualityComparer<MatchLocationSnapshot>
    {
        public bool Equals(MatchLocationSnapshot? x, MatchLocationSnapshot? y) =>
            x is not null && y is not null
            && (x with { RestrictedTurns = Array.Empty<int>() }) == (y with { RestrictedTurns = Array.Empty<int>() })
            && x.RestrictedTurns.SequenceEqual(y.RestrictedTurns);

        public int GetHashCode(MatchLocationSnapshot obj) => obj.LocationId;
    }

    private sealed class FakeMatchRepository : IMatchRepository
    {
        private readonly Dictionary<string, Match> matches = new();
        public Dictionary<(Guid Player, Guid Deck), IReadOnlyList<int>> Decks { get; } = new();
        public Dictionary<Guid, HashSet<int>> Owned { get; } = new();
        public List<MatchLocationSnapshot> Locations { get; } = [];
        public bool Committed { get; private set; }

        public Task<Match?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(matches.GetValueOrDefault(idempotencyKey));

        public Task<bool> PlayerExistsAsync(Guid playerId, CancellationToken cancellationToken) =>
            Task.FromResult(playerId == Challenger || playerId == Opponent);

        public Task<IReadOnlyList<MatchLocationSnapshot>> GetAvailableLocationsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MatchLocationSnapshot>>(Locations.OrderBy(location => location.LocationId).ToList());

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
