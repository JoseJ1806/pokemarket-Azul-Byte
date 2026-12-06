using Microsoft.Extensions.Logging.Abstractions;
using PokeArena.Api.Models;
using PokeArena.Api.Modules.Catalog.Application;
using PokeArena.Api.Modules.Images.Application;

namespace PokeArena.Tests;

// Pruebas unitarias del caso de uso Crear Carta con dobles de prueba.
// No usan base de datos, disco ni imágenes reales: ejercitan los criterios de fallo del ADR-002.
public class CreateCardUseCaseTests
{
    [Fact]
    public async Task ThumbnailFailsTwiceThenWorks_CardIsReadyAndAvailable()
    {
        var codec = new FakeImageCodec(failuresBeforeSuccess: 2);
        var store = new FakeImageStore();
        var repository = new FakeCardRepository();

        var result = await CreateUseCase(codec, store, repository).ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal(3, codec.ThumbnailCalls);
        Assert.Equal("Lista", result.Card!.ImageStatus);
        Assert.True(result.Card.IsAvailable);
        Assert.NotNull(result.Card.ThumbnailUrl);
        Assert.Equal(2, store.Files.Count);
    }

    [Fact]
    public async Task CardCreated_InvalidatesCatalogCacheOnce()
    {
        var cache = new NoOpCatalogCache();

        var result = await CreateUseCase(new FakeImageCodec(0), new FakeImageStore(), new FakeCardRepository(), cache)
            .ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal(1, cache.CatalogInvalidations);
    }

    [Fact]
    public async Task ReplayWithSameKey_DoesNotInvalidateCatalogCache()
    {
        var cache = new NoOpCatalogCache();
        var repository = new FakeCardRepository
        {
            // La llave ya creó esta carta: es un reintento, el catálogo no cambia.
            ExistingCard = new Card
            {
                Id = 7, Code = "PKA-AGU-001", Name = "Carta", Cost = 3, Power = 5,
                Type = "Agua", Rarity = "Común", AbilityCode = "HAB-000", IdempotencyKey = "key-1"
            }
        };

        var result = await CreateUseCase(new FakeImageCodec(0), new FakeImageStore(), repository, cache)
            .ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.True(result.IsReplay);
        Assert.Equal(0, cache.CatalogInvalidations);
    }

    [Fact]
    public async Task ThumbnailFailsEveryAttempt_CardIsFailedAndNotAvailable()
    {
        var codec = new FakeImageCodec(failuresBeforeSuccess: int.MaxValue);
        var store = new FakeImageStore();
        var repository = new FakeCardRepository();

        var result = await CreateUseCase(codec, store, repository).ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal(ProcessImageUseCase.MaxThumbnailAttempts, codec.ThumbnailCalls);
        Assert.Equal("Fallida", result.Card!.ImageStatus);
        Assert.False(result.Card.IsAvailable);
        Assert.Null(result.Card.ThumbnailUrl);
        Assert.NotNull(result.Card.ImageUrl);
        Assert.Single(store.Files);
        Assert.NotNull(repository.CommittedCard);
    }

    [Fact]
    public async Task ThumbnailWorksFirstTime_UsesOnlyOneAttempt()
    {
        var codec = new FakeImageCodec(failuresBeforeSuccess: 0);

        var result = await CreateUseCase(codec, new FakeImageStore(), new FakeCardRepository())
            .ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal(1, codec.ThumbnailCalls);
    }

    [Fact]
    public async Task SavingTheCardFails_DeletesTheStoredFilesAndRethrows()
    {
        var store = new FakeImageStore();
        var repository = new FakeCardRepository { FailOnCommit = true };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateUseCase(new FakeImageCodec(0), store, repository).ExecuteAsync(ValidCommand(), CancellationToken.None));

