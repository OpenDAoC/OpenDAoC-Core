using Blackthorn.GameServer.IntegrationTests.Infrastructure;

namespace Blackthorn.GameServer.IntegrationTests;

[Collection("game-server")]
public sealed class ServerStartupTests
{
    private readonly TestServerFixture _fixture;

    public ServerStartupTests(TestServerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Creates_a_shared_server_instance()
    {
        Assert.NotNull(_fixture.Server);
        Assert.Same(_fixture.Server, DOL.GS.GameServer.Instance);
    }
}