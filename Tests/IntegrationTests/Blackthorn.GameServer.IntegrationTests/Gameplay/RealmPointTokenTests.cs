using Blackthorn.GameLab;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class RealmPointTokenTests
{
    [Fact]
    public void Using_a_realm_point_token_awards_five_realm_points_and_consumes_it()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate template = game.CreateItemTemplate("realm_point_token", "Realm Point Token");
        template.ClassType = typeof(RealmPointToken).FullName!;
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameInventoryItem token = GameInventoryItem.Create(template);
        game.GiveItem(player, token);

        Assert.IsType<RealmPointToken>(token);
        Assert.Equal(0, game.Observe(player).RealmPoints);

        GameLabActionResult result = game.Act(player).UseItem("realm_point_token");
        GameLabPlayerObservation observation = game.Observe(player);

        Assert.True(result.Succeeded);
        Assert.Equal(5, result.Delta.RealmPointsGained);
        Assert.Equal(5, observation.RealmPoints);
        Assert.Contains(result.Delta.MessagesAdded, message =>
            message.Text == "You get 5 realm points!");
        Assert.Contains(result.Delta.InventoryRemoved, item =>
            item.TemplateId == "realm_point_token" && item.Count == 1);
        Assert.DoesNotContain(observation.Inventory, item => item.TemplateId == "realm_point_token");
        Assert.Empty(game.Report.Errors);
    }
}
