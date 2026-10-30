using System;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DedicatedCrafterRetiresOnlyObsoleteFreeStarterWeaponsAndPersistsTheCleanup(bool dedicated)
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 40_000, 40_000, privLevel: (uint)ePrivLevel.GM);
        GameStaticItem table = AddWorkshopStation(region, "alchemy table", 820, 40_000, 40_000);
        GameMerchant merchant = DedicatedWorkshopMerchant(region);
        BotParty party = null;
        BotWorkshopSites.Invalidate(region);
        try
        {
            string message;
            bool spawned = dedicated
                ? AutoBotManager.TrySpawnCrafter(gm, eRealm.Albion, eCraftingSkill.Alchemy, out party, out message)
                : AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out party, out message);
            Assert.True(spawned, message);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            // Reproduce a weak race and a generator's excessive backpack load.
            bot.ChangeBaseStat(eStat.STR, (short)(60 - bot.GetBaseStat(eStat.STR)));
            string[] equipped = bot.Inventory.EquippedItems.Select(i => i.ObjectId).OrderBy(id => id).ToArray();
            DbInventoryItem spare = StarterSpare(6000);
            DbInventoryItem earned = StarterSpare(1); earned.IsTradable = true;
            DbInventoryItem crafted = StarterSpare(1); crafted.IsCrafted = true;
            DbInventoryItem locked = StarterSpare(1); locked.IsLocked = true;
            DbInventoryItem quest = StarterSpare(1); quest.IsQuestItem = true;
            DbInventoryItem valuable = StarterSpare(1); valuable.Price = 1000;
            foreach (DbInventoryItem item in new[] { spare, earned, crafted, locked, quest, valuable })
                Assert.True(bot.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item));
            bot.Inventory.UpdateInventoryWeight(); bot.UpdateEncumbrance(true);
            Assert.True(bot.IsEncumbered);
            long money = bot.GetCurrentMoney();
            Assert.Equal(dedicated ? 1 : 0, bot.RetireUnusedCrafterStarterWeapons());
            Assert.Equal(equipped, bot.Inventory.EquippedItems.Select(i => i.ObjectId).OrderBy(id => id).ToArray());
            Assert.Equal(money, bot.GetCurrentMoney());
            foreach (DbInventoryItem item in new[] { earned, crafted, locked, quest, valuable })
                Assert.Contains(item, bot.Inventory.AllItems);
            if (dedicated)
            {
                Assert.DoesNotContain(spare, bot.Inventory.AllItems);
                Assert.False(bot.IsEncumbered);
                Assert.True(bot.MaxSpeed > 0);
            }
            else Assert.Contains(spare, bot.Inventory.AllItems);

            // Old saved specialists get the same repair when loaded, without a purse refill.
            DbInventoryItem restoredSpare = StarterSpare(6000);
            Assert.True(bot.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, restoredSpare));
            string restoredSpareId = restoredSpare.ObjectId, earnedId = earned.ObjectId, name = bot.Name;
            AutoBotManager.Despawn(party, deactivate: true);
            Assert.True(AutoBotManager.TryRestore(name, out message), message);
            party = AutoBotManager.Find(name);
            bot = Assert.Single(party.Members);
            EnterWorld(bot);
            Assert.Equal(money, bot.GetCurrentMoney());
            Assert.Contains(bot.Inventory.AllItems, i => i.ObjectId == earnedId);
            Assert.Equal(!dedicated, bot.Inventory.AllItems.Any(i => i.ObjectId == restoredSpareId));
            AutoBotManager.Save(party);
            Assert.Equal(!dedicated, GameServer.Database.FindObjectByKey<DbInventoryItem>(restoredSpareId) != null);
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            table.Delete(); merchant.Delete(); BotWorkshopSites.Invalidate(region); TestWorld.RemovePlayer(gm);
        }
    }

    private static DbInventoryItem StarterSpare(int weight)
    {
        DbItemUnique template = new() {
            Name = "Obsolete generated spare", PackageID = "GENERATED_ROG",
            Object_Type = (int)eObjectType.CrushingWeapon, Item_Type = (int)eInventorySlot.RightHandWeapon,
            Level = 1, DPS_AF = 1, SPD_ABS = 30, Weight = weight, Price = 1, IsTradable = false, MaxCount = 1
        };
        Assert.True(GameServer.Database.AddObject(template));
        return GameInventoryItem.Create<DbItemUnique>(template);
    }
}
