using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class CraftOrderHelperTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void ItemMatchesOrderStats_EquipmentRequest_EnforcesMinimumQuality()
    {
        const string stats = """{"craftedItem":{"minQuality":99}}""";

        Assert.False(CraftOrderHelper.ItemMatchesOrderStats(new DbInventoryItem { Quality = 98 }, stats));
        Assert.True(CraftOrderHelper.ItemMatchesOrderStats(new DbInventoryItem { Quality = 99 }, stats));
    }

    [Theory]
    [InlineData("{}", false, eCraftingSkill.NoCrafting)]
    [InlineData("{\"requiredCraftSkill\":1}", true, eCraftingSkill.WeaponCrafting)]
    [InlineData("{\"requiredCraftSkill\":999}", false, eCraftingSkill.NoCrafting)]
    [InlineData("not json", false, eCraftingSkill.NoCrafting)]
    public void TryGetRequiredCraftSkill_ParsesOnlyValidSkills(string stats, bool expected, eCraftingSkill expectedSkill)
    {
        Assert.Equal(expected, CraftOrderHelper.TryGetRequiredCraftSkill(stats, out eCraftingSkill actual));
        Assert.Equal(expectedSkill, actual);
    }

    [Fact]
    public void IsVisibleForCraftSkill_KeepsLegacyOrdersAndFiltersTaggedOrders()
    {
        Assert.True(CraftOrderHelper.IsVisibleForCraftSkill("{}", eCraftingSkill.Tailoring));
        Assert.True(CraftOrderHelper.IsVisibleForCraftSkill("{\"requiredCraftSkill\":1}", eCraftingSkill.WeaponCrafting));
        Assert.False(CraftOrderHelper.IsVisibleForCraftSkill("{\"requiredCraftSkill\":1}", eCraftingSkill.Tailoring));
    }
}
