using Blackthorn.GameServer.IntegrationTests.Infrastructure;
using DOL.GS;
using DOL.GS.PlayerClass;

namespace Blackthorn.GameServer.IntegrationTests;

[Collection("game-server")]
public sealed class EffectLifecycleTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void Create_testable_players_can_register_ecs_effects()
    {
        var simulatedHealer = GamePlayer.CreateTestableGamePlayer(new ClassHealer());
        simulatedHealer.Name = "Healer";

        var simulatedShaman = GamePlayer.CreateTestableGamePlayer(new ClassShaman());
        simulatedShaman.Name = "Shaman";

        const int duration = 200 * 60 * 60 * 1000;

        var healerBolster = ECSGameEffectFactory.Create(
            new ECSGameEffectInitParams(simulatedHealer, duration, 1),
            static (in ECSGameEffectInitParams initParams) => new Blackthorn_BGBolsterECSEffect(initParams));

        var shamanBolster = ECSGameEffectFactory.Create(
            new ECSGameEffectInitParams(simulatedShaman, duration, 1),
            static (in ECSGameEffectInitParams initParams) => new Blackthorn_BGBolsterECSEffect(initParams));

        Assert.NotNull(healerBolster);
        Assert.NotNull(shamanBolster);
        Assert.Equal("Healer", healerBolster.OwnerName);
        Assert.Equal("Shaman", shamanBolster.OwnerName);
    }
}