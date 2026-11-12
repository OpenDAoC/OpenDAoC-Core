using Blackthorn.GS;
using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;

namespace Blackthorn.UnitTests;

[CollectionDefinition("Gear command loot cache", DisableParallelization = true)]
public sealed class GearMeCommandCollection { }

[Collection("Gear command loot cache")]
public sealed class GearMeCommandTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eRealm.Albion, eCharacterClass.Wizard, eRace.Briton)]
    [InlineData(eRealm.Midgard, eCharacterClass.Spiritmaster, eRace.Norseman)]
    [InlineData(eRealm.Hibernia, eCharacterClass.Eldritch, eRace.Celt)]
    public void GearMe_SkipsForeignArmorBeforeReservingSlot_AndKeepsSharedItems(
        eRealm realm, eCharacterClass characterClass, eRace race)
    {
        GameClient client = new(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "gearme-test", PrivLevel = (uint)ePrivLevel.Admin, Language = "EN", Characters = [] }
        };
        BTPlayer player = new(client, new DbCoreCharacter
        {
            Name = "GearTest", Level = 40, Class = (int)characterClass, Race = (int)race, Realm = (int)realm
        });
        client.Player = player;
        Assert.True(player.SetCharacterClass((int)characterClass));

        List<LootListSetItem> candidates = [];
        // Foreign cloth is also class-compatible, and must not claim the torso slot.
        foreach (eRealm otherRealm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
        {
            if (otherRealm != realm)
                candidates.Add(new LootListSetItem { Item = Armor(otherRealm) });
        }
        DbItemTemplate ownArmor = Armor(realm);
        candidates.Add(new LootListSetItem { Item = ownArmor });
        candidates.Add(new LootListSetItem { Item = Armor(realm) });
        DbItemTemplate sharedJewel = new()
        {
            Id_nb = "shared-jewel", Name = "Shared jewel", Realm = (int)eRealm.None,
            Object_Type = (int)eObjectType.Magical, Item_Type = (int)eInventorySlot.Jewelry,
            Level = 43, Utility = 50, MaxCount = 1, PackSize = 1
        };
        candidates.Add(new LootListSetItem { Item = sharedJewel });

        Dictionary<string, LootListSet> sets = LootGeneratorTemplateSets.GetAllSets();
        Dictionary<string, LootListSet> savedSets = new(sets);
        try
        {
            sets.Clear();
            sets.Add("gearme-regression", new LootListSet { Items = candidates });

            new testcommandhandler().OnCommand(client, ["/test", "gearme"]);

            ICollection<DbInventoryItem> granted = player.Inventory.GetItemRange(
                eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            Assert.Equal(2, granted.Count);
            Assert.Contains(granted, item => item.Id_nb == ownArmor.Id_nb && item.Realm == (int)realm);
            Assert.Contains(granted, item => item.Id_nb == sharedJewel.Id_nb);
        }
        finally
        {
            sets.Clear();
            foreach (var entry in savedSets)
                sets.Add(entry.Key, entry.Value);
        }
    }

    private static DbItemTemplate Armor(eRealm realm) => new()
    {
        Id_nb = $"cloth-{realm}", Name = $"{realm} cloth", Realm = (int)realm,
        Object_Type = (int)eObjectType.Cloth, Item_Type = (int)eInventorySlot.TorsoArmor,
        Level = 43, Utility = 50, MaxCount = 1, PackSize = 1
    };
}
