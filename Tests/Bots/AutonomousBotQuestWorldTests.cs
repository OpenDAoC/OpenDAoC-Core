using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.Bots;
using DOL.GS.Quests;
using DOL.GS.Tests.Integration;
using JWT.Algorithms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Blackthorn.Bots.Tests;

// Game-loop pools are thread-static. Keep the simulation on one thread; Kestrel and the
// bot HTTP clients still run asynchronously on their normal worker threads.
#pragma warning disable xUnit1031
public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)]
    [InlineData(8, false)]
    public void BotsDiscoverAcceptFightAndTurnInQuestsThroughLauncherHttp(int size, bool buttonFinish)
    {
        EnsureWorld();
        // The launcher catalog advertises Blackthorn's mainland (239), while the older
        // hunting-world tests deliberately use classic Albion (1).
        Region region = TestWorld.CreateRegion((ushort)ERegion.AlbionMainland);
        // TestWorld installs a region-local zone; launcher APIs resolve the global zone index.
        WorldMgr.Zones[region.ID] = region.Zones[0];
        GamePlayer gm = CreateQuestObserver(region);
        GameNPC giver = new()
        {
            Name = "Quest test warden " + size, Realm = eRealm.Albion, Level = 50, Model = 1,
            // The stripped-down test server has no world-generation timer. Give navigation a
            // town description without starting QuestGenTimer's production initialization.
            LocalTownController = new NPCArea_TownInfluence { Name = "Test village" }
        };
        TestWorld.AddNpc(giver, region, 31_000, 30_000);
        giver.InternalID = Guid.NewGuid().ToString("N");
        // Register the assigned ID in the same cache used by API marker consumers.
        giver.RemoveFromWorld();
        giver.AddToWorld();
        GameNPC prey = AddMob(region, "Quest test rat " + size, 5, 33_000, 30_000);
        prey.InternalID = Guid.NewGuid().ToString("N");
        prey.RemoveFromWorld();
        prey.AddToWorld();
        GameNPC finisher = new()
        {
            Name = "Quest test captain " + size, Realm = eRealm.Albion, Level = 50, Model = 1,
            InternalID = Guid.NewGuid().ToString("N"), LocalTownController = giver.LocalTownController
        };
        TestWorld.AddNpc(finisher, region, 35_000, 30_000);

        int id = 980_000 + size;
        DBRewardQuest definition = new()
        {
            ID = id, UUID = "autobot-quest-http-" + size, Name = "Help the test warden " + size,
            Summary = "Help the warden clear a rat from the road.", StoryText = "A rat blocks the road.",
            AcceptText = "Clear the road.", FinishText = "Thank you for helping.",
            StartObject = "{}", MinLevel = 1, MaxLevel = 50, MaxCount = 1, Realm = 1,
            RewardXP = 10_000, FinishType = buttonFinish ? (int)eQuestFinishType.Button : 0,
            FinishInternalIDs = finisher.InternalID, Metadata = new QuestMetadata { ZoneID = region.ID }
        };
        DBRewardQuestStep dialogue = new()
        {
            ID = id * 10 + 1, QuestID = id, Index = 1, Description = "Tell the warden you are [ready].",
            StepType = (byte)DQRQuestGoal.GoalType.InteractWhisper, RepeatNo = 1,
            TargetName = giver.Name, TriggersJson = PlayerRewardQuestProgress.SerializeStepTriggers(id * 10 + 1,
                new[] { (new DBTrigger { Type = EPlayerAction.WhisperToNPC.GetStringValue(), Target = giver.Name,
                    CustomActionPredicate = "args => args.Text == \"ready\"" },
                    (IEnumerable<DBTriggerResult>)new[] { new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue(), Data = (id * 10 + 1).ToString() } }) })
        };
        DBRewardQuestStep kill = new()
        {
            ID = id * 10 + 2, QuestID = id, Index = 2, Description = "Kill the test rat.",
            StepType = (byte)DQRQuestGoal.GoalType.Kill, RepeatNo = 1,
            TargetName = prey.Name, TriggersJson = PlayerRewardQuestProgress.SerializeStepTriggers(id * 10 + 2,
                new[] { (new DBTrigger { Type = EPlayerAction.KillMob.GetStringValue(), Target = prey.Name,
                    CustomActionPredicate = $"args => args.Target.Name == \"{prey.Name}\"" },
                    (IEnumerable<DBTriggerResult>)new[] { new DBTriggerResult { Type = ETriggerResult.AdvanceQuestStep.GetStringValue(), Data = (id * 10 + 2).ToString() } }) })
        };
        RewardQuestTemplate template = new(definition, new List<DBRewardQuestStep> { dialogue, kill });
        template.Givers.Clear();
        template.Givers.Add(giver);
        template.Zone = giver.CurrentZone;
        Assert.NotNull(BTUIQuest.CreateCatalogTemplate(template));
        Assert.NotEmpty(global::Blackthorn.GS.QuestDirector.QuestDirectorNavigationService.DescribeDestination(
            giver, region.ID, giver.X, giver.Y, giver.Z));
        template.Goals[0].AddMapMarkerGroup(new BTUIMapMarker
        {
            type = EMapMarkerType.QuestStepGoal.GetStringValue(), questId = id, questStepId = dialogue.ID, name = giver.Name
        }, new[] { new BTUIQuestMapPoint(giver.X, giver.Y, giver.Z, giver.CurrentZone.ID, giver.InternalID) });
        template.Goals[1].AddMapMarkerGroup(new BTUIMapMarker
        {
            type = EMapMarkerType.QuestStepGoal.GetStringValue(), questId = id, questStepId = kill.ID, name = prey.Name
        }, new[] { new BTUIQuestMapPoint(prey.X, prey.Y, prey.Z, prey.CurrentZone.ID, prey.InternalID) });
        GameObject.AddDataQuestToCache(template);
        Assert.Contains(template, GameObject.DataQuestCache);
        Assert.Same(giver, NpcMgr.GetNPCByInternalID(giver.InternalID));
        Assert.Same(prey, NpcMgr.GetNPCByInternalID(prey.InternalID));
        GetQuests.InvalidateAvailableQuestCatalog();
        RewardQuestBase.ScriptLoaded(null, null, EventArgs.Empty);

        var previousAlgorithm = ApiHost.algorithm;
        string previousAddress = Environment.GetEnvironmentVariable("BLACKTHORN_BOT_QUEST_API_URL");
        using RSA signingKey = RSA.Create(2048);
        ApiHost.algorithm = new RS256Algorithm(signingKey, signingKey);
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        WebApplication app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        ConcurrentDictionary<string, byte> authenticatedAccounts = new();
        int journalRequests = 0, catalogRequests = 0, finishRequests = 0;
        Task Serve(IAPIRouteHandler handler, HttpContext context)
        {
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(context.Request.Headers["BT"]);
            Assert.NotNull(player);
            authenticatedAccounts.TryAdd(player.Client.Account.Name, 0);
            return handler.HandleRequest(context, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        }
        app.MapGet("/quests/get", (HttpContext context) => { Interlocked.Increment(ref journalRequests); return Serve(new GetQuests(), context); });
        app.MapGet("/quests/catalog", (HttpContext context) => { Interlocked.Increment(ref catalogRequests); return Serve(new GetQuestCatalog(), context); });
        app.MapPost("/quests/finish", (HttpContext context) => { Interlocked.Increment(ref finishRequests); return Serve(new FinishQuest(), context); });
        BotParty party = null;
        try
        {
            app.StartAsync().GetAwaiter().GetResult();
            Environment.SetEnvironmentVariable("BLACKTHORN_BOT_QUEST_API_URL", app.Urls.Single());
            Assert.True(AutoBotManager.TrySpawn(gm, size, eRealm.Albion, 5, size == 1 ? eCharacterClass.Armsman : null, out party, out string message), message);
            party.TrialsEnabled = false;
            foreach (BotPlayer bot in party.Members) EnterWorld(bot);
            // Reproduce the stationary-follow deadlock: the leader can talk, while followers
            // are close enough to stop following it but outside the NPC's interaction radius.
            foreach (BotPlayer bot in party.Members)
                bot.MoveTo(region.ID, bot == party.Leader ? giver.X - 140 : giver.X - 430, giver.Y, giver.Z, 0);
            foreach (BotPlayer bot in party.Members)
            {
                List<BTUIQuest> available = GetQuests.GetAvailableQuests(bot.Realm, bot.Level, player: bot);
                Assert.True(available.Exists(quest => quest.ID == id), $"catalog omitted fixture: qualification {template.CheckQuestQualification(giver, bot)}, " +
                    $"xp% {template.ExperiencePercent(bot.Level)}, shared count {GetQuests.GetAvailableQuests(bot.Realm, bot.Level).Count}, " +
                    $"zone {template.Zone?.ID}, region {template.Zone?.ZoneRegion.ID}, error {template.LastErrorText}");
            }
            bool accepted = false, fought = false, allReadyBeforeCombat = false;
            for (int step = 0; step < 20 * 60 * 4; step++)
            {
                TestWorld.Tick(50);
                GameLoopService.Instance.Tick();
                BotService.Instance.Tick();
                ThinkMobs(region, step);
                accepted |= party.Members.All(bot => BotParty.FindQuest(bot, id) != null);
                if (!fought && party.Members.All(bot => BotParty.FindQuest(bot, id)?.Goals[0].Current == 1)) allReadyBeforeCombat = true;
                fought |= prey.Health < prey.MaxHealth;
                if (party.Members.All(bot => bot.HasFinishedRewardQuestAtLimit(template, 1))) break;
                // Let the real HTTP server and its asynchronous responses make progress while the
                // test clock advances faster than wall time.
                if (step % 10 == 0) Thread.Sleep(2);
            }
            Assert.True(accepted, $"did not accept as a party: {party.QuestInfo}; {party.Describe()}; " +
                string.Join("; ", party.Members.Select(bot => $"{bot.QuestClient.Status}, req {bot.QuestClient.Requests}, fail {bot.QuestClient.Failures}, catalog {bot.QuestClient.Catalog.Count}, pos {bot.X}/{bot.Y}, error {bot.Brain.LastError}")));
            Assert.True(fought, party.QuestInfo + "; " + string.Join("; ", party.Members.Select(bot =>
                $"{bot.Name} goals {string.Join(",", BotParty.FindQuest(bot, id)?.Goals.Select(goal => $"{goal.GoalIndex}:{goal.Current}/{goal.Target}") ?? Array.Empty<string>())}, {bot.Brain.LastError}")));
            Assert.True(allReadyBeforeCombat, "every member must answer the dialogue before the group pulls");
            Assert.All(party.Members, bot => Assert.True(bot.HasFinishedRewardQuestAtLimit(template, 1), $"{bot.Name}: {party.QuestInfo}; {bot.Brain.LastError}"));
            Assert.Equal(size, authenticatedAccounts.Count);
            Assert.True(catalogRequests >= size);
            Assert.True(journalRequests >= size);
            if (buttonFinish) Assert.True(finishRequests >= size);
            else Assert.True(party.Leader.IsWithinRadius(finisher, 800), "the quest must be turned in at its configured finisher, not its giver");
            foreach (BotPlayer bot in party.Members)
            {
                string announcement = $"{bot.Name} has completed the quest: {template.Name}!";
                Assert.DoesNotContain(((DummyPacketLib)gm.Out).Messages, message => message.Text == announcement);
                var completed = bot.GetFinishedQuests().OfType<PlayerRewardQuestProgress>().Single(quest => quest.ID == id);
                Assert.False(completed.FinishQuest(null));
                Assert.DoesNotContain(((DummyPacketLib)gm.Out).Messages, message => message.Text == announcement);
            }
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            app.StopAsync().GetAwaiter().GetResult();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            ApiHost.algorithm = previousAlgorithm;
            Environment.SetEnvironmentVariable("BLACKTHORN_BOT_QUEST_API_URL", previousAddress);
            // Keep the global quest cache clean for the next world test.
            var cacheHandle = (List<RewardQuestTemplate>)typeof(GameObject).GetField("_dataQuestCache", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .GetValue(null);
            if (cacheHandle != null) cacheHandle.Remove(template);
            typeof(GameObject).GetMethod("PublishDataQuestCacheSnapshotNoLock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null);
            GetQuests.InvalidateAvailableQuestCatalog();
            template.DetachFromNPCs();
            giver.Delete();
            prey.Delete();
            finisher.Delete();
            ClientService.Instance.OnClientDisconnect(gm.Client);
            gm.Client.SessionId.Dispose();
            TestWorld.RemovePlayer(gm);
        }
    }

    private static GamePlayer CreateQuestObserver(Region region)
    {
        // A real player on a headless transport: TestWorld's unconnected socket is intentionally
        // disconnected by ClientService.Receive, so it cannot observe server-wide messages.
        var client = new DOL.GS.Commands.FakeClient
        {
            Account = new DbAccount { Name = "questobserver" + Guid.NewGuid().ToString("N"), PrivLevel = (uint)ePrivLevel.GM, Realm = 1 },
            Out = new DummyPacketLib()
        };
        DbCoreCharacter character = new()
        {
            Name = "QuestObserver" + Guid.NewGuid().ToString("N")[..6], AccountName = client.Account.Name, Realm = 1, Class = 1,
            Level = 50, Region = region.ID, Xpos = 30_000, Ypos = 30_000
        };
        GameServer.Database.AddObject(character);
        client.OnConnect(GameServer.Instance.GetNewSessionId());
        GamePlayer player = new(client, character) { InternalID = character.ObjectId, CurrentRegion = region, X = 30_000, Y = 30_000 };
        player.SetCharacterClass(1);
        client.Player = player;
        Assert.True(player.AddToWorld());
        player.Health = player.MaxHealth;
        TestWorld.Tick(0);
        return player;
    }
}
