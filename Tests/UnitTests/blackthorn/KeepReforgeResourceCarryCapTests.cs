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
            out int finalCount,
            carryCap: 5);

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
            out int finalCount,
            carryCap: 5);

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
            out int finalCount,
            carryCap: 5);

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
            out int finalCount,
            carryCap: 5);

        Assert.False(exceeds);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void WouldExceedFrontierResourceCarryCap_NeverLimitsVeilDust()
    {
        DbInventoryItem carried = CreateResource(EFrontierResource.VeilDust, 90);
        DbInventoryItem incoming = CreateResource(EFrontierResource.VeilDust, 50);

        bool exceeds = KeepReforgeService.WouldExceedFrontierResourceCarryCap(
            new[] { carried },
            Enumerable.Empty<DbInventoryItem>(),
            new[] { incoming },
            out EFrontierResource resource,
            out int finalCount,
            carryCap: 5);

        Assert.False(exceeds);
        Assert.Equal(EFrontierResource.None, resource);
        Assert.Equal(0, finalCount);
        Assert.False(KeepReforgeService.IsCarryCapped(EFrontierResource.VeilDust));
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

    [Theory]
    [InlineData("ancient_lich_tooth", 1, false)]
    [InlineData("frontier_celtic_lumber", 10, false)]
    [InlineData("frontier_celtic_lumber", 11, true)]
    [InlineData("frontier_runic_ore", 1, true)]
    public void ReducedCap_OnlyChecksIncomingResourceKinds(string incomingId, int count, bool expected)
    {
        bool exceeds = KeepReforgeService.WouldExceedFrontierResourceCarryCap(
            new[] { CreateResource(eRealm.Midgard, 20) },
            Array.Empty<DbInventoryItem>(),
            new[] { new DbInventoryItem { Id_nb = incomingId, Count = count } },
            out EFrontierResource resource, out int finalCount, carryCap: 10);

        Assert.Equal(expected, exceeds);
        Assert.Equal(expected ? KeepReforgeService.GetFrontierResourceKind(incomingId) : EFrontierResource.None, resource);
        Assert.Equal(expected ? (incomingId == "frontier_runic_ore" ? 20 + count : count) : 0, finalCount);
    }

    [Fact]
    public void ReducedCap_AllowsGivingAwayResourcesWhileStillAboveCap()
    {
        var outgoing = CreateResource(eRealm.Midgard, 1);
        Assert.False(KeepReforgeService.WouldExceedFrontierResourceCarryCap(
            new[] { CreateResource(eRealm.Midgard, 19), outgoing }, new[] { outgoing },
            Array.Empty<DbInventoryItem>(), out _, out _, carryCap: 10));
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
