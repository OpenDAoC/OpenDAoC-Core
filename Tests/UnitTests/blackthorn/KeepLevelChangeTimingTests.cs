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
    public void CalculateTimeToDowngrade_IsOneFourthOfCorrespondingUpgrade(byte currentLevel)
    {
        GameKeep keep = CreateKeep(currentLevel);

        int downgradeTime = keep.CalculateTimeToDowngrade();

        Assert.Equal(GameKeep.UpgradeTime[currentLevel], downgradeTime * 4);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TowerDowngrade_IsFourTimesAsFastAsUpgrade()
    {
        GameKeepTower tower = new()
        {
            DBKeep = new DbKeep { Level = 5 }
        };

        Assert.Equal(tower.CalculateTimeToUpgrade(), tower.CalculateTimeToDowngrade() * 4);
    }

    private static GameKeep CreateKeep(byte level)
    {
        return new GameKeep
        {
            DBKeep = new DbKeep { Level = level }
        };
    }
}
