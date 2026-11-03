using Blackthorn.GS;

namespace Blackthorn.UnitTests;

public sealed class QuestZoneIdTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void CamelotHillsZoneIdIsValidForGeneratedQuestTargets()
    {
        Assert.True(ZoneTaskGen.IsValidZoneId(0));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(-1)]
    [InlineData(ushort.MaxValue + 1)]
    public void ZoneIdsOutsideUnsignedShortRangeAreInvalid(int zoneId)
    {
        Assert.False(ZoneTaskGen.IsValidZoneId(zoneId));
    }
}
