using Blackthorn.GameLab;
using DOL.GS;
using DOL.Network;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class DeletedPlayerDisconnectTests
{
    [Fact]
    public void Socket_close_after_character_deletion_releases_the_session()
    {
        using GameLabWorld game = GameLabWorld.Start();
        ServiceObjectStore.Init();
        GamePlayer player = game.SpawnPlayer("Quitfirst").Value;
        GameClient client = player.Client;
        client.OnConnect(new SessionId(new SessionIdAllocator()));
        ClientService.Instance.BeginTick();
        ushort sessionId = client.SessionID;
        Assert.Same(client, ClientService.Instance.GetClientBySessionId(sessionId));
        client.ClientState = GameClient.eClientState.Playing;
        player.Delete();

        client.Disconnect();
        ClientService.Instance.BeginTick();

        Assert.Equal(GameClient.eClientState.Disconnected, client.ClientState);
        Assert.False(player.IsLinkDeathTimerRunning);
        Assert.Equal(0, client.SessionID);
        Assert.Null(ClientService.Instance.GetClientBySessionId(sessionId));
        Assert.Null(ClientService.Instance.GetClientFromAccountName(client.Account.Name));
    }
}
