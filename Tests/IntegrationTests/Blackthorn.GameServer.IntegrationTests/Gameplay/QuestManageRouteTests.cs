using Blackthorn.GameLab;
using Blackthorn.GameServer.IntegrationTests.Infrastructure;
using DOL.GS;
using DOL.GS.API.Routes;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class QuestManageRouteTests
{
    private const string Request = "{\"QuestId\":991200,\"QuestStepId\":1}";

    [Fact]
    public void Normal_player_cannot_use_quest_manage()
    {
        using GameLabWorld game = GameLabWorld.Start();
        using var api = new ApiRouteHarness(game);
        GameLabPlayer player = game.SpawnPlayer("Quest Skipper");

        ApiRouteResponse response = api.Invoke(new QuestManagementRouteHandler(), api.SignIn(player), Request);

        // Before the fix the request was run (success = true, "Quest ... not found" / quest assigned).
        Assert.Equal(403, response.StatusCode);
        Assert.False(response.Success, $"A normal player's /quest/manage request was processed: {response.Body}");
    }

    [Fact]
    public void Gm_can_still_use_quest_manage()
    {
        using GameLabWorld game = GameLabWorld.Start();
        using var api = new ApiRouteHarness(game);
        GameLabPlayer gm = game.SpawnPlayer("Quest Gm");
        gm.Value.Client.Account.PrivLevel = (uint)ePrivLevel.GM;

        ApiRouteResponse response = api.Invoke(new QuestManagementRouteHandler(), api.SignIn(gm), Request);

        Assert.Equal(200, response.StatusCode);
        Assert.True(response.Success, response.Body);
    }
}
