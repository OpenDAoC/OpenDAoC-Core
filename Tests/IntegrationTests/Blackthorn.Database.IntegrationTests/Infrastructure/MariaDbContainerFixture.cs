using Testcontainers.MySql;

namespace Blackthorn.Database.IntegrationTests.Infrastructure;

public sealed class MariaDbContainerFixture : IAsyncLifetime
{
    private MySqlContainer? _container;

    public bool IsDockerAvailable { get; private set; } = true;

    public string? SkipReason { get; private set; }

    public string ConnectionString => _container?.GetConnectionString() ?? string.Empty;

    public async Task InitializeAsync()
    {
        try
        {
            _container = new MySqlBuilder("mariadb:10.6")
                .WithDatabase("opendaoc")
                .WithUsername("root")
                .WithPassword("my-secret-pw")
                .Build();

            await _container.StartAsync();
        }
        catch (DotNet.Testcontainers.Builders.DockerUnavailableException ex)
        {
            IsDockerAvailable = false;
            SkipReason = ex.Message;
        }
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync().AsTask();
        }
    }
}