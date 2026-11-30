using PokeArena.Api.Modules.Catalog.Domain;
using PokeArena.Api.Modules.Collection.Infrastructure;
using PokeArena.Api.Modules.Matches.Domain;

namespace PokeArena.Tests;

// PRUEBAS UNITARIAS de las reglas de recompensas (US #136) y del término de la partida (#135).
public sealed class MatchRewardRulesTests
{
    // Probabilidades publicadas: Común 60 %, Poco común 25 %, Rara 12 % y Legendaria 3 %.
    [Theory]
    [InlineData(0, "Común")]
    [InlineData(59, "Común")]
    [InlineData(60, "Poco común")]
    [InlineData(84, "Poco común")]
    [InlineData(85, "Rara")]
    [InlineData(96, "Rara")]
    [InlineData(97, "Legendaria")]
    [InlineData(99, "Legendaria")]
    public void RarityFor_FollowsThePublishedProbabilities(int roll, string rarity) =>
        Assert.Equal(rarity, MatchRewardRules.RarityFor(roll));

    [Theory]
    [InlineData(-1)]
    [InlineData(100)]
    public void RarityFor_RejectsNumbersOutsideTheRange(int roll) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MatchRewardRules.RarityFor(roll));

    // Las rarezas de la recompensa son las mismas que acepta el catálogo, y suman 100.
    [Fact]
    public void RewardRarities_AreTheCatalogRarities_AndAddUpToOneHundred()
    {
        Assert.Equal(
            CardRules.Rarities.Order(),
            MatchRewardRules.RarityWeights.Select(item => item.Rarity).Order());
        Assert.Equal(MatchRewardRules.TotalWeight, MatchRewardRules.RarityWeights.Sum(item => item.Weight));
    }

    // PRUEBA ESTADÍSTICA (#136): 100.000 sorteos con el generador de producción. La prueba
    // chi cuadrado compara lo observado con lo publicado. Con 3 grados de libertad, el valor
    // crítico para p = 0,0001 es 21,11: un generador correcto lo supera 1 vez cada 10.000
    // ejecuciones, y uno con las probabilidades mal puestas lo supera siempre.
    [Fact]
    public void OneHundredThousandDraws_MatchThePublishedProbabilities()
    {
        const int draws = 100_000;
        var random = new SystemRandomSource();
        var observed = MatchRewardRules.RarityWeights.ToDictionary(item => item.Rarity, _ => 0);

        for (var i = 0; i < draws; i++)
            observed[MatchRewardRules.RarityFor(random.Next(MatchRewardRules.TotalWeight))]++;

        var chiSquare = MatchRewardRules.RarityWeights.Sum(item =>
        {
            var expected = draws * item.Weight / (double)MatchRewardRules.TotalWeight;
            var difference = observed[item.Rarity] - expected;
            return difference * difference / expected;
        });
        Assert.True(chiSquare < 21.11, $"Chi cuadrado {chiSquare:F2}; observado: {string.Join(", ", observed)}");
    }

    // ------------------------------------------------------------ Match.Surrender ----

    private static readonly Guid Challenger = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Opponent = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    [Fact]
    public void Surrender_TheOneWhoSurrendersLoses_AndTheRivalWinsTheStakeEloAndReward()
    {
        var match = NewMatch();
        var now = DateTimeOffset.UtcNow;

        match.Surrender(Challenger, WinnerReward.Card(42), now);

        Assert.True(match.IsFinished);
        Assert.Equal(MatchRules.SurrenderReason, match.FinishReason);
        Assert.Equal(now, match.FinishedAt);
        Assert.Equal(Challenger, match.LoserPlayerId);
        Assert.Equal(Opponent, match.WinnerPlayerId);
        Assert.Equal(
            new PlayerSettlement(Opponent, MatchOutcome.Won, 3, MatchRules.InitialStake, 0, 42),
            match.SettlementFor(Opponent));
        Assert.Equal(
            new PlayerSettlement(Challenger, MatchOutcome.Lost, 0, -MatchRules.InitialStake, 0, null),
            match.SettlementFor(Challenger));
    }

    [Fact]
    public void Surrender_WithTwentyCubesInsteadOfTheCard_GivesThemToTheWinner()
    {
        var match = NewMatch();

        match.Surrender(Opponent, WinnerReward.CubesInstead(), DateTimeOffset.UtcNow);

        var settlement = match.SettlementFor(Challenger)!;
        Assert.Equal(MatchOutcome.Won, settlement.Outcome);
        Assert.Equal(20, settlement.RewardCubes);
        Assert.Null(settlement.RewardCardId);
    }

    // Una partida se termina exactamente una vez (#135).
    [Fact]
    public void Surrender_OnAFinishedMatch_IsRejected()
    {
        var match = NewMatch();
        match.Surrender(Challenger, WinnerReward.CubesInstead(), DateTimeOffset.UtcNow);

        Assert.Throws<InvalidOperationException>(() =>
            match.Surrender(Opponent, WinnerReward.CubesInstead(), DateTimeOffset.UtcNow));
        Assert.Equal(Challenger, match.LoserPlayerId);
    }

    [Fact]
    public void AMatchInProgress_HasNoSettlement()
    {
        var match = NewMatch();

        Assert.Null(match.SettlementFor(Challenger));
        Assert.Empty(match.Settlements());
        Assert.Equal(MatchRules.InitialStake, match.Stake);
    }

    internal static Match NewMatch() =>
        Match.Create(
            Guid.CreateVersion7(),
            Challenger,
            Opponent,
            Enumerable.Range(1, 12).ToArray(),
            Enumerable.Range(101, 12).ToArray(),
            [TestLocations.Playable(10), TestLocations.Playable(11), TestLocations.WithoutRoom(12)],
            Enumerable.Range(1, 12).Reverse().ToArray(),
            Enumerable.Range(101, 12).Reverse().ToArray(),
            "match-key",
            DateTimeOffset.UtcNow);
}
