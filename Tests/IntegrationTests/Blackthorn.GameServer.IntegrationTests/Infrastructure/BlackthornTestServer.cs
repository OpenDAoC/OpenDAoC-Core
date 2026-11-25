using System.IO;
using System.Reflection;
using DOL.GS.Services;

namespace Blackthorn.GameServer.IntegrationTests.Infrastructure;

public sealed class BlackthornTestServer : DOL.GS.GameServer
{
    private static readonly object SyncRoot = new();

    private BlackthornTestServer()
        : base(CreateTestConfiguration())
    {
        KeepActivitiesService = new DbKeepActivitiesService();
    }

    public static BlackthornTestServer EnsureStarted()
    {
        lock (SyncRoot)
        {
            if (DOL.GS.GameServer.Instance is BlackthornTestServer existingServer)
            {
                return existingServer;
            }

            EnsureGameServerLogger();
            m_instance = new BlackthornTestServer();
            DOL.GS.GameServer.Instance.Start();

            return (BlackthornTestServer)DOL.GS.GameServer.Instance;
        }
    }

    public override bool Start()
    {
        return DOL.GS.ServiceObjectStore.Init();
    }

    private static DOL.GS.GameServerConfiguration CreateTestConfiguration()
    {
        var configuration = new DOL.GS.GameServerConfiguration();
        var configFile = new FileInfo(Path.Combine(AppContext.BaseDirectory, "testconfig.xml"));

        if (configFile.Exists)
        {
            log.Info($"Test configuration found at {configFile.FullName}");
            configuration.LoadFromXMLFile(configFile);
            return configuration;
        }

        configuration.GMActionsLoggerName = "GMActions";
        configuration.CheatLoggerName = "Cheats";
        configuration.DualIPLoggerName = "DualIP";
        configuration.InventoryLoggerName = "Inventory";
        configuration.RootDirectory = AppContext.BaseDirectory;
        return configuration;
    }

    private static void EnsureGameServerLogger()
    {
        var logField = typeof(DOL.GS.GameServer).GetField(
            "log",
            BindingFlags.NonPublic | BindingFlags.Static);

        if (logField is null || logField.GetValue(null) is not null)
        {
            return;
        }

        var logger = DOL.Logging.LoggerManager.Create(typeof(DOL.GS.GameServer));
        logField.SetValue(null, logger);
        log = logger;
    }
}
