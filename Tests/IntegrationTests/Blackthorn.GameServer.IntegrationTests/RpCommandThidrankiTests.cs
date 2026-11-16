using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;

namespace Blackthorn.GameServer.IntegrationTests;

[Collection("game-server")]
public sealed class RpCommandThidrankiTests
{
    [Theory]
    [InlineData(22, OldThidranki.RegionId, "off", true)]  // Thidranki: low levels may turn RP off
    [InlineData(22, (ushort)163, "off", false)]           // elsewhere below 40: refused
    [InlineData(45, (ushort)163, "off", true)]            // 40+ anywhere, as before
    [InlineData(22, (ushort)163, "on", true)]             // RP back on always works after leaving Thidranki
    public void Rp_gate(byte level, ushort region, string mode, bool allowed)
    {
        var client = new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Language = "EN", Name = "rp-thid-test", Password = "test", Characters = [] }
        };
        var player = new TestPlayer(client) { Level = level, CurrentRegionID = region };

        Assert.Equal(allowed, RPCommandHandler.CanUse(player, mode));
    }

    // The fixture has no Thidranki world region; override only the ID the command checks.
    private sealed class TestPlayer(GameClient client) : GamePlayer(client, new DbCoreCharacter())
    {
        public override ushort CurrentRegionID { get; set; }
    }
}
