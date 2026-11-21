using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;
using JWT.Algorithms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Blackthorn.Bots.Tests;

#pragma warning disable xUnit1031
public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData("/mail/claim-all", true)]
    [InlineData("/market/buy", true)]
    [InlineData("/market/buy", false)]
    public void RejectedOptionalEconomyActionsDoNotAbortWorkshopOrRepeatPurchases(string rejectedPath, bool explicitRejection)
    {
        Region region = EnsureWorld();
        var previousAlgorithm = ApiHost.algorithm;
        string previousAddress = Environment.GetEnvironmentVariable("BLACKTHORN_BOT_QUEST_API_URL");
        using RSA key = RSA.Create(2048);
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        WebApplication app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        ConcurrentQueue<string> paths = new();
        DbInventoryItem offer = GameInventoryItem.Create(new DbItemTemplate
        {
            Id_nb = "optional_market_" + Guid.NewGuid().ToString("N"), Name = "Useful test ring",
            Realm = 1, Level = 1, Object_Type = (int)eObjectType.Magical, Item_Type = (int)eInventorySlot.LeftRing,
            Bonus1Type = (int)eProperty.Strength, Bonus1 = 10, Quality = 100, Price = 100, MaxCount = 1
        });
        offer.OwnerID = "another-player-forsale";
        offer.SellPrice = 100;
        app.MapMethods("/{**path}", new[] { "GET", "POST" }, async context =>
        {
            Assert.True(context.Request.Headers.ContainsKey("BT"));
            string path = context.Request.Path.Value!;
            paths.Enqueue(path);
            if (path == rejectedPath)
            {
                if (explicitRejection) await context.Response.WriteAsJsonAsync(new { success = false, claimed = 1, error = "optional action unavailable" });
                else await context.Response.WriteAsJsonAsync(new { error = "unexpected response envelope" });
            }
            else if (path == "/searchmarket") await context.Response.WriteAsJsonAsync(new { success = true, items = new[] { new { objectId = offer.ObjectId } } });
            else await context.Response.WriteAsJsonAsync(new { success = true });
        });
        GamePlayer gm = null;
        BotParty party = null;
        try
        {
            app.StartAsync().GetAwaiter().GetResult();
            ApiHost.algorithm = new RS256Algorithm(key, key);
            Environment.SetEnvironmentVariable("BLACKTHORN_BOT_QUEST_API_URL", app.Urls.Single());
            gm = TestWorld.CreatePlayer(region, 40_000, 40_000, privLevel: (uint)ePrivLevel.GM);
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out party, out string message), message);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            bot.Economy.Role = BotEconomyRole.Adventurer;
            DbInventoryItem ring = bot.Inventory.GetItem(eInventorySlot.LeftRing);
            if (ring != null) Assert.True(bot.Inventory.RemoveItem(ring));
            bot.TempProperties.SetProperty("MARKET_SEARCH_RESULTS", new List<DbInventoryItem> { offer });
            bot.AddMoney(EMoneySource.Trade, 10_000);
            long money = bot.GetCurrentMoney(), started = GameLoop.GameLoopTime;
            bot.Economy.Begin(started);
            bool continued = false;
            for (int i = 0; i < 3000 && !continued; i++)
            {
                bot.Economy.Tick(started + i * 50, canWork: true);
                string[] observed = paths.ToArray();
                int rejected = Array.IndexOf(observed, rejectedPath);
                continued = rejected >= 0 && Array.IndexOf(observed,
                    rejectedPath == "/mail/claim-all" ? "/craft/order/myOrders" : "/mail/claim-all", rejected + 1) >= 0;
                if (!bot.Economy.Busy) break;
                Thread.Sleep(2);
            }
            Assert.Equal(explicitRejection, continued);
            Assert.Equal(explicitRejection, bot.Economy.Busy);
            Assert.Equal(1, bot.Economy.Failures);
            Assert.Equal(0, bot.Economy.Purchases);
            Assert.Equal(money, bot.GetCurrentMoney());
            Assert.Equal(1, paths.Count(path => path == rejectedPath));
        }
        finally
        {
            Environment.SetEnvironmentVariable("BLACKTHORN_BOT_QUEST_API_URL", previousAddress);
            ApiHost.algorithm = previousAlgorithm;
            if (party != null) AutoBotManager.Delete(party);
            if (gm != null) TestWorld.RemovePlayer(gm);
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    [Fact]
    public void RestingInTownPreservesTheWorkshopAndItsOriginalDeadline()
    {
        Region region = EnsureWorld();
        long previousTime = GameLoop.GameLoopTime;
        GamePlayer gm = TestWorld.CreatePlayer(region, 44_000, 44_000, privLevel: (uint)ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out BotParty party, out string message), message);
        try
        {
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            bot.Economy.Role = BotEconomyRole.Crafter;
            party.QuestsEnabled = false;
            party.SetActivity(BotActivity.InTown, "test workshop rest");
            FieldInfo step = typeof(BotParty).GetField("_townStep", BindingFlags.NonPublic | BindingFlags.Instance)!;
            step.SetValue(party, 2);
            TestWorld.Tick(1000); party.ThinkLeader(bot.Brain, 50);
            long began = GameLoop.GameLoopTime;
            Assert.Equal(1, bot.Economy.VisitsStarted);
            bot.Health = bot.MaxHealth / 4;
            TestWorld.Tick(1000); party.ThinkLeader(bot.Brain, 50);
            Assert.Equal(BotActivity.Resting, party.Planner.Activity);
            TestWorld.Tick(1000); party.ThinkLeader(bot.Brain, 50);
            Assert.True(bot.Economy.Busy);
            bot.Health = bot.MaxHealth;
            TestWorld.Tick(1000); party.ThinkLeader(bot.Brain, 50);
            Assert.Equal(BotActivity.InTown, party.Planner.Activity);
            Assert.Equal(2, (int)step.GetValue(party)!);
            Assert.Equal(1, bot.Economy.VisitsStarted);
            TestWorld.SetGameLoopTime(began + BotEconomyPolicy.VisitDuration + 20_000);
            party.ThinkLeader(bot.Brain, 50);
            TestWorld.Tick(1000); party.ThinkLeader(bot.Brain, 50);
            Assert.NotEqual(BotActivity.InTown, party.Planner.Activity);
            Assert.False(bot.Economy.Busy);
            Assert.Equal(1, bot.Economy.VisitsStarted);
        }
        finally { AutoBotManager.Delete(party); TestWorld.SetGameLoopTime(previousTime); TestWorld.RemovePlayer(gm); }
    }

    [Fact]
    public void RepeatedRequestsForAnUnreachableFacilityCannotExtendItsTimeout()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 44_000, 44_000, privLevel: (uint)ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out BotParty party, out string message), message);
        GameMerchant merchant = new() { Name = "Unreachable supplier", Realm = eRealm.Albion, Level = 50, Model = 1 };
        TestWorld.AddNpc(merchant, region, gm.X + 1000, gm.Y);
        try
        {
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            long started = GameLoop.GameLoopTime;
            bot.Economy.Begin(started);
            for (int i = 0; i <= 31; i++) bot.Economy.GoTo(merchant, started + i * 1000);
            Assert.False(bot.Economy.HandleMovement(bot.Brain, 0, started + 31_001));
            Assert.False(bot.Economy.Busy);
            Assert.Equal("could not reach a workshop facility", bot.Economy.Status);
        }
        finally { merchant.Delete(); AutoBotManager.Delete(party); TestWorld.RemovePlayer(gm); }
    }

    [Fact]
    public void FinishedLeaderWaitsAtHomeWhileTheCrafterUsesTheWorkshop()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 44_000, 44_000, privLevel: (uint)ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 5, eCharacterClass.Armsman, out BotParty party, out string message), message);
        try
        {
            foreach (BotPlayer bot in party.Members) EnterWorld(bot);
            BotPlayer leader = party.Leader;
            leader.Economy.Role = BotEconomyRole.Off;
            party.Members[1].Economy.Role = BotEconomyRole.Crafter;
            party.QuestsEnabled = false;
            // Bots move from their reported packet position, as a player's client reports it.
            leader.OnPositionUpdateFromPacket(new(gm.X + 1500, gm.Y, gm.Z));
            party.SetActivity(BotActivity.InTown, "test completed shopper");
            typeof(BotParty).GetField("_townStep", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(party, 2);
            int originalX = leader.X;
            for (int i = 0; i < 10; i++) { TestWorld.Tick(50); party.ThinkLeader(leader.Brain, 50); }
            Assert.True(party.Members[1].Economy.Busy);
            Assert.True(leader.X < originalX, "the finished shopper should leave the merchant and wait toward home");
            Assert.Equal(BotActivity.InTown, party.Planner.Activity);
        }
        finally { AutoBotManager.Delete(party); TestWorld.RemovePlayer(gm); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(86_400_000)]
    public void FirstWorkshopIsDuePromptlyAfterAttachAndLaterVisitsKeepTheirCooldown(long startedAt)
    {
        Region region = EnsureWorld();
        long previousTime = GameLoop.GameLoopTime;
        var previousAlgorithm = ApiHost.algorithm;
        using RSA key = RSA.Create(2048);
        GamePlayer gm = null;
        BotParty party = null;
        try
        {
            TestWorld.SetGameLoopTime(startedAt);
            ApiHost.algorithm = new RS256Algorithm(key, key);
            gm = TestWorld.CreatePlayer(region, 40_000, 40_000, privLevel: (uint)ePrivLevel.GM);
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out party, out string message), message);
            BotPlayer bot = Assert.Single(party.Members);
            bot.AddMoney(EMoneySource.Trade, 1000);
            long due = bot.Economy.NextVisitAt;
            Assert.InRange(due - startedAt, 10_000, 60_000);
            Assert.False(bot.Economy.WantsVisit(due - 1));
            Assert.True(bot.Economy.WantsVisit(due));
            bot.Economy.Begin(due);
            Assert.Equal(1, bot.Economy.VisitsStarted);
            bot.Economy.StopVisit(due + 1000);
            Assert.InRange(bot.Economy.NextVisitAt - (due + 1000), BotEconomyPolicy.VisitInterval, BotEconomyPolicy.VisitInterval + 120_000);
            Assert.False(bot.Economy.WantsVisit(bot.Economy.NextVisitAt - 1));
            Assert.True(bot.Economy.WantsVisit(bot.Economy.NextVisitAt));
        }
        finally
        {
            TestWorld.SetGameLoopTime(previousTime);
            ApiHost.algorithm = previousAlgorithm;
            if (party != null) AutoBotManager.Delete(party);
            if (gm != null) TestWorld.RemovePlayer(gm);
        }
    }

    [Theory]
    [InlineData(BotEconomyRole.Crafter, false)]
    [InlineData(BotEconomyRole.Adventurer, false)]
    [InlineData(BotEconomyRole.Adventurer, true)]
    public void EconomyRolesUseTheLoadedIdentityAndPreserveLearnedProfessions(BotEconomyRole identityRole, bool trained)
    {
        Region region = EnsureWorld();
        string prefix = Guid.NewGuid().ToString("N");
        string id = prefix;
        for (int i = 0; BotEconomyPolicy.RoleFor(id) != identityRole; i++) id = prefix + i;
        DBBotProfile profile = new() { BotProfileId = id, Name = "Economyrole", ClassId = (int)eCharacterClass.Armsman };
        BotManager.BotSpawn spawn = new(eRealm.Albion, region.ID, 40_000, 40_000, 0, 0, 5, 0,
            region.ID, 40_000, 40_000, 0, 0);
        var records = BotManager.NewRecords(profile, spawn);
        if (trained)
        {
            records.Character.CraftingPrimarySkill = (byte)eCraftingSkill.WeaponCrafting;
            records.Character.SerializedCraftingSkills = $"{(int)eCraftingSkill.WeaponCrafting}|120;";
        }
        BotPlayer bot = BotManager.Attach(profile, null, records.Account, records.Character, newBody: !trained);
        try
        {
            Assert.Equal(id, bot.InternalID);
            Assert.Equal(trained ? BotEconomyRole.Crafter : identityRole, bot.Economy.Role);
            if (trained) Assert.Equal(eCraftingSkill.WeaponCrafting, bot.Economy.Profession);
        }
        finally { bot.QuestClient.Dispose(); TestWorld.RemovePlayer(bot); }
    }

    [Fact]
    public void AnUnreachableTrainerDoesNotBlockTheWorkshopForever()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 43_000, 42_000, privLevel: (uint)ePrivLevel.GM);
        GameTrainer trainer = new() { Name = "Trainer on another floor", Realm = eRealm.Albion, Level = 50, Model = 1 };
        TestWorld.AddNpc(trainer, region, gm.X + 200, gm.Y);
        trainer.Z = gm.Z + 1000;
        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out BotParty party, out string message), message);
        try
        {
            party.EconomyEnabled = false;
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            party.Row.LevelAtLastTown = 0;
            party.SetActivity(BotActivity.InTown, "test unreachable town service");
            for (int i = 0; i < 20 * 45 && party.Row.LevelAtLastTown == 0; i++)
            {
                // The fixture has no terrain/navmesh: keep the trainer beyond vertical reach
                // even if the straight-line movement fallback climbs toward its old position.
                trainer.Z = bot.Z + 1000;
                TestWorld.Tick(50); BotService.Instance.Tick();
            }
            Assert.Equal(5, party.Row.LevelAtLastTown);
        }
        finally { trainer.Delete(); AutoBotManager.Delete(party); TestWorld.RemovePlayer(gm); }
    }

    [Fact]
    public void RecipesBuyOnlyMissingMaterialsAndRejectCostsOutsideTheVisitBudget()
    {
        Region region = EnsureWorld();
        GamePlayer player = TestWorld.CreatePlayer(region, 40_000, 40_000);
        try
        {
            DbItemTemplate material = new() { Id_nb = "craft_material_" + Guid.NewGuid().ToString("N"), Name = "Test bars",
                Realm = 1, PackSize = 10, Price = 100, MaxCount = 200, Object_Type = (int)eObjectType.GenericItem };
            Assert.True(GameServer.Database.AddObject(material));
            DOL.GS.Scripts.StartDbCache.AddOrUpdateItemTemplates(new[] { material });
            DbInventoryItem held = GameInventoryItem.Create(material);
            held.Count = 3;
            Assert.True(player.Inventory.AddItem(eInventorySlot.FirstBackpack, held));
            BotCraftRecipe recipe = new() { id_nb = "test_product", ingredients = new()
            { new DOL.GS.GameEvents.CraftItemIngredient { id_nb = material.Id_nb, count = 5 } } };
            Assert.False(BotEconomyPolicy.TryIngredients(player, recipe, 19, out _, out _));
            Assert.True(BotEconomyPolicy.TryIngredients(player, recipe, 20, out var missing, out long cost));
            Assert.Equal(20, cost);
            Assert.Equal(2, Assert.Single(missing).count);
            Assert.Equal(3, held.Count);
            Assert.True(BotEconomyPolicy.TryIngredients(player, recipe, 120, out var bulk, out long bulkCost, 3));
            Assert.Equal(12, Assert.Single(bulk).count);
            Assert.Equal(120, bulkCost);
            Assert.False(BotEconomyPolicy.TryIngredients(player, recipe, 119, out _, out _, 3));
            Assert.Equal(3, BotEconomyPolicy.PlanBatch(player, recipe, 120, 30));
            Assert.Equal(5, BotEconomyPolicy.PlanBatch(player, recipe, 220, 30));
            Assert.Equal(2, BotEconomyPolicy.PlanBatch(player, recipe, 220, 2));
            DbItemTemplate filler = new() { Id_nb = "batch_space_" + Guid.NewGuid().ToString("N"), Name = "Backpack filler", MaxCount = 1 };
            while (player.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) > 3)
                Assert.True(player.Inventory.AddItem(player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack), GameInventoryItem.Create(filler)));
            Assert.Equal(1, BotEconomyPolicy.PlanBatch(player, recipe, 220, 30));
            recipe.ingredients[0].count = int.MaxValue;
            Assert.False(BotEconomyPolicy.TryIngredients(player, recipe, 20, out _, out _));
            Assert.False(BotEconomyPolicy.TryIngredients(player, recipe, long.MaxValue, out _, out _, 5));
        }
        finally { TestWorld.RemovePlayer(player); }
    }

    [Fact]
    public void MarketRequiresFundsAndKeepsAnAttachmentUnclaimedWhenTheBackpackIsFull()
    {
        Region region = EnsureWorld();
        GameServer.Database.RegisterDataObject(typeof(DBMail));
        GamePlayer gm = TestWorld.CreatePlayer(region, 40_000, 40_000, privLevel: (uint)ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 5, eCharacterClass.Armsman, out BotParty party, out string message), message);
        try
        {
            foreach (BotPlayer member in party.Members) EnterWorld(member);
            BotPlayer seller = party.Members[0], buyer = party.Members[1];
            DbItemTemplate template = new() { Id_nb = "mail_guard_" + Guid.NewGuid().ToString("N"), Name = "Mail guard ring",
                Realm = 1, Level = 1, Object_Type = (int)eObjectType.Magical, Item_Type = (int)eInventorySlot.LeftRing,
                IsTradable = true, Price = 100, Model = 1, MaxCount = 1 };
            Assert.True(GameServer.Database.AddObject(template));
            DbInventoryItem item = GameInventoryItem.Create(template);
            Assert.True(seller.Inventory.AddItem(eInventorySlot.FirstBackpack, item));
            seller.Inventory.SaveIntoDatabase(seller.InternalID);
            Assert.False(PlayerMarketService.List(seller, item.ObjectId, -1, out _));
            item.IsLocked = true;
            Assert.False(PlayerMarketService.List(seller, item.ObjectId, 100, out _));
            item.IsLocked = false;
            Assert.True(PlayerMarketService.List(seller, item.ObjectId, 100, out string error), error);
            Assert.True(PlayerMarketService.Unlist(seller, item.ObjectId, out error), error);
            Assert.False(PlayerMarketService.Unlist(seller, item.ObjectId, out _));
            item = seller.Inventory.AllItems.Single(owned => owned.ObjectId == item.ObjectId);
            Assert.Equal(seller.InternalID, GameServer.Database.FindObjectByKey<DbInventoryItem>(item.ObjectId).OwnerID);
            Assert.True(PlayerMarketService.List(seller, item.ObjectId, 100, out error), error);
            buyer.RemoveMoney(EMoneySink.Unknown, buyer.GetCurrentMoney());
            Assert.False(PlayerMarketService.Buy(buyer, item, 100, out _));
            Assert.Equal(0, buyer.GetCurrentMoney());
            Assert.False(PlayerMarketService.Buy(seller, item, 100, out _));
            buyer.AddMoney(EMoneySource.Trade, 1000);
            Assert.True(PlayerMarketService.Buy(buyer, item, 100, out error), error);
            eInventorySlot empty;
            while ((empty = buyer.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)) != eInventorySlot.Invalid)
                Assert.True(buyer.Inventory.AddItem(empty, GameInventoryItem.Create(template)));
            DBMail mail = Assert.Single(GameServer.Database.SelectObjects<DBMail>(DB.Column("OwnerID").IsEqualTo(buyer.InternalID)
                .And(DB.Column("IsClaimed").IsEqualTo(false))));
            long money = buyer.GetCurrentMoney();
            Assert.False(PlayerMarketService.Claim(buyer, mail, out error));
            Assert.Equal("Inventory full", error);
            Assert.False(GameServer.Database.FindObjectByKey<DBMail>(mail.ObjectId).IsClaimed);
            Assert.Equal(money, buyer.GetCurrentMoney());
            Assert.True(buyer.Inventory.RemoveItem(buyer.Inventory.GetItem(eInventorySlot.FirstBackpack)));
            Assert.True(PlayerMarketService.Claim(buyer, mail, out error), error);
            Assert.False(PlayerMarketService.Claim(buyer, mail, out _));
            Assert.Single(buyer.Inventory.AllItems, owned => owned.ObjectId == item.ObjectId);
        }
        finally { AutoBotManager.Delete(party); TestWorld.RemovePlayer(gm); }
    }

    [Fact]
    public void BotsTradeThroughRealHttpAndClaimTheirItemsAndSaleProceedsExactlyOnce()
    {
        Region region = EnsureWorld();
        GameServer.Database.RegisterDataObject(typeof(DBMail));
        GamePlayer gm = TestWorld.CreatePlayer(region, 40_000, 40_000, privLevel: (uint)ePrivLevel.GM);
        var previousAlgorithm = ApiHost.algorithm;
        int previousFee = DOL.GS.ServerProperties.Properties.MARKET_FEE_PERCENT;
        using RSA key = RSA.Create(2048);
        ApiHost.algorithm = new RS256Algorithm(key, key);
        DOL.GS.ServerProperties.Properties.MARKET_FEE_PERCENT = 10;
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        WebApplication app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        Task Serve(IAPIRouteHandler handler, HttpContext context) => handler.HandleRequest(context,
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        app.MapPost("/market/list", (HttpContext c) => Serve(new ListItemForSale(), c));
        app.MapPost("/searchmarket", (HttpContext c) => Serve(new SearchMarket(), c));
        app.MapPost("/market/buy", (HttpContext c) => Serve(new BuyItem(), c));
        app.MapPost("/mail/claim-all", (HttpContext c) => Serve(new ClaimAllMail(), c));
        BotParty party = null;
        string sellerToken = null, buyerToken = null;
        try
        {
            app.StartAsync().GetAwaiter().GetResult();
            Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 5, eCharacterClass.Armsman, out party, out string message), message);
            party.EconomyEnabled = false;
            foreach (BotPlayer member in party.Members) EnterWorld(member);
            BotPlayer seller = party.Members[0], buyer = party.Members[1];
            sellerToken = LoginRouteHandler.GetOrCreateAccessToken(seller.Client.Account, "autobot", "economy test");
            buyerToken = LoginRouteHandler.GetOrCreateAccessToken(buyer.Client.Account, "autobot", "economy test");
            BlackthornWebSocket.TokenXPlayer[sellerToken] = seller;
            BlackthornWebSocket.TokenXPlayer[buyerToken] = buyer;
            DbItemTemplate template = new() { Id_nb = "bot_market_" + Guid.NewGuid().ToString("N"), Name = "Economy test ring",
                Realm = 1, Level = 1, Object_Type = (int)eObjectType.Magical, Item_Type = (int)eInventorySlot.LeftRing,
                IsTradable = true, Price = 100, Model = 1 };
            Assert.True(GameServer.Database.AddObject(template));
            DbInventoryItem item = GameInventoryItem.Create(template);
            Assert.True(seller.Inventory.AddItem(eInventorySlot.FirstBackpack, item));
            seller.Inventory.SaveIntoDatabase(seller.InternalID);
            buyer.AddMoney(EMoneySource.Trade, 10_000);
            long buyerBefore = buyer.GetCurrentMoney(), sellerBefore = seller.GetCurrentMoney();
            using HttpClient http = new() { BaseAddress = new Uri(app.Urls.Single()) };
            JObject Request(string path, string token, object body)
            {
                using HttpRequestMessage request = new(HttpMethod.Post, path);
                request.Headers.Add("BT", token);
                request.Content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json");
                Task<HttpResponseMessage> task = http.SendAsync(request);
                for (int i = 0; !task.IsCompleted && i < 10_000; i++)
                { TestWorld.Tick(10); GameLoopService.Instance.Tick(); Thread.Sleep(1); }
                Assert.True(task.IsCompleted, "HTTP game-loop action timed out: " + path);
                using HttpResponseMessage response = task.GetAwaiter().GetResult();
                response.EnsureSuccessStatusCode();
                return JObject.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            }
            Assert.True(Request("market/list", sellerToken, new { objectId = item.ObjectId, price = 100 }) .Value<bool>("success"));
            JObject search = Request("searchmarket", buyerToken, new MarketSearchDto { searchTerm = "Economy test ring", maxLevel = 50, maxPrice = 1000 });
            Assert.True(search.Value<bool>("success"), search.ToString());
            Assert.Contains(search["items"]!, offer => (string)offer["objectId"] == item.ObjectId);
            Assert.False(Request("market/buy", buyerToken, new { objectId = item.ObjectId, price = 99 }).Value<bool>("success"));
            Assert.Equal(buyerBefore, buyer.GetCurrentMoney());
            Assert.True(Request("market/buy", buyerToken, new { objectId = item.ObjectId, price = 100 }).Value<bool>("success"));
            Assert.Equal(buyerBefore - 110, buyer.GetCurrentMoney());
            Assert.False(Request("market/buy", buyerToken, new { objectId = item.ObjectId, price = 100 }).Value<bool>("success"));
            Assert.True(Request("mail/claim-all", buyerToken, new { }).Value<bool>("success"));
            Assert.Single(buyer.Inventory.AllItems, owned => owned.ObjectId == item.ObjectId);
            Assert.True(Request("mail/claim-all", sellerToken, new { }).Value<bool>("success"));
            Assert.Equal(sellerBefore + 100, seller.GetCurrentMoney());
            Assert.True(Request("mail/claim-all", sellerToken, new { }).Value<bool>("success"));
            Assert.Equal(sellerBefore + 100, seller.GetCurrentMoney());
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().GetAwaiter().GetResult();
            if (sellerToken != null) BlackthornWebSocket.TokenXPlayer.TryRemove(sellerToken, out _);
            if (buyerToken != null) BlackthornWebSocket.TokenXPlayer.TryRemove(buyerToken, out _);
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
            ApiHost.algorithm = previousAlgorithm;
            DOL.GS.ServerProperties.Properties.MARKET_FEE_PERCENT = previousFee;
        }
    }
}
