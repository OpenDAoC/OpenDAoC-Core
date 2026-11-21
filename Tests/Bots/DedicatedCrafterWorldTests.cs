using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.Bots;
using DOL.GS.Commands;
using DOL.GS.GameEvents;
using DOL.GS.Scripts;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void DedicatedCrafterStartsAtARealStationAndRestoresItsProfessionAndSpentMoney()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 10_000, 10_000, privLevel: (uint)ePrivLevel.GM);
        GameStaticItem forge = AddWorkshopStation(region, "forge", 478, 40_000, 40_000);
        GameMerchant merchant = DedicatedWorkshopMerchant(region);
        BotParty party = null;
        BotWorkshopSites.Invalidate(region);
        try
        {
            Assert.True(AutoBotManager.TrySpawnCrafter(gm, eRealm.Albion, eCraftingSkill.WeaponCrafting, out party, out string message), message);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            Assert.True(party.IsDedicatedCrafter);
            Assert.Equal(BotPartyKind.Crafter, party.Kind);
            Assert.Equal(forge.X, bot.X);
            Assert.Equal(forge.Y, bot.Y);
            Assert.Equal(BotEconomyRole.Crafter, bot.Economy.Role);
            Assert.Equal(eCraftingSkill.WeaponCrafting, bot.Economy.Profession);
            Assert.False(party.QuestsEnabled);
            Assert.False(party.TrialsEnabled);
            Assert.Equal(Money.GetMoney(0, 100, 0, 0, 0), bot.GetCurrentMoney());

            bot.RemoveMoney(EMoneySink.Unknown, Money.GetMoney(0, 1, 0, 0, 0));
            string name = bot.Name;
            AutoBotManager.Despawn(party, deactivate: true);
            Assert.True(AutoBotManager.TryRestore(name, out message), message);
            party = AutoBotManager.Find(name);
            bot = Assert.Single(party.Members);
            EnterWorld(bot);
            Assert.True(party.IsDedicatedCrafter);
            Assert.Equal(BotEconomyRole.Crafter, bot.Economy.Role);
            Assert.Equal(eCraftingSkill.WeaponCrafting, bot.Economy.Profession);
            Assert.Equal(Money.GetMoney(0, 99, 0, 0, 0), bot.GetCurrentMoney());
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            forge.Delete(); merchant.Delete(); BotWorkshopSites.Invalidate(region); TestWorld.RemovePlayer(gm);
        }
    }

    [Fact]
    public void DedicatedCrafterRepeatsLongWorkshopCyclesWithoutHuntingOrJoining()
    {
        Region region = EnsureWorld();
        long previousTime = GameLoop.GameLoopTime;
        var previousAlgorithm = ApiHost.algorithm;
        ApiHost.algorithm = null; // Hold API work while advancing the planner's clock.
        GamePlayer gm = TestWorld.CreatePlayer(region, 10_000, 10_000, privLevel: (uint)ePrivLevel.GM);
        GameStaticItem forge = AddWorkshopStation(region, "forge", 478, 40_000, 40_000);
        GameMerchant merchant = DedicatedWorkshopMerchant(region);
        BotParty party = null, ordinary = null;
        BotWorkshopSites.Invalidate(region);
        try
        {
            Assert.True(AutoBotManager.TrySpawnCrafter(gm, eRealm.Albion, eCraftingSkill.Tailoring, out party, out string message), message);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            party.ThinkLeader(bot.Brain, 50);
            Assert.Equal(1, bot.Economy.VisitsStarted);
            TestWorld.Tick((int)BotEconomyPolicy.VisitDuration + 10_000);
            party.ThinkLeader(bot.Brain, 50);
            Assert.True(bot.Economy.Busy);
            Assert.Equal(BotActivity.InTown, party.Planner.Activity);
            Assert.False(party.IsPuller(bot));
            Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 5, null, out ordinary, out message), message);
            foreach (BotPlayer member in ordinary.Members) EnterWorld(member);
            Assert.False(AutoBotManager.Join(party, ordinary));
            Assert.False(AutoBotManager.Join(ordinary, party));

            TestWorld.Tick((int)BotEconomyPolicy.DedicatedCycleDuration);
            party.ThinkLeader(bot.Brain, 50);
            Assert.False(bot.Economy.Busy);
            TestWorld.Tick((int)BotEconomyPolicy.DedicatedRetryDelay + 1000);
            party.ThinkLeader(bot.Brain, 50);
            Assert.Equal(2, bot.Economy.VisitsStarted);
            Assert.Equal(BotActivity.InTown, party.Planner.Activity);
            party.Paused = true;
            TestWorld.Tick((int)BotEconomyPolicy.DedicatedCycleDuration + 10_000);
            party.ThinkLeader(bot.Brain, 50);
            Assert.Equal(2, bot.Economy.VisitsStarted);
            Assert.False(party.QuestsEnabled);
            Assert.False(party.TrialsEnabled);
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            if (ordinary != null) AutoBotManager.Delete(ordinary);
            forge.Delete(); merchant.Delete(); BotWorkshopSites.Invalidate(region); TestWorld.RemovePlayer(gm);
            ApiHost.algorithm = previousAlgorithm;
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    [Fact]
    public void DedicatedCrafterCommandCreatesIndividuallyFundedSpecialistsAndRejectsInvalidCounts()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 10_000, 10_000, privLevel: (uint)ePrivLevel.GM);
        GameStaticItem table = AddWorkshopStation(region, "alchemy table", 820, 40_000, 40_000);
        GameMerchant merchant = DedicatedWorkshopMerchant(region);
        HashSet<string> before = AutoBotManager.Parties.Select(p => p.Id).ToHashSet();
        BotWorkshopSites.Invalidate(region);
        try
        {
            AutoBotCommandHandler command = new();
            command.OnCommand(gm.Client, new[] { "&autobot", "spawn", "crafter", "alchemy", "albion", "2" });
            BotParty[] created = AutoBotManager.Parties.Where(p => !before.Contains(p.Id)).ToArray();
            Assert.Equal(2, created.Length);
            foreach (BotParty party in created)
            {
                BotPlayer bot = Assert.Single(party.Members);
                Assert.True(party.IsDedicatedCrafter);
                Assert.Equal(eCraftingSkill.Alchemy, bot.Economy.Profession);
                Assert.Equal(Money.GetMoney(0, 100, 0, 0, 0), bot.GetCurrentMoney());
            }
            command.OnCommand(gm.Client, new[] { "&autobot", "spawn", "crafter", "alchemy", "albion", "51" });
            Assert.Equal(2, AutoBotManager.Parties.Count(p => !before.Contains(p.Id)));
            Assert.False(AutoBotManager.TrySpawnCrafter(gm, eRealm.Albion, eCraftingSkill.WeaponCrafting, out _, out _));
            Assert.Equal(2, AutoBotManager.Parties.Count(p => !before.Contains(p.Id)));
        }
        finally
        {
            foreach (BotParty party in AutoBotManager.Parties.Where(p => !before.Contains(p.Id)).ToArray()) AutoBotManager.Delete(party);
            table.Delete(); merchant.Delete(); BotWorkshopSites.Invalidate(region); TestWorld.RemovePlayer(gm);
        }
    }

    [Fact]
    public void DedicatedCraftingBatchesLeaveCapacityForIngredientsAndFinishedStock()
    {
        Region region = EnsureWorld();
        GamePlayer player = TestWorld.CreatePlayer(region, 40_000, 40_000);
        try
        {
            player.ChangeBaseStat(eStat.STR, (short)(100 - player.GetBaseStat(eStat.STR)));
            int capacity = player.MaxCarryingCapacity;
            Assert.True(capacity > 0);
            DbItemTemplate material = new() { Id_nb = "dedicated_bars_" + Guid.NewGuid().ToString("N"),
                Name = "Heavy test bars", Weight = capacity, Price = 1, PackSize = 1, MaxCount = 200 };
            DbItemTemplate product = new() { Id_nb = "dedicated_product_" + Guid.NewGuid().ToString("N"),
                Name = "Heavy crafted product", Weight = capacity * 10 / 3, PackSize = 1, MaxCount = 1 };
            StartDbCache.AddOrUpdateItemTemplates(new[] { material, product });
            BotCraftRecipe recipe = new() { id_nb = product.Id_nb, ingredients = new()
                { new CraftItemIngredient { id_nb = material.Id_nb, count = 1 } } };
            Assert.Equal(5, BotEconomyPolicy.PlanBatch(player, recipe, 100, 100));
            Assert.Equal(2, BotEconomyPolicy.PlanBatch(player, recipe, 100, 100, keepMobile: true));

            // Plenty of backpack slots does not make an overloaded character mobile.
            DbInventoryItem load = GameInventoryItem.Create(new DbItemTemplate
                { Id_nb = "overweight_" + Guid.NewGuid().ToString("N"), Weight = capacity * 10 + 100, MaxCount = 1 });
            Assert.True(player.Inventory.AddItem(eInventorySlot.FirstBackpack, load));
            player.Inventory.UpdateInventoryWeight(); player.UpdateEncumbrance(true);
            Assert.True(player.IsEncumbered);
            Assert.True(player.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) > 20);
            Assert.Equal(0, BotEconomyPolicy.PlanBatch(player, recipe, 100, 100, keepMobile: true));
            Assert.True(player.Inventory.RemoveItem(load));
            player.Inventory.UpdateInventoryWeight();
            Assert.Equal(2, BotEconomyPolicy.PlanBatch(player, recipe, 100, 100, keepMobile: true));

            // Native material reductions and output pack counts both affect capacity.
            material.PackageID = "CRAFTING_MATERIAL";
            product.PackSize = 3;
            Assert.Equal(0, BotEconomyPolicy.PlanBatch(player, recipe, 100, 100, keepMobile: true));
        }
        finally { TestWorld.RemovePlayer(player); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyDedicatedBlockedBatchesSellExcessInputsWhileKeepingLockedItems(bool dedicated)
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 40_000, 40_000, privLevel: (uint)ePrivLevel.GM);
        GameStaticItem forge = AddWorkshopStation(region, "forge", 478, 40_000, 40_000);
        GameMerchant merchant = DedicatedWorkshopMerchant(region);
        BotParty party = null;
        BotWorkshopSites.Invalidate(region);
        try
        {
            string message;
            bool spawned = dedicated
                ? AutoBotManager.TrySpawnCrafter(gm, eRealm.Albion, eCraftingSkill.WeaponCrafting, out party, out message)
                : AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out party, out message);
            Assert.True(spawned, message);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            foreach (DbInventoryItem item in bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).ToArray())
                Assert.True(bot.Inventory.RemoveItem(item));
            DbItemTemplate material = new() { Id_nb = "excess_input_" + Guid.NewGuid().ToString("N"),
                Name = "Excess bars", Price = 1000, MaxCount = 200, PackSize = 1, IsTradable = true };
            DbInventoryItem held = GameInventoryItem.Create(material);
            held.Count = 10;
            DbInventoryItem locked = GameInventoryItem.Create(material);
            locked.IsLocked = true;
            Assert.True(bot.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, held));
            Assert.True(bot.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, locked));
            BotEconomy economy = bot.Economy;
            ((HashSet<string>)typeof(BotEconomy).GetField("_ingredientIds", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(economy)!).Add(material.Id_nb);
            long now = GameLoop.GameLoopTime;
            economy.Begin(now);
            typeof(BotEconomy).GetField("_dedicatedCleanupAttempted", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(economy, true);
            FieldInfo step = typeof(BotEconomy).GetField("_step", BindingFlags.NonPublic | BindingFlags.Instance)!;
            step.SetValue(economy, Enum.Parse(step.FieldType, "Sell"));
            long money = bot.GetCurrentMoney();
            economy.Tick(now + 5000, canWork: true);
            Assert.Contains(locked, bot.Inventory.AllItems);
            if (dedicated)
            {
                Assert.DoesNotContain(held, bot.Inventory.AllItems);
                Assert.True(bot.GetCurrentMoney() > money);
            }
            else
            {
                Assert.Contains(held, bot.Inventory.AllItems);
                Assert.Equal(money, bot.GetCurrentMoney());
            }
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            forge.Delete(); merchant.Delete(); BotWorkshopSites.Invalidate(region); TestWorld.RemovePlayer(gm);
        }
    }

    private static GameMerchant DedicatedWorkshopMerchant(Region region)
    {
        // Publish a valid empty trade list: the shared map updater can inspect
        // this merchant while native crafting callbacks run.
        GameServer.Database.RegisterDataObject(typeof(DbMerchantItem));
        MerchantTradeItems trade = new(string.Empty);
        trade.LoadMerchantData();
        GameMerchant merchant = new() { Name = "Dedicated workshop supplier", Model = 1, Level = 50,
            Realm = eRealm.Albion, TradeItems = trade };
        TestWorld.AddNpc(merchant, region, 40_100, 40_000);
        return merchant;
    }
}
