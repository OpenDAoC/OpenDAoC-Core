using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.GameEvents;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void OffMapSavedPositionAndBindRecoverAtPartyHomeWithoutResettingProgress()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint)ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 40, eCharacterClass.Armsman, out BotParty party, out string message), message);
        try
        {
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            bot.AddMoney(EMoneySource.Trade, 12_345);
            string id = bot.AutoBot.AutoBotId, name = bot.Name;
            long money = bot.GetCurrentMoney(), experience = bot.Experience;
            int level = bot.Level;
            string Gear(GamePlayer player) => string.Join("|", player.Inventory.EquippedItems.Select(item => $"{item.SlotPosition}:{item.Id_nb}").OrderBy(item => item));
            string gear = Gear(bot);
            WorldPoint home = party.Town;
            AutoBotManager.Despawn(party, deactivate: true);
            DbCoreCharacter saved = DOLDB<DbCoreCharacter>.SelectObject(DB.Column("DOLCharacters_ID").IsEqualTo(id));
            saved.Region = region.ID;
            saved.Xpos = saved.BindXpos = 1_000_000;
            saved.Ypos = saved.BindYpos = 1_000_000;
            saved.BindRegion = region.ID;
            GameServer.Database.SaveObject(saved);

            Assert.True(AutoBotManager.TryRestore(name, out message), message);
            party = AutoBotManager.Find(name);
            bot = Assert.Single(party.Members);
            EnterWorld(bot);
            Assert.Equal(GameObject.eObjectState.Active, bot.ObjectState);
            Assert.Equal(id, bot.AutoBot.AutoBotId);
            Assert.Equal(home.Region, bot.CurrentRegionID);
            Assert.Equal((int)home.Position.X, bot.X);
            Assert.Equal((int)home.Position.Y, bot.Y);
            Assert.Equal(money, bot.GetCurrentMoney());
            Assert.Equal(experience, bot.Experience);
            Assert.Equal(level, bot.Level);
            Assert.Equal(gear, Gear(bot));
            saved = DOLDB<DbCoreCharacter>.SelectObject(DB.Column("DOLCharacters_ID").IsEqualTo(id));
            Assert.NotNull(WorldMgr.GetRegion((ushort)saved.Region).GetZone(saved.Xpos, saved.Ypos));
        }
        finally { AutoBotManager.Delete(party); TestWorld.RemovePlayer(gm); }
    }
}
