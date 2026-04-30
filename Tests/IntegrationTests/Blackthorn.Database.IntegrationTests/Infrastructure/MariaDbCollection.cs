namespace Blackthorn.Database.IntegrationTests.Infrastructure;

[CollectionDefinition("database")]
public sealed class MariaDbCollection : ICollectionFixture<MariaDbContainerFixture>
{
}