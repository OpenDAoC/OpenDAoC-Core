using DOL.Database;
using DOL.GS;
using System.Reflection;

namespace Blackthorn.UnitTests;

public sealed class ItemDatabaseSlotFilterTests
{
    [Theory]
    [InlineData(eInventorySlot.LeftBracer, eInventorySlot.LeftBracer, eInventorySlot.RightBracer)]
    [InlineData(eInventorySlot.RightBracer, eInventorySlot.LeftBracer, eInventorySlot.RightBracer)]
    [InlineData(eInventorySlot.LeftRing, eInventorySlot.LeftRing, eInventorySlot.RightRing)]
    [InlineData(eInventorySlot.RightRing, eInventorySlot.LeftRing, eInventorySlot.RightRing)]
    [InlineData(eInventorySlot.Neck, eInventorySlot.Neck)]
    [InlineData(eInventorySlot.Cloak, eInventorySlot.Cloak)]
    [InlineData((eInventorySlot)0, eInventorySlot.LeftBracer, eInventorySlot.RightBracer,
        eInventorySlot.LeftRing, eInventorySlot.RightRing, eInventorySlot.Neck, eInventorySlot.Cloak)]
    public void SlotSearch_ReturnsOnlyCompatibleJewelry(eInventorySlot requestedSlot, params eInventorySlot[] expectedSlots)
    {
        eInventorySlot[] slots =
        [
            eInventorySlot.LeftBracer, eInventorySlot.RightBracer,
            eInventorySlot.LeftRing, eInventorySlot.RightRing,
            eInventorySlot.Neck, eInventorySlot.Cloak
        ];
        var items = new List<ItemDatabaseItem>();
        foreach (eInventorySlot slot in slots)
        {
            var item = new ItemDatabaseItem(new DbItemTemplate
            {
                Id_nb = slot.ToString(),
                Name = slot.ToString(),
                Item_Type = (int)slot,
                Object_Type = (int)eObjectType.Magical,
                Level = 50
            });
            item.MobsThatDrop.Add(new MobThatDropItem { Name = "Test drop source" });
            items.Add(item);
        }

        var search = new MarketSearch.SearchData
        {
            btItemType = (int)requestedSlot,
            btObjectType = (int)eObjectType.Magical,
            levelMax = -1
        };
        // Exercise the full filter pipeline without initializing live NPC/loot caches.
        MethodInfo applyFilters = typeof(ItemDatabaseSearch).GetMethod("ApplyFilters", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var results = (IEnumerable<ItemDatabaseItem>)applyFilters.Invoke(new ItemDatabaseSearch(null!), [null, items, search])!;

        Assert.Equal(expectedSlots.Select(slot => (int)slot), results.Select(item => item.Item_Type));
    }
}
