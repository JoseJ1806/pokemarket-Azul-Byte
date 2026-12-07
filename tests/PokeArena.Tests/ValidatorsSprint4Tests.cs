using PokeArena.Api.Modules.Matches.Application;
using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.Api.Modules.Matchmaking.Application;
using PokeArena.Api.Modules.Matchmaking.Domain;

namespace PokeArena.Tests;

// PRUEBAS UNITARIAS del refactor del Sprint 4 en Emparejamiento y Partida: los validadores de
// entrada (separados de los casos de uso) y las excepciones propias de cada dominio.
public sealed class ValidatorsSprint4Tests
{
    private static readonly Guid Player = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Rival = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid Deck = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid RivalDeck = Guid.Parse("22222222-2222-2222-2222-222222222222");

    // ------------------------------------------------------------ MatchmakingValidator ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-es-un-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Matchmaking_ASessionWithoutAPlayer_IsRejected(string? subject)
    {
        var result = MatchmakingValidator.Player(subject);

        Assert.Equal("player-not-found", result.Error?.Code);
        Assert.Null(result.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Matchmaking_SearchingWithoutADeck_IsRejectedOnTheDeckField(string? deckId)
    {
        var command = new SearchMatchCommand(Player.ToString(), deckId is null ? null : Guid.Parse(deckId));

        var result = MatchmakingValidator.Search(command);

        Assert.Equal("deck-required", result.Error?.Code);
        Assert.Equal("deckId", result.Error?.Field);
    }

    [Fact]
    public void Matchmaking_TheSessionIsCheckedBeforeTheDeck()
    {
        var result = MatchmakingValidator.Search(new SearchMatchCommand("no-es-un-guid", null));

        Assert.Equal("player-not-found", result.Error?.Code);
    }

    [Fact]
    public void Matchmaking_AValidSearch_KeepsThePlayerAndTheDeck()
    {
        var result = MatchmakingValidator.Search(new SearchMatchCommand(Player.ToString(), Deck));

        Assert.Null(result.Error);
        Assert.Equal(new ValidSearchRequest(Player, Deck), result.Value);
    }

    // ------------------------------------------------------------- StartMatchValidator ----

    public static TheoryData<StartMatchCommand, string, string> InvalidStartCommands() => new()
    {
        { new StartMatchCommand(" ", Player, Deck, Rival, RivalDeck), "missing-idempotency-key", "idempotencyKey" },
        { new StartMatchCommand(new string('k', 201), Player, Deck, Rival, RivalDeck), "invalid-idempotency-key", "idempotencyKey" },
        { new StartMatchCommand("k", Guid.Empty, Deck, Rival, RivalDeck), "invalid-player", "challengerPlayerId" },
        { new StartMatchCommand("k", Player, Deck, Guid.Empty, RivalDeck), "invalid-player", "opponentPlayerId" },
        { new StartMatchCommand("k", Player, Deck, Player, RivalDeck), "invalid-opponent", "opponentPlayerId" },
        { new StartMatchCommand("k", Player, Guid.Empty, Rival, RivalDeck), "deck-required", "challengerDeckId" },
        { new StartMatchCommand("k", Player, Deck, Rival, Guid.Empty), "deck-required", "opponentDeckId" },
    };

    [Theory]
    [MemberData(nameof(InvalidStartCommands))]
    public void StartMatch_InvalidInput_IsRejectedWithItsCodeAndField(StartMatchCommand command, string code, string field)
    {
        var result = StartMatchValidator.Validate(command);

        Assert.Equal(code, result.Error?.Code);
        Assert.Equal(field, result.Error?.Field);
    }

    [Fact]
    public void StartMatch_AValidCommand_KeepsAllItsData()
    {
        var result = StartMatchValidator.Validate(new StartMatchCommand("matchmaking:abc", Player, Deck, Rival, RivalDeck));

        Assert.Equal(new ValidStartMatchRequest("matchmaking:abc", Player, Deck, Rival, RivalDeck), result.Value);
    }

    // ------------------------------------------------------------ MatchPlayerValidator ----

    [Fact]
    public void MatchPlayer_ASessionWithoutAPlayer_IsRejected() =>
        Assert.Equal("player-not-found", MatchPlayerValidator.Validate("x", Guid.NewGuid()).Error?.Code);

    [Fact]
    public void MatchPlayer_TheEmptyMatchId_IsNotFound() =>
        Assert.Equal("match-not-found", MatchPlayerValidator.Validate(Player.ToString(), Guid.Empty).Error?.Code);

    // -------------------------------------------------------------------- Excepciones ----

    // RNF-INT-05: una transición no permitida de la búsqueda se rechaza con su propio tipo, que
    // dice qué búsqueda, desde qué estado y qué se intentó.
    [Fact]
    public void AnInvalidSearchTransition_SaysWhichSearchAndFromWhichState()
    {
        var search = MatchSearch.Open(Player, MatchmakingRules.RankedContext, Deck, Enumerable.Range(1, 12).ToArray(), 0, DateTimeOffset.UtcNow);
        search.Cancel(DateTimeOffset.UtcNow);

        var exception = Assert.Throws<MatchSearchTransitionException>(() => search.Expire(DateTimeOffset.UtcNow));

        Assert.Equal(search.Id, exception.SearchId);
        Assert.Equal(MatchSearchStatus.Cancelled, exception.From);
        Assert.Equal("expirar", exception.Action);
    }

    // US #129: una preparación incompleta no crea la partida, con su propio tipo de excepción.
    [Fact]
    public void AnIncompletePreparation_ThrowsMatchPreparationException()
    {
        var cards = Enumerable.Range(1, 12).ToArray();
        var rivalCards = Enumerable.Range(101, 12).ToArray();

        var exception = Assert.Throws<MatchPreparationException>(() => Match.Create(
            Guid.NewGuid(), Player, Rival, cards, rivalCards,
            [TestLocations.Playable(1), TestLocations.Playable(2)],
            cards, rivalCards, "k", DateTimeOffset.UtcNow));

        Assert.Equal("locations", exception.ParamName);
    }
}
