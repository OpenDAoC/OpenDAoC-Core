using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class KeepReforgeResourceCarryCapTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void WouldExceedFrontierResourceCarryCap_AllowsTradeAtCapWhenSameResourceLeaves()
    {
        DbInventoryItem carried = CreateResource(eRealm.Albion, 2);
        DbInventoryItem outgoing = CreateResource(eRealm.Albion, 2);
        DbInventoryItem incoming = CreateResource(eRealm.Albion, 3);

        bool exceeds = KeepReforgeService.WouldExceedFrontierResourceCarryCap(
            new[] { carried, outgoing },
            new[] { outgoing },
            new[] { incoming },
            out EFrontierResource resource,
            out int finalCount);

        Assert.False(exceeds);
        Assert.Equal(EFrontierResource.None, resource);
        Assert.Equal(0, finalCount);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void WouldExceedFrontierResourceCarryCap_BlocksTradeAboveCapForReceivingResource()
    {
        DbInventoryItem carried = CreateResource(eRealm.Midgard, 4);
        DbInventoryItem incoming = CreateResource(eRealm.Midgard, 2);

        bool exceeds = KeepReforgeService.WouldExceedFrontierResourceCarryCap(
            new[] { carried },
            Enumerable.Empty<DbInventoryItem>(),
            new[] { incoming },
            out EFrontierResource resource,
            out int finalCount);

        Assert.True(exceeds);
        Assert.Equal(EFrontierResource.RunicOre, resource);
        Assert.Equal(6, finalCount);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void WouldExceedFrontierResourceCarryCap_BlocksPickupAboveCapForReceivingResource()
    {
        DbInventoryItem carried = CreateResource(eRealm.Albion, 1);
        DbInventoryItem incomingLootBagStack = CreateResource(eRealm.Albion, 5);

        bool exceeds = KeepReforgeService.WouldExceedFrontierResourceCarryCap(
            new[] { carried },
            Enumerable.Empty<DbInventoryItem>(),
            new[] { incomingLootBagStack },
            out EFrontierResource resource,
            out int finalCount);

        Assert.True(exceeds);
        Assert.Equal(EFrontierResource.AvalonHerbs, resource);
        Assert.Equal(6, finalCount);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void WouldExceedFrontierResourceCarryCap_TracksEachResourceSeparately()
    {
        DbInventoryItem carriedAlbion = CreateResource(eRealm.Albion, 5);
        DbInventoryItem incomingHibernia = CreateResource(eRealm.Hibernia, 5);

        bool exceeds = KeepReforgeService.WouldExceedFrontierResourceCarryCap(
            new[] { carriedAlbion },
            Enumerable.Empty<DbInventoryItem>(),
            new[] { incomingHibernia },
            out EFrontierResource resource,
            out int finalCount);

        Assert.False(exceeds);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void WouldExceedFrontierResourceCarryCap_VeilDustHasItsOwnHigherCap()
    {
        DbInventoryItem carried = CreateResource(EFrontierResource.VeilDust, 14);
        DbInventoryItem incoming = CreateResource(EFrontierResource.VeilDust, 2);

        bool exceeds = KeepReforgeService.WouldExceedFrontierResourceCarryCap(
            new[] { carried },
            Enumerable.Empty<DbInventoryItem>(),
            new[] { incoming },
            out EFrontierResource resource,
            out int finalCount);

        Assert.True(exceeds);
        Assert.Equal(EFrontierResource.VeilDust, resource);
        Assert.Equal(16, finalCount);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(EFrontierResource.AvalonHerbs, 5, 5)]
    [InlineData(EFrontierResource.AvalonHerbs, 10, 10)]
    [InlineData(EFrontierResource.VeilDust, 5, 15)]
    [InlineData(EFrontierResource.VeilDust, 10, 20)]
    public void GetFrontierResourceCarryCap_LiftsVeilDustByTheSameBonus(EFrontierResource kind, int realmCap, int expected)
    {
        Assert.Equal(expected, KeepReforgeService.GetFrontierResourceCarryCap(kind, realmCap));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetFrontierResourceKind_RecognisesEveryResourceAndNothingElse()
    {
        Assert.Equal(EFrontierResource.VeilDust, KeepReforgeService.GetFrontierResourceKind(KeepReforgeService.VeilDustTemplateId));
        Assert.Equal(EFrontierResource.CelticLumber, KeepReforgeService.GetFrontierResourceKind("frontier_celtic_lumber"));
        Assert.Equal(EFrontierResource.None, KeepReforgeService.GetFrontierResourceKind("frontier_celtic_lumber_x"));
        Assert.Equal(eRealm.None, KeepReforgeService.GetFrontierResourceRealm(CreateResource(EFrontierResource.VeilDust, 1)));
        Assert.Equal(eRealm.Hibernia, KeepReforgeService.GetFrontierResourceRealm(CreateResource(eRealm.Hibernia, 1)));
    }

    private static DbInventoryItem CreateResource(eRealm realm, int count)
    {
        return CreateResource(KeepReforgeService.GetFrontierResourceKind(realm), count);
    }

    private static DbInventoryItem CreateResource(EFrontierResource kind, int count)
    {
        return new DbInventoryItem
        {
            Id_nb = KeepReforgeService.GetFrontierResourceInfo(kind).templateId,
            Count = count,
        };
    }
}
