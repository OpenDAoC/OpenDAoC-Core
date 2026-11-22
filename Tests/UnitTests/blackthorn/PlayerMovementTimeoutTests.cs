using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;

namespace Blackthorn.UnitTests;

public sealed class PlayerMovementTimeoutTests
{
    [Theory]
    [InlineData(true, 0, false)]
    [InlineData(true, 60_000, false)]
    [InlineData(false, 0, false)]
    [InlineData(false, 60_000, true)]
    public void Only_network_clients_require_position_packets(bool fake, long packetAge, bool expectTimeout)
    {
        GameClient client = fake ? new FakeClient() : new GameClient(null);
        client.Account = new DbAccount { Name = "movement-timeout-test", Language = "EN", Characters = [] };
        var player = new GamePlayer(client, new DbCoreCharacter());
        player.LastPositionUpdatePacketReceivedTime = GameLoop.GameLoopTime - packetAge;

        Assert.Equal(expectTimeout, player.movementComponent.PositionUpdatesTimedOut);
    }
}
