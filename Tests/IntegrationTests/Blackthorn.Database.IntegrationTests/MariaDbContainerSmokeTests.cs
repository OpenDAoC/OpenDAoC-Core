using Blackthorn.Database.IntegrationTests.Infrastructure;

namespace Blackthorn.Database.IntegrationTests;

[Collection("database")]
public sealed class MariaDbContainerSmokeTests
{
    private readonly MariaDbContainerFixture _fixture;

    public MariaDbContainerSmokeTests(MariaDbContainerFixture fixture)
    {
        _fixture = fixture;
    }

    [DockerFact]
    [Trait("Category", "Database")]
    [Trait("Category", "Slow")]
    public void Starts_mariadb_container_and_exposes_a_connection_string()
    {
        Assert.False(string.IsNullOrWhiteSpace(_fixture.ConnectionString));
        Assert.Contains("opendaoc", _fixture.ConnectionString);
    }
}