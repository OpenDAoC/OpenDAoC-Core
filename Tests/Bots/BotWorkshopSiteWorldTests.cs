using System;
using System.Numerics;
using System.Reflection;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void RemoteCraftingTownRoutesToLoadedToolsAndFriendlyMerchantWithoutChangingHome()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 10_000, 10_000, privLevel: (uint)ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 5, eCharacterClass.Armsman, out BotParty party, out string message), message);
        GameStaticItem forge = AddWorkshopStation(region, "forge", 478, 40_000, 40_000);
        GameStaticItem table = AddWorkshopStation(region, "alchemy table", 820, 40_300, 40_000);
        GameMerchant merchant = new() { Name = "Workshop merchant", Model = 1, Level = 50, Realm = eRealm.Albion, TradeItems = new MerchantTradeItems(string.Empty) };
        TestWorld.AddNpc(merchant, region, 40_100, 40_000);
        BotWorkshopSites.Invalidate(region);
        try
        {
            foreach (BotPlayer bot in party.Members) { EnterWorld(bot); bot.Economy.Role = BotEconomyRole.Crafter; }
            party.Members[0].Economy.PreferredProfession = eCraftingSkill.WeaponCrafting;
            party.Members[1].Economy.PreferredProfession = eCraftingSkill.Alchemy;
            WorldPoint home = party.Town;
            long now = GameLoop.GameLoopTime;
            Assert.False(BotWorkshopSites.Covers(region, home.Position, 1 | 4, eRealm.Albion, now));
            WorldPoint? chosen = BotWorkshopSites.Choose(party.Leader, party.Members, home, now);
            Assert.True(chosen.HasValue);
            Assert.True(BotWorkshopSites.Covers(region, chosen.Value.Position, 1 | 4, eRealm.Albion, now));
            party.SetActivity(BotActivity.TravellingToTown, "test missing local stations");
            Assert.Equal(home, party.Town);
            Assert.Equal(chosen.Value, party.TownDestination);
            party.SetActivity(BotActivity.InTown, "test workshop arrival");
            var finder = typeof(BotParty).GetMethod("FindTownNpc", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Assert.Same(merchant, finder.Invoke(party, new object[] { party.Leader, typeof(GameMerchant) }));

            WorldPoint suitableHome = new(region.ID, new Vector3(40_100, 40_000, 0));
            Assert.Null(BotWorkshopSites.Choose(party.Leader, party.Members, suitableHome, now));
            merchant.Realm = eRealm.Midgard;
            Assert.Null(BotWorkshopSites.Find(region, home.Position, 1 | 4, eRealm.Albion, now));
            merchant.Realm = eRealm.Albion;
            table.Delete();
            Assert.Null(BotWorkshopSites.Find(region, home.Position, 1 | 4, eRealm.Albion, now));
            merchant.Delete();
            Assert.Null(BotWorkshopSites.Find(region, home.Position, 1, eRealm.Albion, now));
        }
        finally
        {
            forge.Delete(); table.Delete(); merchant.Delete(); BotWorkshopSites.Invalidate(region);
            AutoBotManager.Delete(party); TestWorld.RemovePlayer(gm);
        }
    }

    [Fact]
    public void MissingStationOutcomeSurvivesThePartyLeavingTown()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 10_000, 10_000, privLevel: (uint)ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out BotParty party, out string message), message);
        try
        {
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            bot.Economy.Begin(GameLoop.GameLoopTime);
            typeof(BotEconomy).GetField("_recipe", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(bot.Economy,
                new BotCraftRecipe { id_nb = "missing_station_product", ingredients = new() });
            Assert.False(bot.Economy.AtStation(eCraftingSkill.WeaponCrafting, GameLoop.GameLoopTime));
            Assert.Equal(1, bot.Economy.MissingStations);
            long next = bot.Economy.NextVisitAt;
            bot.Economy.StopVisit(GameLoop.GameLoopTime + 60_000);
            Assert.Equal("no nearby crafting station", bot.Economy.LastVisitResult);
            Assert.Equal("no nearby crafting station", bot.Economy.Status);
            Assert.Equal(next, bot.Economy.NextVisitAt);
            Assert.Equal(0, bot.Economy.VisitsInterrupted);
        }
        finally { AutoBotManager.Delete(party); TestWorld.RemovePlayer(gm); }
    }

    [Fact]
    public void CompletedVisitKeepsItsOutcomeAndCooldownAfterGroupDeparture()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 10_000, 10_000, privLevel: (uint)ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out BotParty party, out string message), message);
        try
        {
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            long started = GameLoop.GameLoopTime;
            bot.Economy.Begin(started);
            bot.Economy.Tick(started + BotEconomyPolicy.VisitDuration + 1, canWork: true);
            Assert.Equal(1, bot.Economy.VisitsCompleted);
            long next = bot.Economy.NextVisitAt;
            bot.Economy.StopVisit(started + BotEconomyPolicy.VisitDuration + 60_000);
            Assert.Equal("workshop time budget reached", bot.Economy.LastVisitResult);
            Assert.Equal(next, bot.Economy.NextVisitAt);
            Assert.Equal(0, bot.Economy.VisitsInterrupted);
        }
        finally { AutoBotManager.Delete(party); TestWorld.RemovePlayer(gm); }
    }

    private static GameStaticItem AddWorkshopStation(Region region, string name, ushort model, int x, int y)
    {
        GameStaticItem station = new() { Name = name, Model = model, CurrentRegion = region, X = x, Y = y, Z = 0 };
        Assert.True(station.AddToWorld());
        return station;
    }
}
