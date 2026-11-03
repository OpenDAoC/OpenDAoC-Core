using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.Bots;
using DOL.GS.GameEvents;
using DOL.GS.Scripts;
using DOL.GS.Tests.Integration;
using JWT.Algorithms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace Blackthorn.Bots.Tests;

#pragma warning disable xUnit1031
public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData(521, eCraftingSkill.LeatherCrafting)]
    [InlineData(519, eCraftingSkill.MetalWorking)]
    [InlineData(520, eCraftingSkill.WoodWorking)]
    [InlineData(522, eCraftingSkill.ClothWorking)]
    [InlineData(537, eCraftingSkill.ClothWorking)]
    public void NativeSecondaryRequirementsAreSilentForPlanningAndRespectTheExactThreshold(ushort model, eCraftingSkill secondary)
    {
        Region region = EnsureWorld();
        GameServer.Database.RegisterDataObject(typeof(DbCraftedItem));
        GameServer.Database.RegisterDataObject(typeof(DbCraftedXItem));
        CraftingMgr.Init();
        GamePlayer player = TestWorld.CreatePlayer(region, 40_000, 40_000);
        try
        {
            player.AddCraftingSkill(secondary, 54);
            DbItemTemplate material = new() { Model = model, Name = "Required test material" };
            Recipe recipe = new(new DbItemTemplate { Object_Type = (int)eObjectType.CrushingWeapon },
                new List<Ingredient> { new(1, material) }, eCraftingSkill.WeaponCrafting, 115, true);
            WeaponCrafting handler = new();
            int messages = TestWorld.Messages(player).Count;
            Assert.True(handler.TryGetMissingSecondarySkill(player, recipe, out eCraftingSkill missing, out int minimum, out DbItemTemplate required));
            Assert.Equal(secondary, missing); Assert.Equal(55, minimum); Assert.Same(material, required);
            Assert.Equal(messages, TestWorld.Messages(player).Count);
            Assert.False(handler.CheckSecondCraftingSkillRequirement(player, recipe));
            player.ChangeCraftingSkill(secondary, 55);
            Assert.False(handler.TryGetMissingSecondarySkill(player, recipe, out _, out _, out _));
            Assert.True(handler.CheckSecondCraftingSkillRequirement(player, recipe));
        }
        finally { TestWorld.RemovePlayer(player); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WeaponcrafterTrainsThroughRealCraftQueuesThenResumesWeaponsWithoutRetryingARefusedRecipe(bool refuseFirstTrainingRecipe)
    {
        Region region = EnsureWorld();
        var previousAlgorithm = ApiHost.algorithm;
        string previousAddress = Environment.GetEnvironmentVariable("BLACKTHORN_BOT_QUEST_API_URL");
        long previousTime = GameLoop.GameLoopTime;
        using RSA key = RSA.Create(2048);
        GameServer.Database.RegisterDataObject(typeof(DbCraftedItem));
        GameServer.Database.RegisterDataObject(typeof(DbCraftedXItem));
        CraftingMgr.Init();
        string prefix = "secondary_" + Guid.NewGuid().ToString("N");
        DbItemTemplate material = new() { Id_nb = prefix + "_leather", Name = prefix + " leather", Model = 521,
            Level = 1, Price = 1, MaxCount = 1000, PackSize = 1, IsTradable = true };
        DbItemTemplate weapon = new() { Id_nb = prefix + "_weapon", Name = prefix + " weapon", Realm = 1,
            Object_Type = (int)eObjectType.CrushingWeapon, Item_Type = (int)eInventorySlot.RightHandWeapon,
            Level = 1, Price = 1, MaxCount = 1, PackSize = 1, IsTradable = true };
        DbItemTemplate training = new() { Id_nb = prefix + "_pouch", Name = prefix + " pouch", Realm = 1,
            Level = 1, Price = 1, MaxCount = 1000, PackSize = 1, IsTradable = true };
        DbItemTemplate alternate = new(training) { Id_nb = prefix + "_crop", Name = prefix + " crop" };
        foreach (DbItemTemplate item in new[] { material, weapon, training, alternate }) Assert.True(GameServer.Database.AddObject(item));
        StartDbCache.AddOrUpdateItemTemplates(new[] { material, weapon, training, alternate });
        int firstId = refuseFirstTrainingRecipe ? 65005 : 65001;
        var definitions = new[] {
            new DbCraftedItem { AllowAdd = true, CraftedItemID = firstId.ToString(), Id_nb = weapon.Id_nb, CraftingLevel = 115, CraftingSkillType = 1, MakeTemplated = true },
            new DbCraftedItem { AllowAdd = true, CraftedItemID = (firstId+1).ToString(), Id_nb = training.Id_nb, CraftingLevel = 55, CraftingSkillType = 7, MakeTemplated = true },
            new DbCraftedItem { AllowAdd = true, CraftedItemID = (firstId+2).ToString(), Id_nb = alternate.Id_nb, CraftingLevel = 56, CraftingSkillType = 7, MakeTemplated = true }
        };
        foreach (DbCraftedItem definition in definitions)
        {
            Assert.True(GameServer.Database.AddObject(definition));
            Assert.True(GameServer.Database.AddObject(new DbCraftedXItem { AllowAdd = true, CraftedItemId_nb = definition.Id_nb, IngredientId_nb = material.Id_nb, Count = 1 }));
            DumpCraftingData.CraftedItemsCache[definition.Id_nb + "_" + definition.CraftingSkillType] = definition;
        }
        RecipeDB.ReloadCraftedItemCache();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(); builder.Logging.ClearProviders();
        WebApplication app = builder.Build(); app.Urls.Add("http://127.0.0.1:0");
        ConcurrentQueue<int> catalogs = new(); ConcurrentQueue<string> queues = new();
        Task Serve(CraftQueue handler, HttpContext c) => handler.HandleRequest(c, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        app.MapPost("/craft/recipes", async c => {
            JObject request = JObject.Parse(await new System.IO.StreamReader(c.Request.Body).ReadToEndAsync());
            int skill = request.Value<int>("type"); catalogs.Enqueue(skill);
            var recipes = definitions.Where(d => d.CraftingSkillType == skill).Select(d => new {
                id_nb = d.Id_nb, name = d.Id_nb, skill = d.CraftingLevel,
                ingredients = new[] { new { id_nb = material.Id_nb, count = 1 } }
            }).ToArray();
            await c.Response.WriteAsJsonAsync(new { success = true, recipes = new { recipes } });
        });
        app.MapPost("/mail/claim-all", c => c.Response.WriteAsJsonAsync(new { success = true }));
        app.MapPost("/craft-queue", async c => {
            c.Request.EnableBuffering();
            JObject body = JObject.Parse(await new System.IO.StreamReader(c.Request.Body, leaveOpen: true).ReadToEndAsync()); c.Request.Body.Position = 0;
            string id = (string)body["queue"]![0]!["id_nb"]!; queues.Enqueue(id);
            if (refuseFirstTrainingRecipe && id == training.Id_nb) await c.Response.WriteAsJsonAsync(new { success = true, crafting = false });
            else await Serve(new CraftQueue(), c);
        });
        GamePlayer gm = null; BotParty party = null; GameStaticItem forge = null; GameMerchant merchant = null;
        try
        {
            app.StartAsync().GetAwaiter().GetResult();
            ApiHost.algorithm = new RS256Algorithm(key, key);
            Environment.SetEnvironmentVariable("BLACKTHORN_BOT_QUEST_API_URL", app.Urls.Single());
            gm = TestWorld.CreatePlayer(region, 40_000, 40_000, privLevel: (uint)ePrivLevel.GM);
            forge = AddWorkshopStation(region, "forge", 478, 40_000, 40_000); merchant = DedicatedWorkshopMerchant(region); BotWorkshopSites.Invalidate(region);
            Assert.True(AutoBotManager.TrySpawnCrafter(gm, eRealm.Albion, eCraftingSkill.WeaponCrafting, out party, out string message), message);
            BotPlayer bot = Assert.Single(party.Members); EnterWorld(bot);
            bot.SetPrimaryCraftingSkill(eCraftingSkill.WeaponCrafting);
            bot.AddCraftingSkill(eCraftingSkill.WeaponCrafting, 115); bot.ChangeCraftingSkill(eCraftingSkill.WeaponCrafting, 115);
            bot.AddCraftingSkill(eCraftingSkill.LeatherCrafting, 54); bot.ChangeCraftingSkill(eCraftingSkill.LeatherCrafting, 54);
            DbInventoryItem leather = GameInventoryItem.Create(material); leather.Count = 100;
            Assert.True(bot.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, leather));
            long money = bot.GetCurrentMoney(); bot.Economy.Begin(GameLoop.GameLoopTime);
            for (int i = 0; i < 8000 && BotEconomyPolicy.Count(bot, weapon.Id_nb) == 0; i++)
            {
                TestWorld.Tick(100); GameLoopService.Instance.Tick(); bot.craftComponent.Tick();
                bot.Economy.Tick(GameLoop.GameLoopTime, canWork: true); Thread.Sleep(1);
            }
            Assert.True(BotEconomyPolicy.Count(bot, weapon.Id_nb) > 0,
                $"did not resume: {bot.Economy.Status}; training {bot.Economy.TrainingSkill}/{bot.Economy.TrainingTarget}; leather {bot.GetCraftingSkillValue(eCraftingSkill.LeatherCrafting)}; requests {string.Join(',', queues)}");
            Assert.True(bot.GetCraftingSkillValue(eCraftingSkill.LeatherCrafting) >= 55);
            Assert.Equal(eCraftingSkill.WeaponCrafting, bot.CraftingPrimarySkill);
            Assert.Equal(eCraftingSkill.NoCrafting, bot.Economy.TrainingSkill);
            Assert.Equal(money, bot.GetCurrentMoney());
            // Back on weaponcrafting the bot reads the list it fetched first: recipes are shared server data.
            Assert.Equal(new[] { 1, 7 }, catalogs.ToArray());
            Assert.True(Array.IndexOf(queues.ToArray(), weapon.Id_nb) > 0);
            if (refuseFirstTrainingRecipe) Assert.Equal(1, queues.Count(id => id == training.Id_nb));
            Assert.True(BotEconomyPolicy.Count(bot, training.Id_nb) + BotEconomyPolicy.Count(bot, alternate.Id_nb) > 0);
            Assert.Equal(refuseFirstTrainingRecipe ? 1 : 0, bot.Economy.Failures);
        }
        finally
        {
            if (party != null) { party.Leader.craftComponent.StopCraft(); AutoBotManager.Delete(party); }
            if (forge != null) forge.Delete(); if (merchant != null) merchant.Delete(); BotWorkshopSites.Invalidate(region);
            if (gm != null) TestWorld.RemovePlayer(gm);
            Environment.SetEnvironmentVariable("BLACKTHORN_BOT_QUEST_API_URL", previousAddress); ApiHost.algorithm = previousAlgorithm;
            app.StopAsync().GetAwaiter().GetResult(); app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            foreach (DbCraftedItem definition in definitions) DumpCraftingData.CraftedItemsCache.TryRemove(definition.Id_nb + "_" + definition.CraftingSkillType, out _);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }
}
