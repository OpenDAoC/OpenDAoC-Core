using System;
using System.Collections;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GameServerConsole;
using DOL.GS;

namespace DOL.DOLServer.Actions
{
    /// <summary>
    /// Handles console start requests of the gameserver
    /// </summary>
    public class ConsoleStart : IAction
    {
        /// <summary>
        /// returns the name of this action
        /// </summary>
        public string Name
        {
            get { return "--start"; }
        }

        /// <summary>
        /// returns the syntax of this action
        /// </summary>
        public string Syntax
        {
            get { return "--start [-config=./config/serverconfig.xml]"; }
        }

        /// <summary>
        /// returns the description of this action
        /// </summary>
        public string Description
        {
            get { return "Starts the DOL server in console mode"; }
        }

        private bool crashOnFail = false;


        private const string SocketPath = "/run/gameserver/cmd.sock";

        private static bool StartServer()
        {
            Console.WriteLine("Starting GameServer");
            bool start = GameServer.Instance.Start();
            return start;
        }

        private static void ProcessCommand(string line)
        {
            if (line[0] != '/')
                line = $"/{line}";

            GameClient client = new(null);
            client.Out = new ConsolePacketLib();
            client.Account = new DOL.Database.DbAccount { PrivLevel = (uint)ePrivLevel.Admin };

            try
            {
                if (!ScriptMgr.HandleCommand(client, $"&{line[1..]}"))
                    Console.WriteLine($"Unknown command: {line}");
            }
            catch (Exception e)
            {
                Console.WriteLine(e.ToString());
            }
        }

        private static void StartSocketListener()
        {
            if (Environment.OSVersion.Platform != PlatformID.Unix)
                return;

            try
            {
                if (File.Exists(SocketPath))
                    File.Delete(SocketPath);

                UnixDomainSocketEndPoint endpoint = new(SocketPath);
                Socket server = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                server.Bind(endpoint);
                server.Listen(5);

                Console.WriteLine($"Command socket listening at {SocketPath}");

                _ = AcceptLoopAsync(server);
            }
            catch (Exception e)
            {
                Console.WriteLine($"Command socket unavailable ({e.Message}). Server will run without it.");
            }
        }

        private static async Task AcceptLoopAsync(Socket server)
        {
            while (true)
            {
                Socket conn;
                try { conn = await server.AcceptAsync(); }
                catch { break; }

                _ = HandleConnectionAsync(conn);
            }
        }

        private static async Task HandleConnectionAsync(Socket conn)
        {
            using var s = conn;
            try
            {
                using var reader = new StreamReader(new NetworkStream(s));
                string line;
                while ((line = await reader.ReadLineAsync()) != null)
                {
                    if (line.Length > 0)
                        ProcessCommand(line);
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"Command socket connection error: {e.Message}");
            }
        }

        public void OnAction(Hashtable parameters)
        {
            Console.WriteLine("Starting...");
            FileInfo configFile;
            FileInfo currentAssembly = null;
            if (parameters["-config"] != null)
            {
                Console.WriteLine("Using config file: " + parameters["-config"]);
                configFile = new FileInfo((String)parameters["-config"]);
            }
            else
            {
                currentAssembly = new FileInfo(Assembly.GetEntryAssembly().Location);
                Console.WriteLine("Loading config file from path!");
                string configPath = currentAssembly.DirectoryName + Path.DirectorySeparatorChar + "config" + Path.DirectorySeparatorChar + "serverconfig.xml";
                Console.WriteLine($"ConfigPath is {configPath}");
                configFile = new FileInfo(configPath);
            }
            if (parameters.ContainsKey("-crashonfail")) crashOnFail = true;

            var config = new GameServerConfiguration();
            if (configFile.Exists)
            {
                config.LoadFromXMLFile(configFile);
            }
            else
            {
                if (!configFile.Directory.Exists)
                    configFile.Directory.Create();
                config.SaveToXMLFile(configFile);
                if (File.Exists(currentAssembly.DirectoryName + Path.DirectorySeparatorChar + "DOLConfig.exe"))
                {
                    Console.WriteLine("No config file found, launching with default config and embedded database... (SQLite)");
                }
            }

            GameServer.CreateInstance(config);
            StartSocketListener();
            StartServer();

            if (crashOnFail && GameServer.Instance.ServerStatus == EGameServerStatus.GSS_Closed)
            {
                throw new ApplicationException("Server did not start properly.");
            }


            bool run = true;

            while (run)
            {
                string line = Console.ReadLine();

                if (line == null)
                    continue;

                switch (line.ToLower())
                {
                    case "exit":
                        run = false;
                        break;
                    case "clear":
                        Console.Clear();
                        break;
                    default:
                        {
                            if (line.Length <= 0)
                                break;

                            ProcessCommand(line);
                            break;
                        }
                }
            }

            try
            {
                if (File.Exists(SocketPath))
                    File.Delete(SocketPath);
            }
            catch { /* best-effort cleanup */ }

            GameServer.Instance?.Stop();
        }
    }
}
