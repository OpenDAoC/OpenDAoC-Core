using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void ServerLevelAnnouncementsOnlyReportFortyFortyFiveAndFifty()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman,
                out party, out string error), error);
            BotPlayer bot = Assert.Single(party.Members);
            for (byte level = 6; level <= 50; level++)
            {
                string previousAnnouncement = AutoBotManager.LastAnnouncement;
                // Exercise the announcement/save callback without initializing battlegrounds
                // and the other world services used by the full player level-up pipeline.
                bot.DBCharacter.Level = level;
                party.OnMemberLevelled(bot, level - 1);
                string expected = level is 40 or 45 or 50
                    ? $"{bot.Name} the {bot.CharacterClass.Name} has reached level {level}!"
                    : previousAnnouncement;
                Assert.Equal(expected, AutoBotManager.LastAnnouncement);
                Assert.Equal($"Level {level}!", bot.Brain.LastSaid);
                Assert.Equal(level, GameServer.Database.FindObjectByKey<DBAutoBot>(bot.AutoBot.AutoBotId).Level);
            }
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
        }
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(1, false)]
    [InlineData(3, false)]
    public void FullBotLoopFinishesTownVisitDespiteNpcsOnAnotherFloor(int size, bool nearbyAlternative)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        BotParty party = null;
        GameTrainer upstairs = new() { Name = "upstairs trainer", Realm = eRealm.Albion };
        GameTrainer nearby = new() { Name = "nearby trainer", Realm = eRealm.Albion };
        GameMerchant merchant = new() { Name = "town merchant", Realm = eRealm.Albion };
        try
        {
            TestWorld.SetGameLoopTime(1000);
            Assert.True(AutoBotManager.TrySpawn(gm, size, eRealm.Albion, 10,
                size == 1 ? eCharacterClass.Armsman : null, out party, out string error), error);
            // Keep this visit on trainer/merchant errands, independent of workshop jobs
            // and the HTTP quest catalog covered by the quest-world tests.
            party.EconomyEnabled = false;
            party.QuestsEnabled = false;
            foreach (BotPlayer member in party.Members)
                EnterWorld(member);
            BotPlayer leader = party.Leader;
            TestWorld.AddNpc(upstairs, region, leader.X, leader.Y, leader.Z + 500);
            if (nearbyAlternative)
                TestWorld.AddNpc(nearby, region, leader.X + 120, leader.Y, leader.Z);
            TestWorld.AddNpc(merchant, region, leader.X, leader.Y, leader.Z + (nearbyAlternative ? 0 : 500));
            party.Row.LevelAtLastTown = 5;
            party.SetActivity(BotActivity.InTown, "test town visit");

            bool trainedNearby = false;
            int limit = nearbyAlternative ? 15_000 : 75_000;
            for (int elapsed = 0; elapsed < limit && party.Row.LevelAtLastTown != 10; elapsed += 500)
            {
                TestWorld.Tick(500);
                BotService.Instance.Tick();
                trainedNearby |= leader.Brain.LastSaid.Contains("Training with nearby trainer");
            }

            Assert.Equal(10, party.Row.LevelAtLastTown);
            Assert.Equal(nearbyAlternative, trainedNearby);
            TestWorld.Tick(1001);
            BotService.Instance.Tick();
            Assert.NotEqual(BotActivity.InTown, party.Planner.Activity);
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            upstairs.Delete();
            nearby.Delete();
            merchant.Delete();
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }
}
