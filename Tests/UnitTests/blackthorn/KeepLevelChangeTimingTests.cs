using DOL.Database;
using DOL.GS.Keeps;

namespace Blackthorn.UnitTests;

public sealed class KeepLevelChangeTimingTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [Trait("Category", "Unit")]
    public void CalculateTimeToDowngrade_IsOneThirdOfCorrespondingUpgrade(byte currentLevel)
    {
        GameKeep keep = CreateKeep(currentLevel);

        int downgradeTime = keep.CalculateTimeToDowngrade();

        Assert.Equal(GameKeep.UpgradeTime[currentLevel], downgradeTime * 3);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TowerDowngrade_IsThreeTimesAsFastAsUpgrade()
    {
        GameKeepTower tower = new()
        {
            DBKeep = new DbKeep { Level = 5 }
        };

        Assert.Equal(tower.CalculateTimeToUpgrade(), tower.CalculateTimeToDowngrade() * 3);
    }

    private static GameKeep CreateKeep(byte level)
    {
        return new GameKeep
        {
            DBKeep = new DbKeep { Level = level }
        };
    }
}
