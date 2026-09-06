using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class StealthCrowdPenaltyEffectTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void TooltipId_DoesNotCollideWithSharedIconId()
    {
        Assert.NotEqual(StealthCrowdPenaltyECSEffect.IconId, StealthCrowdPenaltyECSEffect.TooltipIdValue);
    }
}
