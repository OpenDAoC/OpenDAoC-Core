using Blackthorn.GameServer.IntegrationTests.Infrastructure;

namespace Blackthorn.GameServer.IntegrationTests;

[Collection("game-server")]
public sealed class WarriorStrengthBuffScenarioTests
{
    private readonly TestServerFixture _fixture;

    public WarriorStrengthBuffScenarioTests(TestServerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Natural_language_request_can_verify_warrior_strength_buff_increases_damage()
    {
        Assert.NotNull(_fixture.Server);

        var result = new NaturalLanguageGameplayRunner().Run(
            "If a warrior has a strength buff does it increase his damage? test it");

        Assert.True(result.StrengthAfter > result.StrengthBefore);
        Assert.True(result.WeaponSkillAfter > result.WeaponSkillBefore);
        Assert.True(result.DamageAfter > result.DamageBefore, result.Summary);
        Assert.True(result.Passed, result.Summary);
    }
}
