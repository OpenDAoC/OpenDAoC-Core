using System;
using System.Collections;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GameServerConsole;
using DOL.GS;
using DOL.GS.ServerProperties;
using DOL.GS.Versioning;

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

        /// <summary>
        /// Mock client for console commands
        /// </summary>
        private static GameClient _consoleClient;

        private bool _crashOnFail = false;

        private const string SocketPath = "/run/gameserver/cmd.sock";

        private static bool StartServer()
        {
            Console.WriteLine("Starting GameServer");
            bool start = GameServer.Instance.Start();
            return start;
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
                using var network = new NetworkStream(s);
                using var reader = new StreamReader(network, leaveOpen: true);
                string line;
                while ((line = await reader.ReadLineAsync()) != null)
                {
                    if (VersionProtocol.IsRequest(line))
                    {
                        // Internal protocol: exactly one newline-delimited request and one
                        // newline-delimited JSON response, followed by connection close.
                        using var writer = new StreamWriter(network, leaveOpen: true) { AutoFlush = true };
                        await writer.WriteAsync(VersionProtocol.CreateResponse(ApplicationVersion.Value));
                        return;
                    }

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

            if (parameters.ContainsKey("-crashonfail"))
                _crashOnFail = true;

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

            if (_crashOnFail && GameServer.Instance.ServerStatus == EGameServerStatus.GSS_Closed)
            {
                throw new ApplicationException("Server did not start properly.");
            }


            // Ctrl-C used to be handled by the web host's console lifetime, which owned the blocking call.
            Console.CancelKeyPress += static (_, e) =>
            {
                e.Cancel = true;
                GameServer.Instance?.Stop();
            };

            bool run = true;

            while (run)
            {
                string line = Console.ReadLine();

                if (line is null)
                {
                    // Service deployments may redirect stdin to /dev/null. Back off on EOF instead of
                    // spinning continuously, while still allowing input to resume if it becomes available.
                    Thread.Sleep(1000);
                    continue;
                }

                if (line.Length == 0)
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
                        ProcessCommand(line);
                        break;
                }
            }

            // [BT]
            try
            {
                if (File.Exists(SocketPath))
                    File.Delete(SocketPath);
            }
            catch { /* best-effort cleanup */ }

            GameServer.Instance?.Stop();
        }

        private static void ProcessCommand(string line)
        {
            try
            {
                if (line[0] != '/')
                    line = $"/{line}";

                EnsureConsoleClientIsInitialized();

                if (!ScriptMgr.HandleCommand(_consoleClient, $"&{line[1..]}"))
                {
                    ConsoleColor before = Console.ForegroundColor;
                    Console.ForegroundColor = ConsoleColor.Cyan;
                    Console.WriteLine($"Unknown command: {line}");
                    Console.ForegroundColor = before;
                }
            }
            catch (Exception e)
            {
                ConsoleColor before = Console.ForegroundColor;
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine(e.ToString());
                Console.ForegroundColor = before;
            }
        }

        private static void EnsureConsoleClientIsInitialized()
        {
            if (_consoleClient != null)
                return;

            _consoleClient = new(null)
            {
                Account = new()
                {
                    Name = "ConsoleAdmin",
                    Language = Properties.SERV_LANGUAGE,
                    PrivLevel = (uint) ePrivLevel.Admin
                },
                ClientState = GameClient.eClientState.Playing,
                Out = new ConsolePacketLib()
            };
            _consoleClient.Player = new(_consoleClient, null)
            {
                Name = _consoleClient.Account.Name,
                Realm = eRealm.None
            };
        }
    }
}
