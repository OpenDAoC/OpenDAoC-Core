using Blackthorn.GS;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class AchievementGuardHydrationTests
{
    [Theory]
    [InlineData(1, 2, 1, 2, 1, true)]
    [InlineData(1, 2, 2, 1, 2, true)]
    [InlineData(1, 2, 2, 2, 1, false)]
    [InlineData(1, 2, 2, 1, 1, false)]
    [InlineData(1, 2, 1, 2, 2, false)]
    [InlineData(1, 1, 1, 2, 1, false)]
    [InlineData(0, 2, 1, 2, 0, false)]
    [InlineData(1, 4, 1, 2, 1, false)]
    [InlineData(1, 2, 1, 2, 3, false)]
    public void SurvivorProjectionOnlyAwardsTheSmallerPlayableVictoriousRealm(
        int side1Realm, int side2Realm, int side1Count, int side2Count, int survivingRealm, bool expected)
    {
        var fight = new DbGroupFight
        {
            Side1Realm = side1Realm, Side2Realm = side2Realm,
            Side1Count = side1Count, Side2Count = side2Count,
        };
        AchievementGuardService.FairFightSurvivor[] survivors =
            [new((eRealm)survivingRealm, "Survivor", 50)];

        Assert.Equal(expected, AchievementGuardService.TryGetWinningRealm(fight, survivors, out eRealm winner));
        if (expected) Assert.Equal((eRealm)survivingRealm, winner);
    }

    [Fact]
    public void LowerLevelOpposingSurvivorsStillPreventAVictory()
    {
        var fight = new DbGroupFight { Side1Realm = 1, Side2Realm = 2, Side1Count = 1, Side2Count = 8 };
        AchievementGuardService.FairFightSurvivor[] survivors =
            [new(eRealm.Albion, "Underdog", 50), new(eRealm.Midgard, "Opponent", 25)];

        Assert.False(AchievementGuardService.TryGetWinningRealm(fight, survivors, out _));
        Assert.False(AchievementGuardService.TryGetWinningRealm(fight, [], out _));
    }
}