        Assert.Empty(store.Files);
        Assert.Null(repository.CommittedCard);
    }

    [Fact]
    public async Task InvalidImage_DoesNotTouchStoreOrRepositoryScope()
    {
        var codec = new FakeImageCodec(0) { Dimensions = new ImageDimensions(700, 700) };
        var store = new FakeImageStore();
        var repository = new FakeCardRepository();

        var result = await CreateUseCase(codec, store, repository).ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.Equal("invalid-image", result.Error!.Code);
        Assert.Empty(store.Files);
        Assert.False(repository.ScopeOpened);
        Assert.Equal(0, codec.ThumbnailCalls);
    }

    [Fact]
    public async Task ExistingKeyWithSameData_IsReplayWithoutProcessingImage()
    {
        var codec = new FakeImageCodec(0);
        var store = new FakeImageStore();
        var repository = new FakeCardRepository
        {
            ExistingCard = new Card
            {
                Id = 7, Code = "PKA-AGU-001", Name = "Carta", Cost = 3, Power = 5,
                Type = "Agua", Rarity = "Común", AbilityCode = "HAB-000", IdempotencyKey = "key-1"
            }
        };

        var result = await CreateUseCase(codec, store, repository).ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.True(result.IsReplay);
        Assert.Equal(7, result.Card!.Id);
        Assert.Equal(0, codec.ThumbnailCalls);
        Assert.Empty(store.Files);
    }

    [Fact]
    public async Task ExistingKeyWithDifferentData_IsConflict()
    {
        var repository = new FakeCardRepository
        {
            ExistingCard = new Card
            {
                Id = 7, Code = "PKA-AGU-001", Name = "Otro nombre", Cost = 3, Power = 5,
                Type = "Agua", Rarity = "Común", AbilityCode = "HAB-000", IdempotencyKey = "key-1"
            }
        };

        var result = await CreateUseCase(new FakeImageCodec(0), new FakeImageStore(), repository)
            .ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.Equal("idempotency-key-conflict", result.Error!.Code);
        Assert.Null(result.Card);
    }

    // ---- Región crítica (ADR de Crear Carta): los archivos van antes y fuera del candado ----

    [Fact]
    public async Task FilesAreStoredBeforeTheCriticalRegionAndNothingIsWrittenInsideIt()
    {
        var store = new FakeImageStore();
        var repository = new FakeCardRepository();
        store.CriticalRegionOpen = () => repository.ScopeActive;
        repository.CountFiles = () => store.Files.Count;

        var result = await CreateUseCase(new FakeImageCodec(0), store, repository)
            .ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.Null(result.Error);
        // Cuando se abre la región crítica, las dos versiones de la imagen ya existen.
        Assert.Equal(2, repository.FilesWhenScopeOpened);
        // Ningún archivo se escribe ni se borra mientras el candado está tomado.
        Assert.Equal(0, store.OperationsInsideCriticalRegion);
    }

    [Fact]
    public async Task FileNamesDoNotDependOnTheCardCode()
    {
        var store = new FakeImageStore();

        var result = await CreateUseCase(new FakeImageCodec(0), store, new FakeCardRepository())
            .ExecuteAsync(ValidCommand(), CancellationToken.None);

        // El código se reserva dentro de la región crítica, después de guardar los archivos.
        Assert.Null(result.Error);
        Assert.DoesNotContain(store.Files, path => path.Contains("PKA-AGU-001"));
        Assert.Contains("-small.webp", result.Card!.ThumbnailUrl);
    }

    [Fact]
    public async Task EvolutionCycle_DiscardsTheStoredFilesAfterTheCriticalRegion()
    {
        var store = new FakeImageStore();
        var repository = new FakeCardRepository
        {
            AbilityToReturn = new Ability
            {
                Code = "HAB-EVO", Name = "Evolución", IsEvolution = true, TargetCardCode = "PKA-AGU-002"
            },
            EvolutionCycle = true
        };
        store.CriticalRegionOpen = () => repository.ScopeActive;

        var result = await CreateUseCase(new FakeImageCodec(0), store, repository)
            .ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.Equal("evolution-cycle", result.Error!.Code);
        Assert.Empty(store.Files);
        Assert.Null(repository.CommittedCard);
        // Los archivos se borran con el candado ya liberado.
        Assert.Equal(0, store.OperationsInsideCriticalRegion);
    }

    [Fact]
    public async Task EvolutionWithoutTarget_StoresNothingAndNeverOpensTheCriticalRegion()
    {
        var store = new FakeImageStore();
        var repository = new FakeCardRepository
        {
            AbilityToReturn = new Ability { Code = "HAB-EVO", Name = "Evolución", IsEvolution = true }
        };

        var result = await CreateUseCase(new FakeImageCodec(0), store, repository)
            .ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.Equal("invalid-evolution", result.Error!.Code);
        Assert.Empty(store.Files);
        Assert.False(repository.ScopeOpened);
    }

    [Fact]
    public async Task SameKeyFinishesWhileWaiting_IsReplayAndDiscardsItsOwnFiles()
    {
        var store = new FakeImageStore();
        var repository = new FakeCardRepository
        {
            // Otra solicitud con la misma llave confirma su carta mientras esta espera el candado.
            ConcurrentCard = new Card
            {
                Id = 7, Code = "PKA-AGU-001", Name = "Carta", Cost = 3, Power = 5,
                Type = "Agua", Rarity = "Común", AbilityCode = "HAB-000", IdempotencyKey = "key-1"
            }
        };

        var result = await CreateUseCase(new FakeImageCodec(0), store, repository)
            .ExecuteAsync(ValidCommand(), CancellationToken.None);

        Assert.True(result.IsReplay);
        Assert.Equal(7, result.Card!.Id);
        Assert.Null(repository.CommittedCard);
        Assert.Empty(store.Files);
    }

    private static CreateCardUseCase CreateUseCase(
        FakeImageCodec codec,
        FakeImageStore store,
        FakeCardRepository repository,
        NoOpCatalogCache? cache = null) =>
        new(
            repository,
            new ProcessImageUseCase(codec, store, NullLogger<ProcessImageUseCase>.Instance),
            cache ?? new NoOpCatalogCache(),
            NullLogger<CreateCardUseCase>.Instance);

    private static CreateCardCommand ValidCommand() => new(
        "key-1",
        "Carta",
        3,
        5,
        "Agua",
        "Común",
        "HAB-000",
        new ImageUpload("image/png", 10, new byte[10]));

    private sealed class FakeImageCodec(int failuresBeforeSuccess) : IImageCodec
    {
        public int ThumbnailCalls { get; private set; }

        public ImageDimensions? Dimensions { get; set; } = new(600, 840);

        public ImageDimensions? Inspect(byte[] content) => Dimensions;

        public byte[] CreateThumbnail(byte[] content, int width, int height)
        {
            ThumbnailCalls++;
            if (ThumbnailCalls <= failuresBeforeSuccess)
                throw new InvalidOperationException("Fallo simulado al generar la miniatura.");

            return [1, 2, 3];
        }
    }

    private sealed class FakeImageStore : IImageStore
    {
        public HashSet<string> Files { get; } = [];

        // Indica si la región crítica está abierta. Sirve para detectar archivos tocados dentro de ella.
        public Func<bool> CriticalRegionOpen { get; set; } = () => false;

        public int OperationsInsideCriticalRegion { get; private set; }

        public Task SaveAsync(string relativePath, byte[] content, CancellationToken cancellationToken)
        {
            if (CriticalRegionOpen())
                OperationsInsideCriticalRegion++;

            Files.Add(relativePath);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string relativePath, CancellationToken cancellationToken)
        {
            if (CriticalRegionOpen())
                OperationsInsideCriticalRegion++;

            Files.Remove(relativePath);
            return Task.CompletedTask;
        }

        public string GetUrl(string relativePath) => "/" + relativePath;
    }

    private sealed class NoOpCatalogCache : ICatalogCache
    {
        public Task<CatalogResponse?> GetAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<CatalogResponse?>(null);

        public Task SetAsync(
            string key,
            Guid playerId,
            CatalogResponse response,
            TimeSpan ttl,
            CancellationToken cancellationToken) => Task.CompletedTask;

        // Cuántas veces se invalidó el catálogo (para comprobar que se hace al crear una carta).
        public int CatalogInvalidations { get; private set; }

        public Task InvalidateCatalogAsync(CancellationToken cancellationToken)
        {
            CatalogInvalidations++;
            return Task.CompletedTask;
        }

        public Task InvalidatePlayerAsync(Guid playerId, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class FakeCardRepository : ICardRepository
    {
        public Card? ExistingCard { get; set; }

        public bool FailOnCommit { get; set; }

        public bool ScopeOpened { get; private set; }

        // Verdadero mientras el alcance (la región crítica) está abierto.
        public bool ScopeActive { get; private set; }

        // Cuántos archivos existían cuando se abrió la región crítica.
        public Func<int> CountFiles { get; set; } = () => 0;

        public int FilesWhenScopeOpened { get; private set; }

        // Habilidad que devuelve FindAbilityAsync. Por defecto, una habilidad sin efecto.
        public Ability? AbilityToReturn { get; set; }

        // Carta que otra solicitud con la misma llave confirmó mientras esta esperaba el candado.
        public Card? ConcurrentCard { get; set; }

        public bool EvolutionCycle { get; set; }

        public Card? CommittedCard { get; private set; }

        public Task<Card?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(ExistingCard);

        public Task<Card?> FindByIdAsync(int id, CancellationToken cancellationToken) =>
            Task.FromResult<Card?>(null);

        public Task<Ability?> FindAbilityAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<Ability?>(AbilityToReturn ?? new Ability { Code = code, Name = "Sin Habilidad" });

        public Task<ICardCreationScope> BeginCreationAsync(
            string idempotencyKey,
            string typePrefix,
            CancellationToken cancellationToken)
        {
            ScopeOpened = true;
            ScopeActive = true;
            FilesWhenScopeOpened = CountFiles();
            return Task.FromResult<ICardCreationScope>(new FakeScope(this));
        }

        private sealed class FakeScope(FakeCardRepository owner) : ICardCreationScope
        {
            public Task<Card?> FindExistingAsync(CancellationToken cancellationToken) =>
                Task.FromResult(owner.ConcurrentCard);

            public Task<string> ReserveNextCodeAsync(CancellationToken cancellationToken) =>
                Task.FromResult("PKA-AGU-001");

            public Task<bool> EvolutionCreatesCycleAsync(
                string newCardCode,
                string targetCardCode,
                CancellationToken cancellationToken) => Task.FromResult(owner.EvolutionCycle);

            public Task CommitAsync(Card card, CancellationToken cancellationToken)
            {
                if (owner.FailOnCommit)
                    throw new InvalidOperationException("Fallo simulado al guardar la carta.");

                owner.CommittedCard = card;
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync()
            {
                owner.ScopeActive = false;
                return ValueTask.CompletedTask;
            }
        }
    }
}
