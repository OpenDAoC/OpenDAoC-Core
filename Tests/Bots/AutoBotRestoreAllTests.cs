using System.Collections.Generic;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.ServerProperties;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void RestoreAllQueuesSavedPartiesOnceAndEnablesStartupRestore()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 10_000, 10_000, privLevel: (uint) ePrivLevel.GM);
        List<string> ids = new();
        try
        {
            for (int i = 0; i < 3; i++)
            {
                Assert.True(AutoBotManager.TrySpawn(gm, i == 0 ? 2 : 1, eRealm.Albion, 10,
                    eCharacterClass.Armsman, out BotParty party, out string error), error);
                ids.Add(party.Id);
                if (i < 2)
                    AutoBotManager.Despawn(party, deactivate: true);
            }

            new DOL.GS.Commands.AutoBotCommandHandler().OnCommand(gm.Client, new[] { "&autobot", "restore", "ALL" });
            Assert.Equal(0, AutoBotManager.QueueRestoreAll());
            Assert.Single(AutoBotManager.Parties);

            for (int i = 0; i < 2; i++)
            {
                TestWorld.Tick(250);
                AutoBotManager.Tick();
            }

            Assert.Equal(3, AutoBotManager.Parties.Count);
            Assert.Equal(4, AutoBotManager.BotCount);
            foreach (string id in ids)
                Assert.True(GameServer.Database.FindObjectByKey<DBAutoBotParty>(id).Active);
            Assert.Equal(0, AutoBotManager.QueueRestoreAll());

            // Simulate a restart: active saved parties must be queued automatically.
            foreach (BotParty party in AutoBotManager.Parties)
                AutoBotManager.Despawn(party, deactivate: false);
            AutoBotManager.OnServerStarted(null, null, null);
            Assert.Equal(0, AutoBotManager.QueueRestoreAll());
            for (int i = 0; i < 3; i++)
            {
                TestWorld.Tick(250);
                AutoBotManager.Tick();
            }
            Assert.Equal(4, AutoBotManager.BotCount);
        }
        finally
        {
            foreach (BotParty party in AutoBotManager.Parties)
                AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
        }
    }

    [Fact]
    public void RestoreAllRespectsBotLimitAndDespawnAllCancelsPendingRestores()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 10_000, 10_000, privLevel: (uint) ePrivLevel.GM);
        int originalLimit = Properties.AUTOBOT_MAX;
        BotParty saved = null;
        try
        {
            Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 10,
                eCharacterClass.Armsman, out saved, out string error), error);
            AutoBotManager.Despawn(saved, deactivate: true);
            Properties.AUTOBOT_MAX = 1;
            Assert.Equal(1, AutoBotManager.QueueRestoreAll());
            TestWorld.Tick(250);
            AutoBotManager.Tick();
            Assert.Empty(AutoBotManager.Parties);
            Assert.False(GameServer.Database.FindObjectByKey<DBAutoBotParty>(saved.Id).Active);

            Properties.AUTOBOT_MAX = originalLimit;
            Assert.Equal(1, AutoBotManager.QueueRestoreAll());
            Assert.Equal(0, AutoBotManager.DespawnAll());
            TestWorld.Tick(250);
            AutoBotManager.Tick();
            Assert.Empty(AutoBotManager.Parties);

            // Startup entries are active in the DB: cancelling must disable them too.
            DBAutoBotParty row = GameServer.Database.FindObjectByKey<DBAutoBotParty>(saved.Id);
            row.Active = true;
            GameServer.Database.SaveObject(row);
            AutoBotManager.OnServerStarted(null, null, null);
            AutoBotManager.DespawnAll();
            Assert.False(GameServer.Database.FindObjectByKey<DBAutoBotParty>(saved.Id).Active);
            TestWorld.Tick(250);
            AutoBotManager.Tick();
            Assert.Empty(AutoBotManager.Parties);
        }
        finally
        {
            Properties.AUTOBOT_MAX = originalLimit;
            AutoBotManager.DespawnAll();
            if (saved != null)
                AutoBotManager.Delete(saved);
            TestWorld.RemovePlayer(gm);
        }
    }
}
