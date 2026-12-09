using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PokeArena.Api.Modules.Matches.Application;
using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.Api.Modules.Matches.Infrastructure;

namespace PokeArena.Tests;

// PRUEBAS UNITARIAS de la caché de la partida (ADR-010): la llave, el TTL, que lo guardado vuelva
// igual, qué pasa si la caché falla (Redis caído) y la lectura con caché de MatchBoardSource.
public sealed class MatchBoardCacheTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    // Lo que se guarda vuelve exactamente igual: ubicaciones (con sus turnos restringidos), el
    // orden de los decks y las cartas.
    [Fact]
    public async Task WhatIsStored_ComesBackTheSame()
    {
        var cache = NewCache(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
        var board = NewBoard();

        await cache.SetAsync(board, CancellationToken.None);
        var read = await cache.GetAsync(board.MatchId, CancellationToken.None);

        Assert.NotNull(read);
        Assert.Equal(JsonSerializer.Serialize(board), JsonSerializer.Serialize(read));
        Assert.Equal(new[] { 2, 3 }, read.Locations[2].RestrictedTurns);
    }

    // Llave versionada por partida y TTL absoluto de 10 minutos por defecto.
    [Fact]
    public async Task TheEntry_UsesAVersionedKeyPerMatch_AndTheConfiguredTtl()
    {
        var store = new RecordingDistributedCache();
        var cache = NewCache(store);
        var board = NewBoard();

        await cache.SetAsync(board, CancellationToken.None);

        var (key, entryOptions) = Assert.Single(store.Sets);
        Assert.Equal("match-board-v1:" + board.MatchId.ToString("N"), key);
        Assert.Equal(TimeSpan.FromMinutes(10), entryOptions.AbsoluteExpirationRelativeToNow);
    }

    [Fact]
    public void ATtlLargerThanTheMaximum_IsCapped()
    {
        var cache = NewCache(
            new RecordingDistributedCache(),
            new MatchBoardCacheOptions { TtlSeconds = 999_999, MaximumTtlSeconds = 3600 });

        Assert.Equal(TimeSpan.FromHours(1), cache.Ttl);
    }

    // SI REDIS CAE: no hay excepción, la lectura dice "no está" (y se usa PostgreSQL), queda un
    // Warning y la caché se pausa 30 s para no esperar a Redis en cada consulta.
    [Fact]
    public async Task WhenTheCacheFails_ItSaysNotFound_LogsAWarning_AndPausesBeforeTryingAgain()
    {
        var store = new FailingDistributedCache();
        var clock = new ManualClock(Now);
        var logs = new RecordingLoggerProvider();
        var cache = NewCache(store, clock: clock, logs: logs);
        var matchId = Guid.NewGuid();

        Assert.Null(await cache.GetAsync(matchId, CancellationToken.None));
        Assert.Null(await cache.GetAsync(matchId, CancellationToken.None));
        await cache.SetAsync(NewBoard(), CancellationToken.None);

        Assert.Equal(1, store.Calls);
        var warning = Assert.Single(logs.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Equal(matchId, warning["MatchId"]);

        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Null(await cache.GetAsync(matchId, CancellationToken.None));
        Assert.Equal(2, store.Calls);
    }

    // Una entrada dañada se trata como "no está" (se reemplazará), sin pausar la caché.
    [Fact]
    public async Task ADamagedEntry_IsTreatedAsMissing_WithoutPausingTheCache()
    {
        var store = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var logs = new RecordingLoggerProvider();
        var cache = NewCache(store, logs: logs);
        var board = NewBoard();
        await store.SetStringAsync(DistributedMatchBoardCache.KeyFor(board.MatchId), "{no es json");

        Assert.Null(await cache.GetAsync(board.MatchId, CancellationToken.None));
        await cache.SetAsync(board, CancellationToken.None);

        Assert.NotNull(await cache.GetAsync(board.MatchId, CancellationToken.None));
        Assert.Single(logs.Entries, entry => entry.Level == LogLevel.Warning);
    }

    // ------------------------------------------------------------- MatchBoardSource ----

    [Fact]
    public async Task OnAMiss_TheBoardIsBuiltFromTheRepository_AndStored()
    {
        var board = NewBoard();
        var repository = new BoardRepository(board);
        var cache = NewCache(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
        var source = new MatchBoardSource(repository, cache);

        var first = await source.GetAsync(board.MatchId, CancellationToken.None);
        var second = await source.GetAsync(board.MatchId, CancellationToken.None);

        Assert.Equal(board.MatchId, first.MatchId);
        Assert.Equal(board.MatchId, second.MatchId);
        Assert.Equal(1, repository.BoardReads);
    }

    [Fact]
    public async Task WithTheCacheDown_EveryReadGoesToTheRepository_AndStillWorks()
    {
        var board = NewBoard();
        var repository = new BoardRepository(board);
        var source = new MatchBoardSource(repository, NewCache(new FailingDistributedCache()));

        await source.GetAsync(board.MatchId, CancellationToken.None);
        var again = await source.GetAsync(board.MatchId, CancellationToken.None);

        Assert.Equal(board.ChallengerDeckOrder, again.ChallengerDeckOrder);
        Assert.Equal(2, repository.BoardReads);
    }

    // ------------------------------------------------------------------ AYUDAS ----

    private static DistributedMatchBoardCache NewCache(
        IDistributedCache store,
        MatchBoardCacheOptions? options = null,
        TimeProvider? clock = null,
        RecordingLoggerProvider? logs = null) =>
        new(
            store,
            Options.Create(options ?? new MatchBoardCacheOptions()),
            clock ?? new ManualClock(Now),
            (logs ?? new RecordingLoggerProvider()).LoggerFor<DistributedMatchBoardCache>());

    private static MatchBoardData NewBoard() =>
        new(
            Guid.CreateVersion7(),
            [TestLocations.Playable(1, fixedEnergy: 1), TestLocations.PerCard(2, energyPerCard: 2), TestLocations.Restricted(3, 2, 3)],
            Enumerable.Range(1, 12).Reverse().ToList(),
            Enumerable.Range(101, 12).ToList(),
            Enumerable.Range(1, 12).Concat(Enumerable.Range(101, 12))
                .Select(id => new MatchCardView(id, $"C-{id:000}", $"Carta {id}", id % 6, id % 9, "Agua", "Común", $"/img/{id}.webp", null, null))
                .ToList());

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;

        public override DateTimeOffset GetUtcNow() => current;

        public void Advance(TimeSpan by) => current += by;
    }

    private sealed class RecordingDistributedCache : IDistributedCache
    {
        public List<(string Key, DistributedCacheEntryOptions Options)> Sets { get; } = [];

        public byte[]? Get(string key) => null;

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult<byte[]?>(null);

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => Sets.Add((key, options));

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
        {
            Sets.Add((key, options));
            return Task.CompletedTask;
        }

        public void Refresh(string key)
        {
        }

        public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;

        public void Remove(string key)
        {
        }

        public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;
    }

    // Como Redis caído: toda operación falla.
    private sealed class FailingDistributedCache : IDistributedCache
    {
        public int Calls { get; private set; }

        private Exception Fail()
        {
            Calls++;
            return new InvalidOperationException("Redis no responde (simulado).");
        }

        public byte[]? Get(string key) => throw Fail();

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => throw Fail();

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw Fail();

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) =>
            throw Fail();

        public void Refresh(string key) => throw Fail();

        public Task RefreshAsync(string key, CancellationToken token = default) => throw Fail();

        public void Remove(string key) => throw Fail();

        public Task RemoveAsync(string key, CancellationToken token = default) => throw Fail();
    }

    private sealed class BoardRepository(MatchBoardData board) : IMatchResultRepository
    {
        public int BoardReads { get; private set; }

        public Task<MatchProgress?> FindProgressAsync(Guid matchId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<MatchBoardData?> FindBoardDataAsync(Guid matchId, CancellationToken cancellationToken)
        {
            BoardReads++;
            return Task.FromResult<MatchBoardData?>(matchId == board.MatchId ? board : null);
        }

        public Task<RewardCardSummary?> FindCardAsync(int cardId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IMatchFinishScope> BeginFinishAsync(Guid matchId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
