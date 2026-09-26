using DOL.GS;
using Xunit;

namespace Blackthorn.UnitTests;

/// <summary>
/// The First Kill experience bonus, which a monster kill has always paid and which
/// <see cref="EStandingBonus.RvRFirstKill"/> now opens on enemy players too. An enemy player is
/// counted as an unnamed monster of their own level, so both go through the same numbers.
/// </summary>
public sealed class FirstKillRewardsTests
{
    [Theory]
    [Trait("Category", "Unit")]
    // An ordinary monster, and the enemy player that counts as one: the kill pays itself again.
    [InlineData(1000, false, 20, 50, 0.0, 1000)]
    // A named monster is worth four of them.
    [InlineData(1000, true, 20, 50, 0.0, 4000)]
    // Level 35 doubles either of those.
    [InlineData(1000, false, 35, 50, 0.0, 2000)]
    [InlineData(1000, true, 35, 50, 0.0, 8000)]
    public void TheBonusFollowsWhatWasKilled(long earned, bool isNamed, int victimLevel, int killerLevel, double multiples, long expected)
    {
        Assert.Equal(expected, FirstKillRewards.GetExperienceBonus(earned, isNamed, victimLevel, killerLevel, multiples));
    }

    [Theory]
    [Trait("Category", "Unit")]
    // Standing multiples land after the named and level multipliers, so they are worth the same
    // whatever was killed: two more multiples is two more times the kill, never twice as much again.
    [InlineData(false, 20, 2.0, 3000)]
    [InlineData(true, 20, 2.0, 6000)]
    [InlineData(false, 35, 2.0, 4000)]
    public void StandingMultiplesAreAddedRatherThanCompounded(bool isNamed, int victimLevel, double multiples, long expected)
    {
        Assert.Equal(expected, FirstKillRewards.GetExperienceBonus(1000, isNamed, victimLevel, killerLevel: 50, multiples));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // The halving is on the killer's own level, not the level of whatever they killed.
    public void ACharacterUnderLevelFiveIsPaidHalf()
    {
        Assert.Equal(500, FirstKillRewards.GetExperienceBonus(1000, isNamed: false, victimLevel: 20, killerLevel: 4, standingMultiples: 0.0));
        Assert.Equal(1000, FirstKillRewards.GetExperienceBonus(1000, isNamed: false, victimLevel: 20, killerLevel: 5, standingMultiples: 0.0));
    }

    [Theory]
    [Trait("Category", "Unit")]
    // A kill that paid nothing has nothing to pay again, so the bonus never invents experience.
    [InlineData(0)]
    [InlineData(-1)]
    public void AKillWorthNothingPaysNoBonus(long earned)
    {
        Assert.Equal(0, FirstKillRewards.GetExperienceBonus(earned, isNamed: false, victimLevel: 50, killerLevel: 50, standingMultiples: 2.0));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // The realm point side of the bonus: a quarter more on a first kill, against the catalog's own
    // uplift for every kill after it.
    public void AFirstKillIsWorthAQuarterMoreRealmPoints()
    {
        Assert.Equal(1.25, RvRFirstKillPolicy.FirstKillRealmPointMultiplier, 6);

        Assert.True(RealmStandingCatalog.TryGetChoice(3, EStandingBonus.RvRFirstKill, out StandingBonusGrant grant));
        Assert.True(RvRFirstKillPolicy.FirstKillRealmPointMultiplier > grant.BaseValue);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Both figures have to reach the player, so the offer names the first kill as well as the uplift.
    public void TheOfferNamesBothHalvesOfTheBonus()
    {
        RealmStandingCatalog.TryGetChoice(3, EStandingBonus.RvRFirstKill, out StandingBonusGrant grant);
        string text = RealmStandingCatalog.DescribeGrant(grant);

        Assert.Contains("5%", text);
        Assert.Contains("sworn", text);
        Assert.Contains("First Kill", text);
        Assert.Contains("25%", text);
    }
}
