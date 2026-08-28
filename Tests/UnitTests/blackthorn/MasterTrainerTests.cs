using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class MasterTrainerTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(49, false)]
    [InlineData(50, true)]
    public void CanTrain_OnlyAllowsLevel50Characters(byte level, bool expected)
    {
        Assert.Equal(expected, CharacterModeRules.CanUseI50MasterTrainer(level));
    }
}
