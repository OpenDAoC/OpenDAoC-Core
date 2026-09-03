using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class KeepReforgeDepositEligibilityTests
{
    [Theory]
    [InlineData(KeepReforgeOrderStatus.AwaitingMaterials)]
    [InlineData(KeepReforgeOrderStatus.ReadyForCrafter)]
    [Trait("Category", "Unit")]
    public void CanDepositResources_AllowsInitialResourcesAtNonExposedKeep(KeepReforgeOrderStatus status)
    {
        Assert.True(KeepReforgeService.CanDepositResources(status, needsStartResources: true, atExposedKeep: false));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanDepositResources_StillRequiresExposedKeepForInProgressAcceleration()
    {
        Assert.False(KeepReforgeService.CanDepositResources(
            KeepReforgeOrderStatus.InProgress,
            needsStartResources: false,
            atExposedKeep: false));
        Assert.True(KeepReforgeService.CanDepositResources(
            KeepReforgeOrderStatus.InProgress,
            needsStartResources: false,
            atExposedKeep: true));
    }

    [Theory]
    [InlineData(KeepReforgeOrderStatus.AwaitingMaterials)]
    [InlineData(KeepReforgeOrderStatus.ReadyForCrafter)]
    [Trait("Category", "Unit")]
    public void CanDepositResources_RejectsInitialDepositWhenRequirementsAreComplete(KeepReforgeOrderStatus status)
    {
        Assert.False(KeepReforgeService.CanDepositResources(status, needsStartResources: false, atExposedKeep: true));
    }
}
