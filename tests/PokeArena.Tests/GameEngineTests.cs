using PokeArena.Api.Modules.Matches.Domain;
using PokeArena.GameEngine;

namespace PokeArena.Tests;

// PRUEBAS UNITARIAS del motor de juego (US #129 Iniciar partida): elegir las ubicaciones, barajar
// los decks, el inicio de cada turno (robar y recibir energía) y la línea de tiempo de los turnos.
// No usan base de datos ni HTTP.
public sealed class GameEngineTests
{
    // Un deck ya barajado, para ver que la mano son SUS primeras cartas y no las de menor id.
    private static readonly int[] ChallengerOrder = [5, 9, 1, 12, 3, 7, 2, 11, 4, 8, 6, 10];
    private static readonly int[] OpponentOrder = [110, 101, 107, 103, 112, 105, 102, 109, 104, 111, 106, 108];

    // ------------------------------------------------------------ energía base ----

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 4)]
    [InlineData(4, 5)]
    [InlineData(5, 6)]
    [InlineData(6, 7)]
    public void TheBaseEnergy_StartsAtTwo_AndGrowsByOneEachTurn(int turn, int energy) =>
        Assert.Equal(energy, GameRules.BaseEnergyFor(turn));

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void TheBaseEnergy_OnlyExistsForTurnsOneToSix(int turn) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => GameRules.BaseEnergyFor(turn));

    // ------------------------------------------ ¿la ubicación permite jugar? ----

    [Fact]
    public void ALocationWithLimitZero_DoesNotAllowPlayingCards() =>
        Assert.False(TestLocations.WithoutRoom(1).ToEngine().AllowsPlayingCards);

    [Fact]
    public void ALocationRestrictedInAllSixTurns_DoesNotAllowPlayingCards() =>
        Assert.False(TestLocations.Restricted(1).ToEngine().AllowsPlayingCards);

    [Fact]
    public void ALocationRestrictedInSomeTurns_StillAllowsPlayingCards() =>
        Assert.True(TestLocations.Restricted(1, 1, 2, 3, 4, 5).ToEngine().AllowsPlayingCards);

    [Fact]
    public void ALocationWithRoomAndNoRestriction_AllowsPlayingCards() =>
        Assert.True(TestLocations.Playable(1, cardLimit: 1).ToEngine().AllowsPlayingCards);

    // ------------------------------------------------ elegir las ubicaciones ----

    // ÉXITO: siempre 3 distintas y al menos 2 que permiten jugar (2.000 sorteos con el azar real).
    [Fact]
    public void TheSelection_AlwaysHasThreeDistinctLocations_WithAtLeastTwoPlayable()
    {
        var catalog = MixedCatalog();
        var random = new SystemGameRandom();

        for (var draw = 0; draw < 2000; draw++)
        {
            var selection = LocationSelector.Select(catalog, random);

            Assert.Null(selection.Problem);
            Assert.Equal(3, selection.Locations.Count);
            Assert.Equal(3, selection.Locations.Select(location => location.LocationId).Distinct().Count());
            Assert.True(selection.Locations.Count(location => location.AllowsPlayingCards) >= 2);
        }
    }

    // ÉXITO: es al azar: en 2.000 sorteos aparecen todas las ubicaciones del catálogo, también las
    // que no permiten jugar, y cualquiera puede quedar en cualquier lugar del tablero.
    [Fact]
    public void TheSelection_CanChooseAnyLocation_InAnyPositionOfTheBoard()
    {
        var catalog = MixedCatalog();
        var random = new SystemGameRandom();
        var seen = new HashSet<(int Position, int LocationId)>();

        for (var draw = 0; draw < 2000; draw++)
        {
            var locations = LocationSelector.Select(catalog, random).Locations;
            for (var position = 0; position < locations.Count; position++)
                seen.Add((position, locations[position].LocationId));
        }

        foreach (var location in catalog)
            for (var position = 0; position < 3; position++)
                Assert.Contains((position, location.LocationId), seen);
    }

    // ÉXITO: con solo 2 que permiten jugar, esas 2 salen siempre, junto con una de las demás.
    [Fact]
    public void WithOnlyTwoPlayableLocations_BothAreAlwaysChosen()
    {
        MatchLocation[] catalog =
        [
            TestLocations.WithoutRoom(1).ToEngine(),
            TestLocations.Playable(2).ToEngine(),
            TestLocations.Restricted(3).ToEngine(),
            TestLocations.WithoutRoom(4).ToEngine(),
            TestLocations.Playable(5).ToEngine(),
        ];
        var random = new SystemGameRandom();

        for (var draw = 0; draw < 500; draw++)
        {
            var ids = LocationSelector.Select(catalog, random).Locations.Select(location => location.LocationId).ToList();
            Assert.Contains(2, ids);
            Assert.Contains(5, ids);
            Assert.Equal(3, ids.Distinct().Count());
        }
    }

    // ERROR: con menos de 3 ubicaciones no se elige nada y se dice por qué.
    [Fact]
    public void WithFewerThanThreeLocations_NothingIsChosen()
    {
        MatchLocation[] catalog = [TestLocations.Playable(1).ToEngine(), TestLocations.Playable(2).ToEngine()];

        var selection = LocationSelector.Select(catalog, new SystemGameRandom());

        Assert.Equal("not-enough-locations", selection.Problem?.Code);
        Assert.Empty(selection.Locations);
    }

    // ERROR: con menos de 2 que permiten jugar cartas no se elige nada.
    [Fact]
    public void WithFewerThanTwoPlayableLocations_NothingIsChosen()
    {
        MatchLocation[] catalog =
        [
            TestLocations.Playable(1).ToEngine(),
            TestLocations.WithoutRoom(2).ToEngine(),
            TestLocations.Restricted(3).ToEngine(),
        ];

        var selection = LocationSelector.Select(catalog, new SystemGameRandom());

        Assert.Equal("not-enough-playable-locations", selection.Problem?.Code);
        Assert.Contains("tiene 1", selection.Problem?.Message);
        Assert.Empty(selection.Locations);
    }

    // Distintas: una ubicación repetida en la lista cuenta una sola vez.
    [Fact]
    public void ARepeatedLocation_CountsOnlyOnce()
    {
        MatchLocation[] catalog =
        [
            TestLocations.Playable(1).ToEngine(),
            TestLocations.Playable(1).ToEngine(),
            TestLocations.Playable(2).ToEngine(),
        ];

        Assert.Equal("not-enough-locations", LocationSelector.Select(catalog, new SystemGameRandom()).Problem?.Code);
    }

    // El resultado depende solo del azar que recibe. Con todo en 0 se recorre el catálogo en orden
    // y se salta la segunda ubicación que no permite jugar.
    [Fact]
    public void TheSelection_DependsOnlyOnTheRandomItReceives()
    {
        MatchLocation[] catalog =
        [
            TestLocations.WithoutRoom(1).ToEngine(),
            TestLocations.Restricted(2).ToEngine(),
            TestLocations.Playable(3).ToEngine(),
            TestLocations.Playable(4).ToEngine(),
        ];

        var selection = LocationSelector.Select(catalog, new QueueGameRandom());

        Assert.Equal([1, 3, 4], selection.Locations.Select(location => location.LocationId));
    }

    // --------------------------------------------------------------- barajar ----

    [Fact]
    public void TheShuffle_KeepsExactlyTheSameCards()
    {
        var deck = Enumerable.Range(1, 12).ToArray();
        var random = new SystemGameRandom();

        for (var draw = 0; draw < 200; draw++)
            Assert.Equal(deck, DeckShuffler.Shuffle(deck, random).Order());
    }

    [Fact]
    public void TheShuffle_DoesNotChangeTheDeckItReceives()
    {
        var deck = Enumerable.Range(1, 12).ToArray();

        DeckShuffler.Shuffle(deck, new QueueGameRandom(11, 10, 9));

        Assert.Equal(Enumerable.Range(1, 12), deck);
    }

    // Es al azar: en 1.200 mezclas, cada una de las 12 cartas queda alguna vez de primera (la
    // probabilidad de que una no lo haga nunca es menor que 1 en 10^40).
    [Fact]
    public void AnyCardCanEndUpFirst()
    {
        var deck = Enumerable.Range(1, 12).ToArray();
        var random = new SystemGameRandom();
        var firsts = new HashSet<int>();

        for (var draw = 0; draw < 1200; draw++)
            firsts.Add(DeckShuffler.Shuffle(deck, random)[0]);

        Assert.Equal(deck, firsts.Order());
    }

    // Depende solo del azar que recibe: el primer número (11) cambia la primera carta por la
    // última; con el resto en 0 no se mueve nada más.
    [Fact]
    public void TheShuffle_DependsOnlyOnTheRandomItReceives()
    {
        var shuffled = DeckShuffler.Shuffle(Enumerable.Range(1, 12).ToArray(), new QueueGameRandom(11));

        Assert.Equal([12, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 1], shuffled);
    }

    // ------------------------------------------------- inicio de cada turno ----

    // ÉXITO: antes del turno 1 cada jugador tiene las 3 primeras cartas de SU deck barajado, el
    // resto en el deck, el cementerio vacío y todavía sin energía.
    [Fact]
    public void BeforeTurnOne_EachPlayerHasTheFirstThreeCardsOfTheShuffledDeck()
    {
        var state = TurnRules.StateAt(Setup(), 0);

        Assert.Equal([5, 9, 1], state.Challenger.Hand);
        Assert.Equal(ChallengerOrder.Skip(3), state.Challenger.Deck);
        Assert.Equal([110, 101, 107], state.Opponent.Hand);
        Assert.Empty(state.Challenger.Graveyard);
        Assert.Empty(state.Opponent.Graveyard);
        Assert.Equal(0, state.Challenger.Energy);
        Assert.All(state.Challenger.CardsAtLocations, Assert.Empty);
    }

    // ÉXITO: al inicio del turno 1 (también) se roba la siguiente carta del deck.
    [Fact]
    public void AtTheStartOfTurnOne_EachPlayerDrawsTheNextCard()
    {
        var state = TurnRules.StateAt(Setup(), 1);

        Assert.Equal([5, 9, 1, 12], state.Challenger.Hand);
        Assert.Equal(8, state.Challenger.Deck.Count);
        Assert.Equal([110, 101, 107, 103], state.Opponent.Hand);
    }

    // ÉXITO: se roba una carta por turno hasta tener 7; con 7 en la mano ya no se roba.
    [Fact]
    public void EachTurnDrawsOneCard_UntilTheHandHasSeven()
    {
        int[] handSizes = [3, 4, 5, 6, 7, 7, 7];

        for (var turn = 0; turn <= GameRules.TotalTurns; turn++)
        {
            var player = TurnRules.StateAt(Setup(), turn).Challenger;
            Assert.Equal(handSizes[turn], player.Hand.Count);
            Assert.Equal(12 - handSizes[turn], player.Deck.Count);
            Assert.Equal(ChallengerOrder.Take(handSizes[turn]), player.Hand);
        }
    }

    [Fact]
    public void WithSevenCardsInTheHand_ThePlayerDoesNotDraw()
    {
        var player = new PlayerState([1, 2, 3, 4, 5, 6, 7], [8, 9], [], [[], [], []], 0, 0);

        var next = TurnRules.StartTurn(player, 5, Setup().Locations);

        Assert.Equal(player.Hand, next.Hand);
        Assert.Equal([8, 9], next.Deck);
    }

    // ÉXITO: la energía es la base del turno (2 a 7) más la fija de las ubicaciones. No se acumula:
    // cada turno se calcula de cero. Sin cartas en las ubicaciones, la energía por cartas es 0.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void TheEnergy_IsTheBaseOfTheTurn_PlusTheLocations_AndDoesNotAccumulate(int turn)
    {
        var setup = Setup(
            TestLocations.Playable(1, fixedEnergy: 1).ToEngine(),
            TestLocations.WithoutRoom(2, fixedEnergy: 2).ToEngine(),
            TestLocations.PerCard(3, energyPerCard: 2).ToEngine());

        var state = TurnRules.StateAt(setup, turn);

        foreach (var player in new[] { state.Challenger, state.Opponent })
        {
            Assert.Equal(turn + 1, player.BaseEnergy);
            Assert.Equal(3, player.LocationEnergy);
            Assert.Equal(turn + 4, player.Energy);
        }
    }

    // ÉXITO: la energía por cartas cuenta las cartas PROPIAS en la ubicación al inicio del turno.
    [Fact]
    public void ThePerCardEnergy_CountsTheOwnCardsAtTheStartOfTheTurn()
    {
        MatchLocation[] locations =
        [
            TestLocations.PerCard(1, energyPerCard: 2).ToEngine(),
            TestLocations.Playable(2, fixedEnergy: 1).ToEngine(),
            TestLocations.PerCard(3, energyPerCard: 1).ToEngine(),
        ];
        var player = new PlayerState([1], [2, 3], [], [[10, 11], [], [12]], 0, 0);

        var next = TurnRules.StartTurn(player, 3, locations);

        Assert.Equal(4, next.BaseEnergy);
        Assert.Equal(2 * 2 + 1 + 1 * 1, next.LocationEnergy);
        Assert.Equal(10, next.Energy);
    }

    // ALTERNO (repetición): con la misma preparación el estado de cada turno es siempre el mismo,
    // también después de guardarla en la partida y volver a leerla.
    [Fact]
    public void TheRecordedPreparation_ReproducesEveryTurnExactly()
    {
        MatchLocationSnapshot[] locations =
        [
            TestLocations.Playable(1, fixedEnergy: 1),
            TestLocations.PerCard(2, 2),
            TestLocations.Restricted(3, 2, 4),
        ];
        var setup = new MatchSetup(locations.Select(location => location.ToEngine()).ToList(), ChallengerOrder, OpponentOrder);
        var match = Match.Create(
            Guid.CreateVersion7(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            ChallengerOrder.Order().ToArray(),
            OpponentOrder.Order().ToArray(),
            locations,
            ChallengerOrder,
            OpponentOrder,
            "replay-key",
            DateTimeOffset.UtcNow);

        // Lo que se guardó, leído de nuevo: las mismas ubicaciones y el mismo orden de los decks.
        var replayed = match.ReadSetup();
        Assert.Equal(ChallengerOrder, replayed.ChallengerDeckOrder);
        Assert.Equal(OpponentOrder, replayed.OpponentDeckOrder);
        for (var index = 0; index < locations.Length; index++)
        {
            Assert.Equal(
                setup.Locations[index] with { RestrictedTurns = Array.Empty<int>() },
                replayed.Locations[index] with { RestrictedTurns = Array.Empty<int>() });
            Assert.Equal(setup.Locations[index].RestrictedTurns, replayed.Locations[index].RestrictedTurns);
        }

        for (var turn = 0; turn <= GameRules.TotalTurns; turn++)
        {
            var original = TurnRules.StateAt(setup, turn);
            var again = TurnRules.StateAt(replayed, turn);

            Assert.Equal(original.Challenger.Hand, again.Challenger.Hand);
            Assert.Equal(original.Challenger.Deck, again.Challenger.Deck);
            Assert.Equal(original.Opponent.Hand, again.Opponent.Hand);
            Assert.Equal(original.Opponent.Deck, again.Opponent.Deck);
            Assert.Equal(original.Challenger.Energy, again.Challenger.Energy);
            Assert.Equal(original.Opponent.Energy, again.Opponent.Energy);
        }
    }

    // ------------------------------------------------------- línea de tiempo ----

    private static readonly DateTimeOffset StartsAt = new(2026, 11, 29, 20, 0, 5, TimeSpan.Zero);

    [Fact]
    public void BeforeTheStart_ItIsTheCountdown()
    {
        var moment = MatchTimeline.At(StartsAt, StartsAt.AddSeconds(-3));

        Assert.Equal(MatchPhase.Starting, moment.Phase);
        Assert.Equal(0, moment.Turn);
        Assert.Equal(StartsAt, moment.EndsAt);
        Assert.Equal(TimeSpan.FromSeconds(3), moment.TimeLeft);
    }

    // Cada turno dura 30 segundos desde el inicio del turno 1.
    [Theory]
    [InlineData(0, 1, 30)]
    [InlineData(29.5, 1, 0.5)]
    [InlineData(30, 2, 30)]
    [InlineData(95, 4, 25)]
    [InlineData(179.9, 6, 0.1)]
    public void TheTurnInProgress_DependsOnTheTimeSinceTheStart(double secondsAfterStart, int turn, double secondsLeft)
    {
        var moment = MatchTimeline.At(StartsAt, StartsAt.AddSeconds(secondsAfterStart));

        Assert.Equal(MatchPhase.Playing, moment.Phase);
        Assert.Equal(turn, moment.Turn);
        Assert.Equal(StartsAt.AddSeconds(30 * turn), moment.EndsAt);
        Assert.Equal(secondsLeft, moment.TimeLeft.TotalSeconds, precision: 3);
    }

    [Fact]
    public void AfterSixTurns_TheTurnsAreOver()
    {
        var moment = MatchTimeline.At(StartsAt, StartsAt.AddSeconds(180));

        Assert.Equal(MatchPhase.TurnsOver, moment.Phase);
        Assert.Equal(GameRules.TotalTurns, moment.Turn);
        Assert.Null(moment.EndsAt);
        Assert.Equal(TimeSpan.Zero, moment.TimeLeft);
    }

    // -------------------------------------------------------------- el motor ----

    [Fact]
    public void Prepare_ChoosesTheLocations_AndShufflesBothDecks()
    {
        var engine = new MatchEngine(new QueueGameRandom());

        var preparation = engine.Prepare(
            Enumerable.Range(1, 12).ToArray(),
            Enumerable.Range(101, 12).ToArray(),
            MixedCatalog());

        Assert.Null(preparation.Problem);
        Assert.Equal([1, 2, 3], preparation.Setup!.Locations.Select(location => location.LocationId));
        Assert.Equal(Enumerable.Range(1, 12), preparation.Setup.ChallengerDeckOrder);
        Assert.Equal(Enumerable.Range(101, 12), preparation.Setup.OpponentDeckOrder);
    }

    // Si el catálogo no alcanza, se devuelve la causa y no se baraja nada.
    [Fact]
    public void Prepare_WhenTheCatalogIsNotEnough_ReturnsTheCause_WithoutShuffling()
    {
        var random = new QueueGameRandom();
        var engine = new MatchEngine(random);

        var preparation = engine.Prepare(
            Enumerable.Range(1, 12).ToArray(),
            Enumerable.Range(101, 12).ToArray(),
            [TestLocations.Playable(1).ToEngine(), TestLocations.WithoutRoom(2).ToEngine(), TestLocations.WithoutRoom(3).ToEngine()]);

        Assert.Null(preparation.Setup);
        Assert.Equal("not-enough-playable-locations", preparation.Problem?.Code);
        Assert.Equal(0, random.Calls);
    }

    // -------------------------------------------------------------- ayudas ----

    // 3 ubicaciones que permiten jugar (ids 1 a 3) y 3 que no (ids 4 a 6).
    private static MatchLocation[] MixedCatalog() =>
    [
        TestLocations.Playable(1).ToEngine(),
        TestLocations.PerCard(2, 1).ToEngine(),
        TestLocations.Restricted(3, 1, 2).ToEngine(),
        TestLocations.WithoutRoom(4).ToEngine(),
        TestLocations.Restricted(5).ToEngine(),
        TestLocations.WithoutRoom(6, fixedEnergy: 3).ToEngine(),
    ];

    private static MatchSetup Setup(params MatchLocation[] locations) =>
        new(
            locations.Length > 0
                ? locations
                : [TestLocations.Playable(1).ToEngine(), TestLocations.Playable(2).ToEngine(), TestLocations.WithoutRoom(3).ToEngine()],
            ChallengerOrder,
            OpponentOrder);
}
