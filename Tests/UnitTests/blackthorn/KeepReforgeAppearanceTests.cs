using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class KeepReforgeAppearanceTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [Trait("Category", "Unit")]
    public void HasOwnerConsent_TheOwnerNeverNeedsLeave(bool kindRequested, bool isDesignatedApplier)
    {
        Assert.True(KeepReforgeAppearanceService.HasOwnerConsent(isOwner: true, kindRequested: kindRequested, isDesignatedApplier: isDesignatedApplier));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HasOwnerConsent_AnotherPlayerNeedsBothTheRequestAndTheName()
    {
        Assert.True(KeepReforgeAppearanceService.HasOwnerConsent(isOwner: false, kindRequested: true, isDesignatedApplier: true));
        Assert.False(KeepReforgeAppearanceService.HasOwnerConsent(isOwner: false, kindRequested: true, isDesignatedApplier: false));
        Assert.False(KeepReforgeAppearanceService.HasOwnerConsent(isOwner: false, kindRequested: false, isDesignatedApplier: true));
        Assert.False(KeepReforgeAppearanceService.HasOwnerConsent(isOwner: false, kindRequested: false, isDesignatedApplier: false));
    }

    [Theory]
    [InlineData(KeepReforgeOrderStatus.ReadyForCrafter)]
    [InlineData(KeepReforgeOrderStatus.Initiating)]
    [InlineData(KeepReforgeOrderStatus.InProgress)]
    [Trait("Category", "Unit")]
    public void IsApplicableStatus_OpenWhileTheItemIsInTheForge(KeepReforgeOrderStatus status)
    {
        Assert.True(KeepReforgeAppearanceService.IsApplicableStatus(status));
        Assert.True(KeepReforgeAppearanceService.IsRequestEditableStatus(status));
    }

    [Theory]
    [InlineData(KeepReforgeOrderStatus.Complete)]
    [InlineData(KeepReforgeOrderStatus.Captured)]
    [InlineData(KeepReforgeOrderStatus.Claimed)]
    [InlineData(KeepReforgeOrderStatus.Cancelled)]
    [InlineData(KeepReforgeOrderStatus.Spoiled)]
    [Trait("Category", "Unit")]
    public void IsApplicableStatus_ClosedOnceTheReforgeIsOver(KeepReforgeOrderStatus status)
    {
        Assert.False(KeepReforgeAppearanceService.IsApplicableStatus(status));
        Assert.False(KeepReforgeAppearanceService.IsRequestEditableStatus(status));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AwaitingMaterials_LetsTheOwnerAskButNobodyApply()
    {
        Assert.True(KeepReforgeAppearanceService.IsRequestEditableStatus(KeepReforgeOrderStatus.AwaitingMaterials));
        Assert.False(KeepReforgeAppearanceService.IsApplicableStatus(KeepReforgeOrderStatus.AwaitingMaterials));
    }
}
