using System.IO;
using DOL.Config;
using DOL.Logging;

namespace Blackthorn.GameServer.IntegrationTests.Infrastructure;

public sealed class TestServerFixture : IAsyncLifetime
{
    public BlackthornTestServer Server { get; private set; } = null!;

    public Task InitializeAsync()
    {
        var logConfig = new FileInfo(Path.Combine(AppContext.BaseDirectory, "logconfig.xml"));

        if (!logConfig.Exists)
        {
            ResourceUtil.ExtractResource("logconfig.xml", logConfig.FullName);
        }

        LoggerManager.Initialize(logConfig.FullName);
        Server = BlackthornTestServer.EnsureStarted();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        return Task.CompletedTask;
    }
}