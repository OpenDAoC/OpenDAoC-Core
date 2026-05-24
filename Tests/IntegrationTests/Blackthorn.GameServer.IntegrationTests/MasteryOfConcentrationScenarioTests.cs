using Blackthorn.GameServer.IntegrationTests.Infrastructure;

namespace Blackthorn.GameServer.IntegrationTests;

[Collection("game-server")]
public sealed class MasteryOfConcentrationScenarioTests
{
    private readonly TestServerFixture _fixture;

    public MasteryOfConcentrationScenarioTests(TestServerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Natural_language_request_can_verify_mastery_of_concentration_blocks_melee_interrupts()
    {
        Assert.NotNull(_fixture.Server);

        var result = new NaturalLanguageGameplayRunner().Run(
            "Test mastery of concentration, make sure the player is not interruptable when its used");

        Assert.True(result.CasterHadMasteryOfConcentration);
        Assert.True(result.CasterWasStillCasting);
        Assert.True(result.Passed, result.Summary);
        Assert.True(string.IsNullOrWhiteSpace(result.CasterInterruptMessage));
    }
}
