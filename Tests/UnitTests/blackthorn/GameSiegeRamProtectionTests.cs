using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class GameSiegeRamProtectionTests
{
    [Theory]
    [InlineData(0, 60)]
    [InlineData(1, 65)]
    [InlineData(2, 70)]
    [InlineData(3, 75)]
    public void PassengerProtectionUsesTheRamLevelBeforeOil(int level, int expectedProtection)
    {
        GameSiegeRam ram = new() { Level = (byte)level };

        Assert.Equal(expectedProtection, ram.PassengerProtectionPercent);
    }

    [Fact]
    public void OilRemovesFiftyPercentagePointsPerPourAndStopsAtZero()
    {
        GameSiegeRam ram = new() { Level = 3 };

        ram.ReducePassengerProtection();
        Assert.Equal(25, ram.PassengerProtectionPercent);

        ram.ReducePassengerProtection();
        Assert.Equal(0, ram.PassengerProtectionPercent);

        ram.ReducePassengerProtection();
        Assert.Equal(0, ram.PassengerProtectionPercent);
    }

    [Fact]
    public void OilClampsLowerLevelProtectionAtZero()
    {
        GameSiegeRam ram = new() { Level = 0 };

        ram.ReducePassengerProtection();
        ram.ReducePassengerProtection();

        Assert.Equal(0, ram.PassengerProtectionPercent);
    }
}
