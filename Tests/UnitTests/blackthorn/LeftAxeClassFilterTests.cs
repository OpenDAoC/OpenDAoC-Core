using DOL.Database;
using DOL.GS;
using System.Reflection;

namespace Blackthorn.UnitTests;

public sealed class LeftAxeClassFilterTests
{
    [Theory]
    [InlineData(eCharacterClass.Warrior, true)]
    [InlineData(eCharacterClass.Skald, true)]
    [InlineData(eCharacterClass.Savage, true)]
    [InlineData(eCharacterClass.Berserker, true)]
    [InlineData(eCharacterClass.Shadowblade, true)]
    [InlineData(eCharacterClass.Shaman, false)]
    [InlineData(eCharacterClass.Healer, false)]
    public void MainHandSearchAcceptsLeftAxesForAxeClasses(eCharacterClass characterClass, bool expected)
    {
        var item = new ItemDatabaseItem(new DbItemTemplate
        {
            Id_nb = "test_left_axe",
            Name = "Test left axe",
            Object_Type = (int)eObjectType.LeftAxe,
            Item_Type = (int)eInventorySlot.LeftHandWeapon,
            Hand = 2,
            Level = 50
        });
        item.MobsThatDrop.Add(new MobThatDropItem { Name = "Test drop source" });

        // Supply realm explicitly to avoid bootstrapping the script registry.
        MethodInfo classFilter = typeof(BTUtils).GetMethod("IsItemGoodForRealmClass",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        bool usable = (bool)classFilter.Invoke(null, [eRealm.Midgard, characterClass, 50, item])!;

        var search = new MarketSearch.SearchData
        {
            btItemType = (int)eInventorySlot.RightHandWeapon,
            btObjectType = (int)eObjectType.LeftAxe,
            levelMax = -1
        };
        MethodInfo applyFilters = typeof(ItemDatabaseSearch).GetMethod("ApplyFilters",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var results = (IEnumerable<ItemDatabaseItem>)applyFilters.Invoke(
            new ItemDatabaseSearch(null!), [null, new List<ItemDatabaseItem> { item }, search])!;

        Assert.Single(results);
        Assert.Equal(expected, usable);
    }
}
