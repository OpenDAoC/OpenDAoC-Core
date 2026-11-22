using System.Collections.Generic;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class CharacterStatLoweringTests
{
    // A made-up troll-like race with two stats above the floor of 60.
    private static Dictionary<eStat, int> Race() => new()
    {
        [eStat.STR] = 100,
        [eStat.CON] = 70,
        [eStat.DEX] = 35,
        [eStat.QUI] = 35,
        [eStat.INT] = 60,
        [eStat.PIE] = 60,
        [eStat.EMP] = 60,
        [eStat.CHR] = 60
    };

    private static bool Check(Dictionary<eStat, int> stats, out int points) =>
        CharacterStatValidator.Validate(stats, Race(), eStat.PIE, eStat.CON, eStat.DEX, 1, out points);

    [Fact]
    [Trait("Category", "Unit")]
    public void TenPointsFromAHighStat_AreSpentWithTheNormalCosts()
    {
        Dictionary<eStat, int> stats = Race();
        stats[eStat.STR] -= 10;
        // 40 points: Piety +18 costs 10 + 10 + 9 = 29, Dex +10 costs 10, one left on Con.
        stats[eStat.PIE] += 18;
        stats[eStat.DEX] += 10;
        stats[eStat.CON] += 1;

        Assert.True(Check(stats, out int points));
        Assert.Equal(CharacterStatValidator.PointDistributionBudget, points);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void LoweringCanBeSplitAcrossStats()
    {
        Dictionary<eStat, int> stats = Race();
        stats[eStat.STR] -= 6;
        stats[eStat.CON] -= 4;
        stats[eStat.DEX] += 10;
        stats[eStat.QUI] += 10;
        stats[eStat.PIE] += 10;
        stats[eStat.INT] += 10;

        Assert.True(Check(stats, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void MoreThanTenPointsInAll_IsInvalid()
    {
        Dictionary<eStat, int> stats = Race();
        stats[eStat.STR] -= 10;
        stats[eStat.CON] -= 1;
        stats[eStat.DEX] += 10;
        stats[eStat.QUI] += 10;
        stats[eStat.PIE] += 10;
        stats[eStat.INT] += 11;

        Assert.False(Check(stats, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AStatCannotGoBelowSixty()
    {
        Dictionary<eStat, int> stats = Race();
        // Constitution 70 may only lose 10; Intelligence 60 may lose nothing.
        stats[eStat.INT] -= 1;
        stats[eStat.DEX] += 10;
        stats[eStat.QUI] += 10;
        stats[eStat.PIE] += 11;

        Assert.False(Check(stats, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FreedPointsMustAllBeSpent()
    {
        Dictionary<eStat, int> stats = Race();
        stats[eStat.STR] -= 10;
        stats[eStat.DEX] += 10;
        stats[eStat.QUI] += 10;
        stats[eStat.PIE] += 10;

        Assert.False(Check(stats, out int points));
        Assert.Equal(20, points);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void LoweringIsMeasuredOnStartingStats_NotLevelGrowth()
    {
        Dictionary<eStat, int> stats = Race();
        stats[eStat.CON] -= 10;
        stats[eStat.DEX] += 10;
        stats[eStat.QUI] += 10;
        stats[eStat.PIE] += 15; // 10 + 10 = 20 points, 40 in all

        foreach (eStat stat in new List<eStat>(stats.Keys))
            stats[stat] += CharacterStatValidator.GetLevelGrowth(stat, eStat.PIE, eStat.CON, eStat.DEX, 50);

        Assert.True(CharacterStatValidator.Validate(stats, Race(), eStat.PIE, eStat.CON, eStat.DEX, 50, out _));
    }
}
