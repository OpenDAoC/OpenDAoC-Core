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
            out eRealm resourceRealm,
            out int finalCount);

        Assert.False(exceeds);
        Assert.Equal(eRealm.None, resourceRealm);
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
            out eRealm resourceRealm,
            out int finalCount);

        Assert.True(exceeds);
        Assert.Equal(eRealm.Midgard, resourceRealm);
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
            out eRealm resourceRealm,
            out int finalCount);

        Assert.True(exceeds);
        Assert.Equal(eRealm.Albion, resourceRealm);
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
            out eRealm resourceRealm,
            out int finalCount);

        Assert.False(exceeds);
    }

    private static DbInventoryItem CreateResource(eRealm realm, int count)
    {
        return new DbInventoryItem
        {
            Id_nb = KeepReforgeService.GetFrontierResourceInfo(realm).templateId,
            Count = count,
        };
    }
}
