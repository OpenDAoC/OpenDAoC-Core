using System.Linq;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.PacketHandler;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void CombatMessagesReachOnlyTheGmTargetingTheBot()
    {
        Region region = EnsureWorld();
        GamePlayer watcher = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        GamePlayer other = TestWorld.CreatePlayer(region, 30_100, 30_000, privLevel: (uint) ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(watcher, 1, eRealm.Albion, 20, null, out BotParty party, out string error), error);
        try
        {
            BotPlayer bot = party.Members[0];
            EnterWorld(bot);
            bot.MoveTo(region.ID, 30_050, 30_000, watcher.Z, 0);
            watcher.TargetObject = bot;
            BotPlayer.ForgetOnlineGms();

            bot.Out.SendMessage("You cast a test spell!", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
            bot.Out.SendMessage("Not a combat line.", eChatType.CT_Say, eChatLoc.CL_ChatWindow);

            var seen = ((TestWorld.RecordingPacketLib) watcher.Out).Messages;
            Assert.Contains($"[{bot.Name}] You cast a test spell!", seen);
            Assert.DoesNotContain(seen, message => message.Contains("Not a combat line."));
            Assert.DoesNotContain(((TestWorld.RecordingPacketLib) other.Out).Messages, message => message.Contains("test spell"));
            Assert.Equal("Not a combat line.", ((DummyPacketLib) bot.Out).RecentMessages().Last());
        }
        finally
        {
            AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(watcher);
            TestWorld.RemovePlayer(other);
            BotPlayer.ForgetOnlineGms();
        }
    }
}
