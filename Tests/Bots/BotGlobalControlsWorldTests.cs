using System;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Commands;
using DOL.GS.ServerProperties;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void GlobalQuestCommandPersistsAndOverridesPartySettingsWithoutReplacingThem()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint)ePrivLevel.GM);
        bool previous = Properties.AUTOBOT_QUESTS_ENABLED;
        try
        {
            BotParty enabled = new(new DBAutoBotParty { PartyId = Guid.NewGuid().ToString("N"), Kind = "Solo" });
            BotParty disabled = new(new DBAutoBotParty { PartyId = Guid.NewGuid().ToString("N"), Kind = "Solo" }) { QuestsEnabled = false };
            AutoBotCommandHandler command = new();
            command.OnCommand(gm.Client, new[] { "autobot", "quests", "all", "off" });
            Assert.False(Properties.AUTOBOT_QUESTS_ENABLED);
            Assert.Equal("False", GameServer.Database.FindObjectByKey<DbServerProperty>("autobot_quests_enabled").Value, ignoreCase: true);
            Assert.False(enabled.CanQuest);
            Assert.False(disabled.CanQuest);
            Assert.True(enabled.QuestsEnabled);
            BotParty spawnedWhileOff = new(new DBAutoBotParty { PartyId = Guid.NewGuid().ToString("N"), Kind = "Solo" });
            Assert.False(spawnedWhileOff.CanQuest);
            Assert.Equal("questing disabled globally", enabled.QuestInfo);

            // Simulate an already selected quest: disabling must release its plan without polling HTTP.
            FieldInfo questId = typeof(BotParty).GetField("_questId", BindingFlags.Instance | BindingFlags.NonPublic)!;
            questId.SetValue(enabled, 123);
            enabled.AccountTime(TestWorld.GameLoopTime + 1000);
            Assert.Equal(0, questId.GetValue(enabled));

            command.OnCommand(gm.Client, new[] { "autobot", "quests", "all", "invalid" });
            Assert.False(Properties.AUTOBOT_QUESTS_ENABLED);
            command.OnCommand(gm.Client, new[] { "autobot", "quests", "all", "on" });
            Assert.True(enabled.CanQuest);
            Assert.True(spawnedWhileOff.CanQuest);
            Assert.False(disabled.CanQuest);
            Assert.Equal("True", GameServer.Database.FindObjectByKey<DbServerProperty>("autobot_quests_enabled").Value, ignoreCase: true);
        }
        finally
        {
            Properties.TrySetPropertyValue("autobot_quests_enabled", previous);
            TestWorld.RemovePlayer(gm);
        }
    }

    [Fact]
    public void BotLevelAnnouncementsOnlyBroadcastMultiplesOfTenAndStillSaveEveryLevel()
    {
        Region region = EnsureWorld();
        GamePlayer gm = CreateQuestObserver(region);
        BotParty party = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out party, out string message), message);
            BotPlayer bot = Assert.Single(party.Members);
            DummyPacketLib packets = (DummyPacketLib)gm.Out;
            packets.Messages.Clear();
            for (byte level = 6; level <= 50; level++)
            {
                // Exercise the party callback without unrelated battleground setup at higher levels.
                bot.DBCharacter.Level = level;
                party.OnMemberLevelled(bot, level - 1);
                Assert.Equal(level, bot.AutoBot.Level);
                Assert.Equal($"Level {level}!", bot.Brain.LastSaid);
            }
            string[] announcements = packets.Messages.Where(m => m.Text.Contains("has reached level")).Select(m => m.Text).ToArray();
            Assert.Equal(new[] { 10, 20, 30, 40, 50 }.Select(level => $"{bot.Name} the {bot.CharacterClass.Name} has reached level {level}!"), announcements);
            party.OnMemberLevelled(bot, 50);
            Assert.Equal(5, packets.Messages.Count(m => m.Text.Contains("has reached level")));
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            ClientService.Instance.OnClientDisconnect(gm.Client);
            gm.Client.SessionId.Dispose();
            TestWorld.RemovePlayer(gm);
        }
    }
}
