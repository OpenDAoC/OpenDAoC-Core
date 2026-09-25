using System;
using System.Collections.Generic;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RealmObjectivePolicyTests
{
    private static readonly DateTime Now = new(2026, 9, 25, 12, 0, 0, DateTimeKind.Utc);

    private static RealmObjectiveReward Reward(double valueFraction, bool participated, bool sponsored, bool sworn) =>
        RealmObjectivePolicy.CalculateReward(
            settings: RealmObjectivePolicy.RvR,
            valueFraction: valueFraction,
            participated: participated,
            sponsored: sponsored,
            sworn: sworn);

    private static RealmObjectiveOption Keep(int keepId) => new(ERealmObjectiveKind.TakeKeep, keepId);

    private static readonly RealmObjectiveOption DarknessFalls = new(ERealmObjectiveKind.TakeDarknessFalls, 0);

    #region Rewards

    [Fact]
    [Trait("Category", "Unit")]
    public void AParticipantInAFullValueObjectiveEarnsTheFullReward()
    {
        RealmObjectiveReward reward = Reward(valueFraction: 1.0, participated: true, sponsored: false, sworn: false);

        Assert.Equal(2500, reward.RealmPoints);
        Assert.Equal(1000, reward.BountyPoints);
        Assert.Equal(Money.GetMoney(0, 0, 100, 0, 0), reward.Money);
        Assert.Equal(1.5, reward.ExperienceBubbles, precision: 6);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // The worked examples from the design: a keep objective is worth half, sworn adds a quarter,
    // and a sponsor who takes part adds a tenth on top, rounded down.
    [InlineData(false, false, 500)]
    [InlineData(true, false, 625)]
    [InlineData(true, true, 687)]
    [InlineData(false, true, 550)]
    public void AKeepObjectivePaysBountyPointsAsTheDesignWorksThrough(bool sworn, bool sponsored, long expectedBountyPoints)
    {
        RealmObjectiveReward reward = Reward(valueFraction: RvrObjectiveCatalog.KeepValue, participated: true, sponsored: sponsored, sworn: sworn);

        Assert.Equal(expectedBountyPoints, reward.BountyPoints);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // A sponsor who never took part is paid a quarter of the objective's value, and the oath adds nothing.
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbsentSponsorIsPaidAQuarterOfTheObjectivesValue(bool sworn)
    {
        RealmObjectiveReward reward = Reward(valueFraction: RvrObjectiveCatalog.KeepValue, participated: false, sponsored: true, sworn: sworn);

        Assert.Equal(125, reward.BountyPoints);
        Assert.Equal(312, reward.RealmPoints);
        Assert.Equal(0.1875, reward.ExperienceBubbles, precision: 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnAccountThatNeitherTookPartNorSponsoredEarnsNothing()
    {
        Assert.True(Reward(valueFraction: 1.0, participated: false, sponsored: false, sworn: true).IsEmpty);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(RvrObjectiveCatalog.KeepValue, 1250)]
    [InlineData(RvrObjectiveCatalog.RealmWideValue, 1875)]
    [InlineData(RvrObjectiveCatalog.RelicValue, 2500)]
    public void EachKindOfObjectivePaysItsShareOfTheFullReward(double valueFraction, long expectedRealmPoints)
    {
        Assert.Equal(expectedRealmPoints, Reward(valueFraction: valueFraction, participated: true, sponsored: false, sworn: false).RealmPoints);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // A product that is whole on paper is not floored to one less by binary noise.
    [InlineData(700, 0.1, 70)]
    [InlineData(1000, 0.5 * 1.25 * 1.1, 687)]
    [InlineData(0, 1.0, 0)]
    [InlineData(100, 0.0, 0)]
    public void ScalingRoundsDown(long amount, double multiplier, long expected)
    {
        Assert.Equal(expected, RealmObjectivePolicy.Scale(amount, multiplier));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExperienceIsSizedToWhatABubbleIsWorth()
    {
        Assert.Equal(1500, RealmObjectivePolicy.GetExperience(bubbles: 1.5, oneBubble: 1000));
        Assert.Equal(0, RealmObjectivePolicy.GetExperience(bubbles: 1.5, oneBubble: 0));
    }

    #endregion

    #region Promotion

    [Fact]
    [Trait("Category", "Unit")]
    public void TheMostVotedPossibleObjectiveIsPromoted()
    {
        List<RealmObjectiveVoteTally> tallies = RealmObjectivePolicy.Tally(new[]
        {
            (Keep(50), Now),
            (DarknessFalls, Now.AddMinutes(1)),
            (DarknessFalls, Now.AddMinutes(2))
        });

        Assert.Equal(DarknessFalls, RealmObjectivePolicy.PickPromotion(tallies, isPossible: static _ => true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnObjectiveNoLongerPossibleIsPassedOverForTheNext()
    {
        List<RealmObjectiveVoteTally> tallies = RealmObjectivePolicy.Tally(new[]
        {
            (Keep(50), Now),
            (DarknessFalls, Now.AddMinutes(1)),
            (DarknessFalls, Now.AddMinutes(2))
        });

        Assert.Equal(Keep(50), RealmObjectivePolicy.PickPromotion(tallies, isPossible: option => option != DarknessFalls));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NothingIsPromotedWhenNothingVotedIsPossible()
    {
        List<RealmObjectiveVoteTally> tallies = RealmObjectivePolicy.Tally(new[] { (Keep(50), Now) });

        Assert.Null(RealmObjectivePolicy.PickPromotion(tallies, isPossible: static _ => false));
        Assert.Null(RealmObjectivePolicy.PickPromotion(new List<RealmObjectiveVoteTally>(), isPossible: static _ => true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ATieGoesToTheObjectiveThatReachedItsCountFirst()
    {
        // The keep's second vote lands at +5, Darkness Falls' second at +3, so Darkness Falls got
        // to two votes first even though the keep was voted for earliest.
        List<RealmObjectiveVoteTally> tallies = RealmObjectivePolicy.Tally(new[]
        {
            (Keep(50), Now),
            (DarknessFalls, Now.AddMinutes(1)),
            (DarknessFalls, Now.AddMinutes(3)),
            (Keep(50), Now.AddMinutes(5))
        });

        Assert.Equal(DarknessFalls, RealmObjectivePolicy.PickPromotion(tallies, isPossible: static _ => true));
    }

    #endregion

    #region Options

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("TakeKeep:50", ERealmObjectiveKind.TakeKeep, 50)]
    [InlineData("takedarknessfalls", ERealmObjectiveKind.TakeDarknessFalls, 0)]
    [InlineData(" CaptureEnemyRelic ", ERealmObjectiveKind.CaptureEnemyRelic, 0)]
    public void AnOptionKeyParses(string key, ERealmObjectiveKind kind, int targetId)
    {
        Assert.True(RealmObjectiveOption.TryParse(key, out RealmObjectiveOption option));
        Assert.Equal(new RealmObjectiveOption(kind, targetId), option);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("None")]
    [InlineData("TakeKeep:abc")]
    [InlineData("NotAnObjective")]
    [InlineData("99")]
    public void AnInvalidOptionKeyIsRejected(string key)
    {
        Assert.False(RealmObjectiveOption.TryParse(key, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnOptionKeyRoundTrips()
    {
        foreach (RealmObjectiveOption option in new[] { Keep(101), DarknessFalls })
        {
            Assert.True(RealmObjectiveOption.TryParse(option.Key, out RealmObjectiveOption parsed));
            Assert.Equal(option, parsed);
        }
    }

    #endregion
}
