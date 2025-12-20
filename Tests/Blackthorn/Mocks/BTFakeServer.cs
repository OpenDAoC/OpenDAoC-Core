using DOL.GS.Services;
using System;
using System.IO;

namespace DOL.GS
{
    public class BTFakeServer : GameServer
    {
        static void Configure()
        {
            try
            {
                var logField = typeof(GameServer).GetField("log",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Static);

                if (logField != null && logField.GetValue(null) == null)
                {
                    // Create a logger and set it to the log field
                    var logger = DOL.Logging.LoggerManager.Create(typeof(GameServer));
                    logField.SetValue(null, logger);
                    log = logger;
                    Console.WriteLine("Successfully initialized GameServer log field");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error initializing GameServer log field: {ex.Message}");
            }
        }

        public BTFakeServer() : base(CreateTestConfiguration())
        {
            KeepActivitiesService = new DbKeepAcitivitesService();
        }

        private static GameServerConfiguration CreateTestConfiguration()
        {
            var config = new GameServerConfiguration();

            FileInfo configFile = new FileInfo("./testconfig.xml");

            if (configFile.Exists)
            {
                log.Info("Test configuration found at ./testconfig.xml");
                config.LoadFromXMLFile(configFile);
                log.Info("Loaded test configuration from file");
            }
            else
            {
                log.Info("No test configuration file found; using minimal defaults");
                // Set minimal required properties
                config.GMActionsLoggerName = "GMActions";
                config.CheatLoggerName = "Cheats";
                config.DualIPLoggerName = "DualIP";
                config.InventoryLoggerName = "Inventory";
                config.RootDirectory = Directory.GetCurrentDirectory();
            }


            return config;
        }

        public override bool Start()
        {
            return true;
        }

        public static void CreateInstance()
        {
            //Only one intance
            if (Instance != null)
                return;

            //Create the instance
            Configure();
            m_instance = new BTFakeServer();
        }
    }
}
