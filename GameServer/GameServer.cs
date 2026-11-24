using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Blackthorn.GS;
using DOL.Config;
using DOL.Database;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS.AntiCheat;
using DOL.GS.Appeal;
using DOL.GS.Behaviour;
using DOL.GS.DatabaseUpdate;
using DOL.GS.Housing;
using DOL.GS.Keeps;
using DOL.GS.Metrics;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerTitles;
using DOL.GS.Quests;
using DOL.GS.ServerProperties;
using DOL.GS.ServerRules;
using DOL.GS.Services;
using DOL.GS.Versioning;
using DOL.Language;
using DOL.Logging;
using DOL.Mail;
using DOL.Network;
using DOL.Timing;
using Type = System.Type;

namespace DOL.GS
{
	/// <summary>
	/// Class encapsulates all game server functionality
	/// </summary>
	public class GameServer : BaseServer
	{
		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		protected static Logger log;

		#region Variables

		public DateTime StartupTime;

		/// <summary>
		/// Minute conversion from milliseconds
		/// </summary>
		protected const int MINUTE_CONV = 60000;

		/// <summary>
		/// The instance!
		/// </summary>
		protected static GameServer m_instance;

		/// <summary>
		/// The textwrite for log operations
		/// </summary>
		protected Logging.Logger m_cheatLog;

		/// <summary>
		/// The textwrite for log operations
		/// </summary>
		protected Logging.Logger m_dualIPLog;

		/// <summary>
		/// Database instance
		/// </summary>
		protected IObjectDatabase m_database;

		/// <summary>
		/// The textwrite for log operations
		/// </summary>
		protected Logging.Logger m_gmLog;

		/// <summary>
		/// The textwrite for log operations
		/// </summary>
		protected Logging.Logger m_inventoryLog;

		/// <summary>
		/// Holds instance of current server rules
		/// </summary>
		protected IServerRules m_serverRules;

		/// <summary>
		/// Holds the instance of the current keep manager
		/// </summary>
		protected IKeepManager m_keepManager;

		/// <summary>
		/// Holds the startSystemTick when server is up.
		/// </summary>
		protected int m_startTick;

		/// <summary>
		/// Game server status variable
		/// </summary>
		protected EGameServerStatus m_status;
		private int _stopRequested;

		private static long _udpInvalidSizeCount;
		private static long _udpInvalidChecksumCount;
		private static long _udpInvalidSessionCount;
		private static long _udpSourceMismatchCount;
		private static long _udpEndpointMismatchCount;

		public static long UdpInvalidSizeCount => Volatile.Read(ref _udpInvalidSizeCount);
		public static long UdpInvalidChecksumCount => Volatile.Read(ref _udpInvalidChecksumCount);
		public static long UdpInvalidSessionCount => Volatile.Read(ref _udpInvalidSessionCount);
		public static long UdpSourceMismatchCount => Volatile.Read(ref _udpSourceMismatchCount);
		public static long UdpEndpointMismatchCount => Volatile.Read(ref _udpEndpointMismatchCount);

		/// <summary>
		/// World save timer
		/// </summary>
		protected Timer m_timer;
		private readonly Lock _saveTimerLock = new();
		private Timer m_patchNotesTimer;
		private readonly Lock _patchNotesTimerLock = new();
		private readonly Lock _patchNotesLock = new();
		private readonly CancellationTokenSource _patchNotesShutdownTokenSource = new();

		/// <summary>
		/// A general logger for the server
		/// </summary>
		public Logging.Logger Log
		{
			get { return log; }
		}

		private const string DefaultPatchNotesFile = "patch-notes.md";
		private const string DefaultPatchNotesMessage = "No server news is currently available.";
		private const int PatchNotesRefreshIntervalMilliseconds = 60 * MINUTE_CONV;
		private static readonly HttpClient PatchNotesHttpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

		public List<string> PatchNotes = [DefaultPatchNotesMessage];
		private Dictionary<string, DiscordPatchNoteChannel> _patchNoteChannelMentions = new(StringComparer.Ordinal);
		public string LastPatchNotesPath { get; private set; }
		public string LastPatchNotesError { get; private set; }

		#endregion

		#region Properties
		/// <summary>
		/// Returns the instance
		/// </summary>
		public static GameServer Instance => m_instance;

		/// <summary>
		/// Retrieves the server configuration
		/// </summary>
		public new virtual GameServerConfiguration Configuration => base.Configuration as GameServerConfiguration;

		/// <summary>
		/// Gets the server status
		/// </summary>
		public EGameServerStatus ServerStatus
		{
			get { return m_status; }
		}

		/// <summary>
		/// Gets the server Scheduler
		/// </summary>
		public Scheduler.SimpleScheduler Scheduler { get; protected set; }

		/// <summary>
		/// Gets the server WorldManager
		/// </summary>
		public WorldManager WorldManager { get; protected set; }

		/// <summary>
		/// Gets the server PlayerManager
		/// </summary>
		public PlayerManager PlayerManager { get; protected set; }

		/// <summary>
		/// Gets the server NpcManager
		/// </summary>
		public NpcManager NpcManager { get; protected set; }

		public IKeepActivitiesService KeepActivitiesService { get; protected set; }

		protected virtual IServerRules ServerRulesImpl
		{
			get
			{
				if (Instance.m_serverRules == null)
				{
					Instance.m_serverRules = ScriptMgr.CreateServerRules(Instance.Configuration.ServerType);
					if (Instance.m_serverRules != null)
					{
						Instance.m_serverRules.Initialize();
					}
					else
					{
						if (log.IsErrorEnabled)
						{
							log.Error("ServerRules null on access and failed to create.");
						}
					}
				}
				return Instance.m_serverRules;
			}
		}

		/// <summary>
		/// Gets the current rules used by server
		/// </summary>
		public static IServerRules ServerRules => m_instance.ServerRulesImpl;

		public static IKeepManager KeepManager
		{
			get
			{
				if (Instance.m_keepManager == null)
				{
					Instance.StartKeepManager();
					if (Instance.m_keepManager == null && log.IsErrorEnabled)
					{
						log.Error("Could not get or start Keep Manager!");
					}
				}

				return Instance.m_keepManager;
			}
		}

		protected virtual IObjectDatabase DataBaseImpl
		{
			get
			{
				return Instance.m_database;
			}
		}

		/// <summary>
		/// Gets the database instance
		/// </summary>
		public static IObjectDatabase Database => m_instance.DataBaseImpl;

		/// <summary>
		/// Gets this Instance's Database
		/// </summary>
		public IObjectDatabase IDatabase
		{
			get { return m_database; }
		}

		/// <summary>
		/// Gets or sets the world save interval
		/// </summary>
		public int SaveInterval
		{
			get { return Configuration.SaveInterval; }
			set
			{
				Configuration.SaveInterval = value;
				if (m_timer != null)
					m_timer.Change(value * MINUTE_CONV, Timeout.Infinite);
			}
		}

		/// <summary>
		/// Gets the number of millisecounds elapsed since the GameServer started.
		/// </summary>
		public int TickCount
		{
			get { return Environment.TickCount - m_startTick; }
		}

		#endregion

		#region Initialization

		public static void LoadTestDouble(GameServer server) { m_instance = server; }

		/// <summary>
		/// Creates the gameserver instance
		/// </summary>
		/// <param name="config"></param>
		public static void CreateInstance(GameServerConfiguration config)
		{
			//Only one intance
			if (Instance != null)
				return;

			var logConfig = new FileInfo(config.LogConfigFile);

			if (!logConfig.Exists)
				ResourceUtil.ExtractResource("logconfig.xml", logConfig.FullName);

			if (!LoggerManager.Initialize(logConfig.FullName))
				return;

			Logger startupLogger = LoggerManager.Create(typeof(GameServer));
			if (startupLogger.IsInfoEnabled)
				startupLogger.Info($"Starting {ApplicationVersion.ServiceName} version {ApplicationVersion.Value}");

			//Create the instance
			m_instance = new GameServer(config);
		}
		#endregion

		#region Start
        DOL.GS.API.ApiHost WebServer = null;
        /// <summary>
        /// Starts the server
        /// </summary>
        /// <returns>True if the server was successfully started</returns>
        public override bool Start()
		{
			Stopwatch stopwatch = Stopwatch.StartNew();
			Task<bool> lineOfSightInitialization = null;

			try
			{
				if (!EconomyGuardService.CanStart(Configuration.RootDirectory))
					return false;

				//Manually set ThreadPool min thread count.
				ThreadPool.GetMinThreads(out int minWorkerThreads, out int minIOCThreads);
				ThreadPool.GetMaxThreads(out int maxWorkerThreads, out int maxIOCThreads);

				if (log.IsDebugEnabled)
				{
					log.Debug($"Default ThreadPool minworkthreads {minWorkerThreads} minIOCThreads {minIOCThreads} maxworkthreads {maxWorkerThreads} maxIOCThreads {maxIOCThreads}");
					log.DebugFormat("Starting Server, Memory is {0}MB", GC.GetTotalMemory(false) / 1024 / 1024);
				}

				m_status = EGameServerStatus.GSS_Closed;
				Thread.CurrentThread.Priority = ThreadPriority.Normal;

				AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;

				// -----------------------------------------------------------
				// Init Metrics
				if (!InitComponent(InitMetrics(), "Setup Metric Server"))
					return false;

				//---------------------------------------------------------------
				//Try to compile the Scripts
				if (!InitComponent(CompileScripts(), "Script compilation"))
					return false;

				//---------------------------------------------------------------
				//Try to init Server Properties
				if (!InitComponent(Properties.InitProperties, "Server Properties Lookup"))
					return false;

				//---------------------------------------------------------------
				// Load the RSA private key for client encryption when enabled.
				if (!InitComponent(RsaKeyTransport.Init(), "RSA Key Load"))
					return false;

				// -----------------------------------------------------------
				// Init Discord Client Manager
				if (!InitComponent(InitDiscordClientManager(), "Setup Discord Client Manager"))
					return false;

				//---------------------------------------------------------------
				//Try loading the commands
				if (!InitComponent(ScriptMgr.LoadCommands(), "Loading Commands"))
					return false;

				//---------------------------------------------------------------
				//Check and update the database if needed
				if (!UpdateDatabase())
					return false;

				// Build the realm money supply once, before players can log in. Runtime quotes use this
				// cache and successful wallet mutations keep it current without gameplay-path queries.
				if (!InitComponent(RealmMoneyExchangeService.Init(), "Realm Money Exchange Service"))
					return false;

				//---------------------------------------------------------------
				//Try to init the RSA key
				/* No Cryptlib currently
					if (log.IsInfoEnabled)
						log.Info("Generating RSA key, may take a minute, please wait...");
					if (!InitComponent(CryptLib168.GenerateRSAKey(), "RSA key generation"))
						return false;
				 */

				//---------------------------------------------------------------
				//Try to initialize the Scheduler
				if (!InitComponent(() => Scheduler = new Scheduler.SimpleScheduler(), "Scheduler Initialization"))
					return false;

				//---------------------------------------------------------------
				//Try to initialize the WorldManager
				if (!InitComponent(() => WorldManager = new WorldManager(this), "Instancied World Manager Initialization"))
					return false;

				//---------------------------------------------------------------
				//Try to initialize the PlayerManager
				if (!InitComponent(() => PlayerManager = new PlayerManager(this), "Player Manager Initialization"))
					return false;

				//---------------------------------------------------------------
				//Try to initialize the NpcManager
				if (!InitComponent(() => NpcManager = new NpcManager(this), "NPC Manager Initialization"))
					return false;

				//---------------------------------------------------------------
				//Try to start the Language Manager
				if (!InitComponent(LanguageMgr.Init(), "Multi Language Initialization"))
					return false;

				//Init the mail manager
				InitComponent(MailMgr.Init(), "Mail Manager Initialization");

				//---------------------------------------------------------------
				//Try to initialize the game loop
				if (!InitComponent(GameLoop.Init(), "GameLoop Init"))
					return false;

				//---------------------------------------------------------------
				//Try to initialize the service object store before regions are loaded
				if (!InitComponent(ServiceObjectStore.Init(), "Service Object Store Initialization"))
					return false;

				// Collision assets do not depend on region or mob data. Load them while
				// the world snapshot is read, then join before any keeps are created.
				lineOfSightInitialization = Task.Run(ServerLineOfSight.Init);

				//---------------------------------------------------------------
				//Try to initialize the WorldMgr in early state
				if (!InitComponent(WorldMgr.EarlyInit(out RegionData[] regionsData), "World Manager PreInitialization"))
					return false;

				//---------------------------------------------------------------
				//Try to initialize the Pathfinding Manager
				if (!InitComponent(PathfindingProvider.Init(), "Pathfinding Manager Initialization"))
					return false;

				//---------------------------------------------------------------
				//Try to initialize the script components
				if (!InitComponent(StartScriptComponents(), "Script components"))
					return false;

				//---------------------------------------------------------------
				//Load all faction managers
				if (!InitComponent(FactionMgr.Init(), "Faction Managers"))
					return false;

				//---------------------------------------------------------------
				//Load all calculators
				if (!InitComponent(GameLiving.LoadCalculators(), "GameLiving.LoadCalculators()"))
					return false;

				//---------------------------------------------------------------
				//Try to start the npc equipment
				if (!InitComponent(GameNpcInventoryTemplate.Init(), "Npc Equipment"))
					return false;

				//---------------------------------------------------------------
				//Try to start the Npc Templates Manager
				if (!InitComponent(NpcTemplateMgr.Init(), "Npc Templates Manager"))
					return false;

				//---------------------------------------------------------------
				//Load the house manager
				if (!InitComponent(HouseMgr.Start(), "House Manager"))
					return false;

				//---------------------------------------------------------------
				//Create the market cache
				if (!InitComponent(MarketCache.Initialize(), "Market Cache"))
					return false;

				//---------------------------------------------------------------
				//Load the region managers
				if (!InitComponent(WorldMgr.StartRegionMgrs(), "Region Managers"))
					return false;

				//---------------------------------------------------------------
				//Enable Worldsave timer now
				if (m_timer != null)
				{
					m_timer.Change(Timeout.Infinite, Timeout.Infinite);
					m_timer.Dispose();
				}
				m_timer = new Timer(SaveTimerProc, null, SaveInterval * MINUTE_CONV, Timeout.Infinite);
				if (log.IsInfoEnabled)
					log.Info("World save timer: true");

				//---------------------------------------------------------------
				//Load all boats
				if (!InitComponent(BoatMgr.LoadAllBoats(), "Boat Manager"))
					return false;

				//---------------------------------------------------------------
				//Load all guilds
				if (!InitComponent(GuildMgr.LoadAllGuilds(), "Guild Manager"))
					return false;

				//---------------------------------------------------------------
				//Load the keep manager
				if (!InitComponent(lineOfSightInitialization.GetAwaiter().GetResult(), "Server Line of Sight Initialization"))
					return false;

				if (!InitComponent(StartKeepManager(), "Keep Manager"))
					return false;

				//---------------------------------------------------------------
				//Load keep activities service
				if (!InitComponent(() => KeepActivitiesService = new DbKeepActivitiesService(), "Keep Activities Service"))
					return false;

                //---------------------------------------------------------------
                //Load supply camps
                if (!InitComponent(SupplyCampService.Instance.Load(), "Supply Camp Service"))
					return false;

				//---------------------------------------------------------------
				//Load scouting posts
				if (!InitComponent(ScoutingPostService.Instance.Load(), "Scouting Post Service"))
					return false;

                //---------------------------------------------------------------
                //Compute the initial exposed keeps
                if (!InitComponent(() => ExposedKeepService.Instance.Recompute(), "Exposed Keep Service"))
                    return false;

                if (!InitComponent(PvPKillLogService.Init(), "PvP Kill Log Service"))
                    return false;

                if (!InitComponent(AuditLogService.Init(), "Audit Log Service"))
                    return false;

                if (!InitComponent(EconomyGuardService.Init(), "Economy Exploit Guard"))
                    return false;

                if (!InitComponent(CommandUsageStatsService.Init(), "Command Usage Stats Service"))
                    return false;

                if (!InitComponent(ActionTimingPersistenceService.Init(), "Action Timing Persistence Service"))
                    return false;

                if (!InitComponent(PvPFightTrackingService.Init(), "PvP Fight Tracking Service"))
                    return false;

                if (!InitComponent(EloRatingService.Init(), "ELO Rating Service"))
                    return false;

                if (!InitComponent(FeatureFlagService.Init(), "Feature Flag Service"))
                    return false;

				//---------------------------------------------------------------
				//Load the door manager
				if (!InitComponent(DoorMgr.Init(), "Door Manager"))
					return false;

				//---------------------------------------------------------------
				//Load the area manager
				if (!InitComponent(AreaMgr.LoadAllAreas(), "Areas"))
					return false;

				//---------------------------------------------------------------
				//Try to initialize the WorldMgr
				if (!InitComponent(WorldMgr.Init(regionsData), "World Manager Initialization"))
					return false;
				regionsData = null;

				//---------------------------------------------------------------
				//Load the relic manager
				if (!InitComponent(RelicMgr.Init(), "Relic Manager"))
					return false;

				//---------------------------------------------------------------
				//Load all crafting managers
				if (!InitComponent(CraftingMgr.Init(), "Crafting Managers"))
					return false;

				//---------------------------------------------------------------
				//Load player titles manager
				if (!InitComponent(PlayerTitleMgr.Init(), "Player Titles Manager"))
					return false;

				//---------------------------------------------------------------
				//Load player titles manager
				if (!InitComponent(AppealMgr.Init(), "Appeal Manager"))
					return false;

				//---------------------------------------------------------------
				//Load behaviour manager
				if (!InitComponent(BehaviourMgr.Init(), "Behaviour Manager"))
					return false;

				//Load the quest managers if enabled
				if (Properties.LOAD_QUESTS)
				{
					if (!InitComponent(QuestMgr.Init(), "Quest Manager"))
						return false;
				}
				else if (log.IsInfoEnabled)
					log.InfoFormat("Not Loading Quest Manager : Obeying Server Property <load_quests> - {0}", Properties.LOAD_QUESTS);

				//---------------------------------------------------------------
				//Initialize global quest generation mob tracking
				if (!InitComponent(() => QuestGen.InitializeGlobalUsedMobs(), "Quest Generation Mob Tracking"))
					return false;

				//---------------------------------------------------------------
				//Notify our scripts that everything went fine!
				GameEventMgr.Notify(ScriptEvent.Loaded);

				//---------------------------------------------------------------
				//Set the GameServer StartTick
				m_startTick = Environment.TickCount;

				//---------------------------------------------------------------
				//Notify everyone that the server is now started!
				GameEventMgr.Notify(GameServerEvent.Started, this);

				//---------------------------------------------------------------
				//Try to start the base server (open server port for connections)
				if (!InitComponent(base.Start(), "base.Start()"))
					return false;

				// Browser clients reach the game port through WebSockets (websocket_bridge_port).
				IPAddress gameIp = Configuration.IP.Equals(IPAddress.Any) || Configuration.IP.Equals(IPAddress.IPv6Any) ? IPAddress.Loopback : Configuration.IP;
				InitComponent(Network.WebSocketGameBridge.Start(new IPEndPoint(gameIp, Configuration.Port)), "WebSocketGameBridge Start");
				if (!InitComponent(StatPrint.Init(), "StatPrint Init"))
					return false;

                if (!InitComponent(TriggerManager.Load(), "TriggerManager Init"))
                    return false;

				// Player quest reconstruction depends on this cache. Build it completely before
				// changing the server status to open and allowing character logins to proceed.
				if (Properties.LOAD_REWARD_QUESTS)
				{
					if (!InitComponent(GameObject.FillDataQuestCache, "Data Quest Cache"))
						return false;
				}
				else if (log.IsInfoEnabled)
					log.Info("Not Loading Data Quest Cache: obeying Server Property <load_reward_quests> - false");

				// Login rebuilds every zone's exploration progress, so the named rosters have to be
				// complete before the first character can connect.
				if (!InitComponent(ExplorationProgressService.BuildNamedRosters(), "Named Rosters"))
					return false;

				// Hydration overlaps the remaining script handlers and cache builds,
				// but must finish before players can change leaderboard state.
				if (!InitComponent(AchievementGuardService.WaitForStartupHydration, "Achievement Guard Leaderboards"))
					return false;

                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced);

				// While the game runs, avoid blocking full collections where the runtime can (background GC
				// does the work instead): /diag perf showed single gen2 pauses near a second at 2,000 players.
				System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;

				if (log.IsInfoEnabled)
					log.Info($"GarbageCollection IsServerGC: {System.Runtime.GCSettings.IsServerGC}, latency mode {System.Runtime.GCSettings.LatencyMode}" );

				GameLoop.Start();

				//---------------------------------------------------------------
				//Open the server, players can now connect
				m_status = EGameServerStatus.GSS_Open;
				StartupTime = DateTime.Now;

                // Initialize Discord Gateway Service (for bot commands like !online)
                if (DiscordRuntimeSettings.NotificationsEnabled &&
                    (!string.IsNullOrEmpty(Properties.DISCORD_BOT_TOKEN) ||
                     !string.IsNullOrEmpty(Properties.DISCORD_NOTIFICATION_BOT_TOKEN)))
                {
                    Task.Run(DiscordService.Initialize).ContinueWith(t =>
                    {
                        if (t.IsFaulted)
                            log.Error($"Failed to initialize Discord Gateway service: {t.Exception?.InnerException?.Message}", t.Exception);
                    });
                    log.Info("Discord Gateway service initialization started");
                }

                System.Diagnostics.Debug.WriteLine($"Auto start path {ServerProperties.Properties.AUTO_START_GAME_PATH}");

                if (!string.IsNullOrEmpty(ServerProperties.Properties.AUTO_START_GAME_PATH))
                {

                    string command = ServerProperties.Properties.AUTO_START_GAME_PATH.Replace("game1127.dll", "") + "\\connect.exe game1127.dll " + "127.0.0.1" + " " + ServerProperties.Properties.AUTO_START_GAME_USERNAME + " " + ServerProperties.Properties.AUTO_START_GAME_PASSWORD;
                    Process PlayProcess;
                    var ProcessInfo = new ProcessStartInfo("cmd.exe", "/K " + command);
                    ProcessInfo.WindowStyle = ProcessWindowStyle.Hidden;
                    ProcessInfo.UseShellExecute = true;
                    PlayProcess = Process.Start(ProcessInfo);
                    System.Diagnostics.Debug.WriteLine($"Auto started game {command}");
                    log.Info($"Auto start game {command}");
                }
                log.Info($"Did we auto start?{ServerProperties.Properties.AUTO_START_GAME_PATH}");


                if (Properties.ATLAS_API)
                {
					log.Info($"Trying to start WebServer");
                    WebServer = new DOL.GS.API.ApiHost();
					log.Info("Game WebAPI open for connections.");
				}

				LoadPatchNotes();
				StartPatchNotesRefreshTimer();

				if (log.IsInfoEnabled)
					log.Info($"GameServer startup completed in {stopwatch.Elapsed.TotalSeconds:F3} seconds");

				return true;
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error("Failed to start the server", e);

				return false;
			}
			finally
			{
				// An earlier component may fail while collision workers are still loading.
				// Do not leave them publishing assets after this startup attempt returns.
				lineOfSightInitialization?.GetAwaiter().GetResult();
			}
		}

		/// <summary>
		/// Setup Metrics, this includes running a dedicated Kestrel Server for prometheus endpoints
		/// and also starting the MetricsCollector
		/// </summary>
		private static bool InitMetrics()
		{
			try
			{
				if (!Instance.Configuration.MetricsEnabled)
					return true;

				MeterRegistry.RegisterMeterProviders();
				return true;
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error(e);

				return false;
			}
		}

		private static bool InitDiscordClientManager()
		{
			try
			{
				DiscordClientManager.Initialize();
				return true;
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error(e);

				return false;
			}
		}

		public void LoadPatchNotes()
		{
			// The file is local, so loading it synchronously guarantees the server opens with real patch notes.
			TryLoadPatchNotesFile();

			// Discord and the remote URL are network calls, let them upgrade the cached notes in the background.
			_ = RefreshPatchNotesAsync(reason: "server startup", cancellationToken: _patchNotesShutdownTokenSource.Token);
		}

		private async Task RefreshPatchNotesAsync(string reason, CancellationToken cancellationToken)
		{
			try
			{
				DiscordPatchNotesResult discordResult = await RefreshPatchNotesFromDiscordAsync(reason, cancellationToken);

				if (discordResult.Success)
					return;

				if (log.IsWarnEnabled)
					log.Warn($"Patch notes refresh ({reason}) did not use Discord: {discordResult.Message}");

				// The remote URL is only a last resort, behind Discord and the local file.
				if (!HasDefaultPatchNotes())
					return;

				await RefreshPatchNotesFromUrlAsync(cancellationToken);
			}
			catch (OperationCanceledException) { }
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error($"{nameof(RefreshPatchNotesAsync)} ({reason})", e);
			}
		}

		private async Task RefreshPatchNotesFromUrlAsync(CancellationToken cancellationToken)
		{
			string url = Properties.PATCH_NOTES_URL;

			if (string.IsNullOrEmpty(url))
				return;

			try
			{
				string response = await PatchNotesHttpClient.GetStringAsync(url, cancellationToken);
				List<string> patchNotes = FormatPatchNotes(response);

				if (patchNotes.Count == 0)
					return;

				SetPatchNotes(patchNotes, url);

				if (log.IsInfoEnabled)
					log.Info($"Patch notes updated from remote URL: {url}");
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
			catch (Exception e)
			{
				SetPatchNotesError(url, $"Cannot retrieve patch notes from URL: {url}. {e.Message}");
				log.Debug(LastPatchNotesError);
			}
		}

		public List<string> GetPatchNotesForDisplay(GameClient client = null)
		{
			if (HasDefaultPatchNotes())
				TryLoadPatchNotesFile();

			if (client != null)
            {
				// user does not have launcher connected, send other way
                client.Out.SendCustomTextWindow("Patch Notes", GetPatchNotesSnapshot());
                return new();
            }

            return GetPatchNotesSnapshot();
		}

		public (List<string> PatchNotes, Dictionary<string, DiscordPatchNoteChannel> ChannelMentions) GetPatchNotesWindowData()
		{
			if (HasDefaultPatchNotes())
				TryLoadPatchNotesFile();

			lock (_patchNotesLock)
				return (
					PatchNotes.ToList(),
					new(_patchNoteChannelMentions, StringComparer.Ordinal));
		}

		public async Task<string> ReloadPatchNotesFromDiscordAsync()
		{
			DiscordPatchNotesResult result = await RefreshPatchNotesFromDiscordAsync(
				reason: "GM /notes",
				cancellationToken: _patchNotesShutdownTokenSource.Token);

			return result.Success ? result.Message : $"{result.Message} Showing cached patch notes.";
		}

		public bool ReloadPatchNotesFile(out string message)
		{
			bool loaded = TryLoadPatchNotesFile();
			(string source, string error) = GetPatchNotesStatus();
			message = loaded
				? $"Patch notes loaded from: {source}"
				: error;
			return loaded;
		}

		private async Task<DiscordPatchNotesResult> RefreshPatchNotesFromDiscordAsync(string reason, CancellationToken cancellationToken)
		{
			DiscordPatchNotesResult result = await DiscordPatchNotesService.FetchAsync(cancellationToken: cancellationToken);

			if (!result.Success)
			{
				if (log.IsDebugEnabled)
					log.Debug($"{reason}: {result.Message}");

				return result;
			}

			SetPatchNotes(result.Lines, result.Source, result.ChannelMentions);

			if (log.IsInfoEnabled)
				log.Info($"Patch notes updated from {result.Source} ({reason}).");

			return result;
		}

		private void StartPatchNotesRefreshTimer()
		{
			if (!DiscordPatchNotesService.HasMinimumConfiguration)
				return;

			lock (_patchNotesTimerLock)
			{
				if (m_patchNotesTimer != null)
					return;

				m_patchNotesTimer = new Timer(PatchNotesRefreshTimerProc, null, PatchNotesRefreshIntervalMilliseconds, PatchNotesRefreshIntervalMilliseconds);
			}

			if (log.IsInfoEnabled)
				log.Info("Discord patch notes refresh timer: true");
		}

		private void StopPatchNotesRefreshTimer()
		{
			lock (_patchNotesTimerLock)
			{
				if (m_patchNotesTimer == null)
					return;

				m_patchNotesTimer.Change(Timeout.Infinite, Timeout.Infinite);
				m_patchNotesTimer.Dispose();
				m_patchNotesTimer = null;
			}
		}

		private void PatchNotesRefreshTimerProc(object sender)
		{
			_ = RefreshPatchNotesAsync(reason: "hourly refresh", cancellationToken: _patchNotesShutdownTokenSource.Token);
		}

		private bool TryLoadPatchNotesFile()
		{
			List<string> searchedPaths = ResolvePatchNotesPath(Properties.PATCH_NOTES_FILE).ToList();
			string path = searchedPaths.FirstOrDefault(File.Exists);

			try
			{
				if (string.IsNullOrEmpty(path))
				{
					SetPatchNotesError(null, $"Cannot retrieve patch notes from file; no patch notes file was found. Searched: {string.Join("; ", searchedPaths)}");
					log.Debug(LastPatchNotesError);
					return false;
				}

				List<string> patchNotes = FormatPatchNotes(File.ReadAllText(path));

				if (patchNotes.Count == 0)
					return false;

				SetPatchNotes(patchNotes, path);
				log.Debug($"Patch notes updated from file: {path}");
				return true;
			}
			catch (Exception e)
			{
				SetPatchNotesError(path, $"Cannot retrieve patch notes from file: {path}. {e.Message}");
				log.Debug(LastPatchNotesError);
				return false;
			}
		}

		private void SetPatchNotes(
			List<string> patchNotes,
			string source,
			IReadOnlyDictionary<string, DiscordPatchNoteChannel> channelMentions = null)
		{
			if (patchNotes == null || patchNotes.Count == 0)
				return;

			lock (_patchNotesLock)
			{
				PatchNotes = patchNotes.ToList();
				_patchNoteChannelMentions = channelMentions == null
					? new(StringComparer.Ordinal)
					: new(channelMentions, StringComparer.Ordinal);
				LastPatchNotesPath = source;
				LastPatchNotesError = null;
			}
		}

		private void SetPatchNotesError(string source, string error)
		{
			lock (_patchNotesLock)
			{
				LastPatchNotesPath = source;
				LastPatchNotesError = error;
			}
		}

		private bool HasDefaultPatchNotes()
		{
			lock (_patchNotesLock)
				return PatchNotes.Count == 1 && PatchNotes[0] == DefaultPatchNotesMessage;
		}

		private List<string> GetPatchNotesSnapshot()
		{
			lock (_patchNotesLock)
				return PatchNotes.ToList();
		}

		private (string Source, string Error) GetPatchNotesStatus()
		{
			lock (_patchNotesLock)
				return (LastPatchNotesPath, LastPatchNotesError);
		}

		private IEnumerable<string> ResolvePatchNotesPath(string fileName)
		{
			fileName = string.IsNullOrWhiteSpace(fileName) ? DefaultPatchNotesFile : fileName.Trim();

			if (string.IsNullOrWhiteSpace(fileName))
				yield break;

			string path = Environment.ExpandEnvironmentVariables(fileName.Trim());

			if (Path.IsPathRooted(path))
			{
				yield return path;
				yield break;
			}

			string[] basePaths =
			[
				Configuration.RootDirectory,
				AppContext.BaseDirectory,
				Directory.GetCurrentDirectory(),
				Path.GetFullPath(Path.Combine(Configuration.RootDirectory, ".."))
			];

			foreach (string basePath in basePaths.Where(static p => !string.IsNullOrWhiteSpace(p)).Distinct())
				yield return Path.Combine(basePath, path);
		}

		private static List<string> FormatPatchNotes(string patchNotes)
		{
			if (string.IsNullOrWhiteSpace(patchNotes))
				return [];

			return patchNotes
				.Replace("\r\n", "\n")
				.Replace('\r', '\n')
				.Split('\n')
				.ToList();
		}

		/// <summary>
		/// Logs unhandled exceptions
		/// </summary>
		/// <param name="sender"></param>
		/// <param name="e"></param>
		private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
		{
			log.Fatal("Unhandled exception!\n" + e.ExceptionObject);
			if (e.IsTerminating)
				LoggerManager.Stop();
		}

		/// <summary>
		/// Recompiles or loads the scripts dll
		/// </summary>
		/// <returns></returns>
		public bool CompileScripts()
		{
			string scriptDirectory = Path.Combine(Configuration.RootDirectory, "scripts");
			if (!Directory.Exists(scriptDirectory))
				Directory.CreateDirectory(scriptDirectory);

			bool compiled = false;

			// Check if Configuration Forces to use Pre-Compiled Game Server Scripts Assembly
			if (!Configuration.EnableCompilation)
			{
				if (log.IsInfoEnabled)
					log.Info("Script Compilation Disabled in Server Configuration, Loading pre-compiled Assembly...");

				if (File.Exists(Configuration.ScriptCompilationTarget))
				{
					ScriptMgr.LoadAssembly(Configuration.ScriptCompilationTarget);
				}
				else
				{
					if (log.IsWarnEnabled)
						log.WarnFormat("Compilation Disabled - Could not find pre-compiled Assembly : {0} - Server starting without Scripts Assembly!", Configuration.ScriptCompilationTarget);
				}

				compiled = true;
			}
			else
			{
				compiled = ScriptMgr.CompileScripts(false, scriptDirectory, Configuration.ScriptCompilationTarget, Configuration.AdditionalScriptAssemblies);
			}

			if (compiled)
			{
				//---------------------------------------------------------------
				//Register Script Tables
				if (log.IsInfoEnabled)
					log.Info("GameServerScripts Tables Initializing...");

				try
				{
					// Walk through each assembly in scripts
					foreach (Assembly asm in ScriptMgr.Scripts)
					{
						// Walk through each type in the assembly
						foreach (Type type in asm.GetTypes())
						{
							if (type.IsClass != true || !typeof(DataObject).IsAssignableFrom(type))
								continue;

							object[] attrib = type.GetCustomAttributes(typeof(DataTable), false);
							if (attrib.Length > 0)
							{
								if (log.IsInfoEnabled)
									log.Info("Registering Scripts table: " + type.FullName);

								GameServer.Database.RegisterDataObject(type);
							}
						}
					}
				}
				catch (DatabaseException dbex)
				{
					if (log.IsErrorEnabled)
						log.Error("Error while registering Script Tables", dbex);

					return false;
				}

				if (log.IsInfoEnabled)
					log.Info("GameServerScripts Database Tables Initialization: true");

				return true;
			}

			return false;
		}

		/// <summary>
		/// Initialize all script components
		/// </summary>
		/// <returns>true if successfull, false if not</returns>
		protected bool StartScriptComponents()
		{
			try
			{
				//---------------------------------------------------------------
				//Create the server rules
				m_serverRules = ScriptMgr.CreateServerRules(Configuration.ServerType);
				m_serverRules.Initialize();

				if (log.IsInfoEnabled)
					log.Info("Server rules: true");

				//---------------------------------------------------------------
				//Load the skills
				SkillBase.LoadSkills();
				if (log.IsInfoEnabled)
					log.Info("Loading skills: true");

				//---------------------------------------------------------------
				//Register all event handlers
				foreach (Assembly asm in ScriptMgr.GameServerScripts)
				{
					GameEventMgr.RegisterGlobalEvents(asm, typeof(GameServerStartedEventAttribute), GameServerEvent.Started);
					GameEventMgr.RegisterGlobalEvents(asm, typeof(GameServerStoppedEventAttribute), GameServerEvent.Stopped);
					GameEventMgr.RegisterGlobalEvents(asm, typeof(ScriptLoadedEventAttribute), ScriptEvent.Loaded);
					GameEventMgr.RegisterGlobalEvents(asm, typeof(ScriptUnloadedEventAttribute), ScriptEvent.Unloaded);
				}
				if (log.IsInfoEnabled)
					log.Info("Registering global event handlers: true");
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error("StartScriptComponents", e);
				return false;
			}
			//---------------------------------------------------------------
			return true;
		}

		/// <summary>
		/// Find the keep manager and start it
		/// </summary>
		/// <returns></returns>
		protected bool StartKeepManager()
		{
			Type keepManager = null;

			// first search in scripts
			foreach (Assembly script in ScriptMgr.Scripts)
			{
				foreach (Type type in script.GetTypes())
				{
					if (type.IsClass == false) continue;
					if (type.GetInterface("DOL.GS.Keeps.IKeepManager") == null) continue;

					// look for attribute
					try
					{
						object[] objs = type.GetCustomAttributes(typeof(KeepManagerAttribute), false);
						if (objs.Length == 0) continue;

						// found a keep manager, use it
						keepManager = type;
						break;
					}
					catch (Exception e)
					{
						if (log.IsErrorEnabled)
							log.Error("StartKeepManager, Script Search", e);
					}

					if (keepManager != null) break;
				}
			}

			if (keepManager == null)
			{
				// second search in gameserver
				foreach (Type type in Assembly.GetAssembly(typeof(GameServer)).GetTypes())
				{
					if (type.IsClass == false) continue;
					if (type.GetInterface("DOL.GS.Keeps.IKeepManager") == null) continue;

					// look for attribute
					try
					{
						object[] objs = type.GetCustomAttributes(typeof(KeepManagerAttribute), false);
						if (objs.Length == 0) continue;

						// found a keep manager, use it
						keepManager = type;
						break;
					}
					catch (Exception e)
					{
						if (log.IsErrorEnabled)
							log.Error("StartKeepManager, GameServer Search", e);
					}
					if (keepManager != null) break;
				}

			}

			if (keepManager != null)
			{
				try
				{
					IKeepManager manager = Activator.CreateInstance(keepManager, null) as IKeepManager;

					if (log.IsInfoEnabled)
						log.Info("Found KeepManager " + manager.GetType().FullName);

					m_keepManager = manager;
				}
				catch (Exception e)
				{
					if (log.IsErrorEnabled)
						log.Error("StartKeepManager, CreateInstance", e);
				}
			}

			if (m_keepManager == null)
			{
				m_keepManager = new DefaultKeepManager();

				if (m_keepManager != null)
				{
					if (log.IsWarnEnabled)
						log.Warn("No Keep manager found, using " + m_keepManager.GetType().FullName);
				}
				else
				{
					if (log.IsErrorEnabled)
						log.Error("Cannot create Keep manager!");

					return false;
				}
			}

			return m_keepManager.Load();
		}

		/// <summary>
		/// Do any required updates to the database
		/// </summary>
		/// <returns>true if all went fine, false if errors</returns>
		protected virtual bool UpdateDatabase()
		{
			bool result = true;
			try
			{
				if (log.IsInfoEnabled)
					log.Info("Checking database for updates ...");

				foreach (Assembly asm in ScriptMgr.GameServerScripts)
				{

					foreach (Type type in asm.GetTypes())
					{
						if (!type.IsClass)
							continue;
						if (!typeof(IDatabaseUpdater).IsAssignableFrom(type))
							continue;

						object[] attributes = type.GetCustomAttributes(typeof(DatabaseUpdateAttribute), false);
						if (attributes.Length <= 0)
							continue;

						try
						{
							var instance = Activator.CreateInstance(type) as IDatabaseUpdater;
							instance.Update();
						}
						catch (Exception uex)
						{
							if (log.IsErrorEnabled)
								log.ErrorFormat("Error While Updating Database with Script {0} - {1}", type, uex);

							result = false;
						}
					}
				}
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error("Error checking/updating database: ", e);

				return false;
			}

			if (log.IsInfoEnabled)
				log.Info("Database update complete.");

			return result;
		}

		/// <summary>
		/// Prints out some text info on component initialisation
		/// and stops the server again if the component failed
		/// </summary>
		/// <param name="componentInitState">The state</param>
		/// <param name="text">The text to print</param>
		/// <returns>false if startup should be interrupted</returns>
		protected bool InitComponent(bool componentInitState, string text)
		{
			if (log.IsDebugEnabled)
				log.DebugFormat("Start Memory {0}: {1}MB", text, GC.GetTotalMemory(false) / 1024 / 1024);

			if (log.IsInfoEnabled)
				log.InfoFormat("{0}: {1}", text, componentInitState);

			if (!componentInitState)
				Stop();

			if (log.IsDebugEnabled)
				log.DebugFormat("Finish Memory {0}: {1}MB", text, GC.GetTotalMemory(false) / 1024 / 1024);

			return componentInitState;
		}

		protected bool InitComponent(Action componentInitMethod, string text)
		{
			if (log.IsDebugEnabled)
				log.DebugFormat("Start Memory {0}: {1}MB", text, GC.GetTotalMemory(false) / 1024 / 1024);

			bool componentInitState = false;
			try
			{
				componentInitMethod();
				componentInitState = true;
			}
			catch (Exception ex)
			{
				if (log.IsErrorEnabled)
					log.ErrorFormat("{0}: Error While Initialization\n{1}", text, ex);
			}

			if (log.IsInfoEnabled)
				log.InfoFormat("{0}: {1}", text, componentInitState);

			if (!componentInitState)
				Stop();

			if (log.IsDebugEnabled)
				log.DebugFormat("Finish Memory {0}: {1}MB", text, GC.GetTotalMemory(false) / 1024 / 1024);

			return componentInitState;
		}
		#endregion

		#region Stop

		public void Close()
		{
			m_status = EGameServerStatus.GSS_Closed;
		}

		public void Open()
		{
			m_status = EGameServerStatus.GSS_Open;
		}

		/// <summary>
		/// Stops the server, disconnects all clients, and writes the database to disk
		/// </summary>
		public override void Stop()
		{
			// Emergency containment can race a scheduled or administrative shutdown.
			if (Interlocked.Exchange(ref _stopRequested, 1) != 0)
				return;

			if (log.IsInfoEnabled)
				log.Info("Stopping server...");

			// Stop new clients from logging in.
			m_status = EGameServerStatus.GSS_Closed;

			if (log.IsInfoEnabled)
				log.Info("No longer accepting incoming connections");

			StopPatchNotesRefreshTimer();
			_patchNotesShutdownTokenSource.Cancel();

			// Shutdown Discord Gateway service
            if (!string.IsNullOrEmpty(Properties.DISCORD_BOT_TOKEN) ||
                !string.IsNullOrEmpty(Properties.DISCORD_NOTIFICATION_BOT_TOKEN))
			{
				try
				{
					Task.Run(DOL.GS.Services.DiscordService.Shutdown).GetAwaiter().GetResult();
					log.Info("Discord Gateway service shut down");
				}
				catch (Exception exception)
				{
					log.Error($"Failed to shutdown Discord Gateway service: {exception.Message}", exception);
				}
			}

			GameLoop.Stop();
			GameEventMgr.Notify(ScriptEvent.Unloaded);
			GameEventMgr.Notify(GameServerEvent.Stopped, this);
			GameEventMgr.RemoveAllHandlers();
			WorldMgr.Exit();
			Scheduler?.Shutdown();
			Scheduler = null;
			m_serverRules = null;

			// Stop the save timer and save manually.
			if (m_timer != null)
			{
				m_timer.Change(Timeout.Infinite, Timeout.Infinite);
				m_timer.Dispose();
				m_timer = null;
				SaveTimerProc(null);
			}

			Network.WebSocketGameBridge.Stop();
			base.Stop();

			if (log.IsInfoEnabled)
				log.Info("Stopped");

			// Players are saved and gone; write the exploration discoveries still queued.
			ExplorationStorageService.ShutdownWriter(TimeSpan.FromSeconds(30));
			MapFog.MapFogStorage.Shutdown(TimeSpan.FromSeconds(15));
			RealmStandingService.ShutdownSaveWriter(TimeSpan.FromSeconds(30));

			// Drain audit events after gameplay, disconnect, and save cleanup have completed.
			EconomyGuardService.Shutdown();
			AuditLogService.Shutdown();

			// Stop the logger manager last, so that all logs are flushed.
			LoggerManager.Stop();
			Environment.Exit(0);
		}

		#endregion

		#region Client

		/// <summary>
		/// Creates a new client
		/// </summary>
		/// <returns>An instance of a new client</returns>
		protected override BaseClient GetNewClient(Socket socket)
		{
			var client = new GameClient(socket);
			GameEventMgr.Notify(GameClientEvent.Created, client);
			client.UdpConfirm = false;

			return client;
		}

		protected override bool OnUdpReceive(byte[] buffer, int size, UdpSource source)
		{
			if (m_status is not EGameServerStatus.GSS_Open)
				return false;

			// The header includes the two checksum bytes at the end of the datagram.
			if (size < GSPacketIn.HDR_SIZE || size > buffer.Length)
			{
				Interlocked.Increment(ref _udpInvalidSizeCount);
				return false;
			}

			int checksumOffset = size - 2;
			int packetCheck = (buffer[checksumOffset] << 8) | buffer[checksumOffset + 1];
			int calculatedCheck = PacketProcessor.CalculateChecksum(buffer, 0, size - 2);

			if (packetCheck != calculatedCheck)
			{
				Interlocked.Increment(ref _udpInvalidChecksumCount);

				if (log.IsDebugEnabled)
					log.Debug($"Bad UDP packet checksum (packet:0x{packetCheck:X4} calculated:0x{calculatedCheck:X4})");

				return false;
			}

			// There is no padding. The declared payload size plus the header must match the datagram exactly.
			int declaredPayloadSize = GSPacketIn.GetPacketSize(buffer, 0);

			if (declaredPayloadSize + GSPacketIn.HDR_SIZE != size)
			{
				Interlocked.Increment(ref _udpInvalidSizeCount);
				return false;
			}

			ushort sessionId = GSPacketIn.GetPacketSessionID(buffer, 0);
			GameClient client = ClientService.Instance.GetClientBySessionId(sessionId);

			if (client == null)
			{
				Interlocked.Increment(ref _udpInvalidSessionCount);

				if (log.IsDebugEnabled)
					log.Debug($"Got an UDP packet from an invalid client ID (id: {sessionId}) (source: {source})");

				return false;
			}

			// A UDP datagram must originate from the same host as the client's TCP connection.
			// Client using a TCP-only proxy will fallback to TCP for all communication.
			if (!source.Matches(client.TcpAddress))
			{
				Interlocked.Increment(ref _udpSourceMismatchCount);

				if (log.IsDebugEnabled)
					log.Debug($"Got an UDP packet from an unexpected source (id: {sessionId}) (source: {source}) (expected: {client.TcpAddress})");

				return false;
			}

			// The packet is valid enough to be processed by the game loop. Ownership of the buffer
			// is transferred to the posted action, which must call `ReleaseUdpPacketBuffer`.
			ClientService.Instance.Post(static state => ProcessUdpPacket(state), new UdpReceiveState(buffer, size, source, sessionId));
			return true;
		}

		private static void ProcessUdpPacket(UdpReceiveState state)
		{
			try
			{
				GameClient client = ClientService.Instance.GetClientBySessionId(state.SessionId);

				// The client may have disconnected between the network-thread validation and this tick.
				if (client == null || !state.Source.Matches(client.TcpAddress))
					return;

				if (client.UdpEndPoint == null)
				{
					client.UdpEndPoint = state.Source.ToIPEndPoint();
					client.UdpConfirm = false;
				}

				if (!state.Source.Matches(client.UdpEndPoint))
				{
					Interlocked.Increment(ref _udpEndpointMismatchCount);

					if (log.IsDebugEnabled)
						log.Debug($"Got an UDP packet from an unexpected endpoint (id: {state.SessionId}) (source: {state.Source}) (expected: {client.UdpEndPoint})");

					return;
				}

				GSPacketIn packet = GameLoop.GetObjectForTick<GSPacketIn>().Init();

				try
				{
					packet.Load(state.Buffer, 0, state.Size);
					client.PacketProcessor.ProcessInboundPacket(packet);
				}
				finally
				{
					packet.ReleasePooledObject();
				}
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
					log.Error(e);
			}
			finally
			{
				Instance.ReturnUdpPacketBuffer(state.Buffer);
			}
		}

		private readonly record struct UdpReceiveState(byte[] Buffer, int Size, UdpSource Source, ushort SessionId);

		#endregion

		#region Logging

		/// <summary>
		/// Writes a line to the gm log file
		/// </summary>
		/// <param name="text">the text to log</param>
		public void LogGMAction(string text, string author = "")
		{
			m_gmLog.Info(text);

			if (string.IsNullOrEmpty(author))
			{
				int accountStart = text.IndexOf('(');
				int accountEnd = accountStart < 0 ? -1 : text.IndexOf(')', accountStart + 1);
				if (accountStart >= 0 && accountEnd > accountStart + 1)
					author = text.Substring(accountStart + 1, accountEnd - accountStart - 1);
			}

			try
			{
				if (!m_database.AddObject(new DbGMAction
				{
					CreatedAt = DateTime.UtcNow,
					Author = author,
					Action = text
				}))
				{
					log.Error("Could not persist GM action to the database.");
				}
			}
			catch (Exception exception)
			{
				log.Error("Could not persist GM action to the database.", exception);
			}
		}

		/// <summary>
		/// Writes a line to the cheat log file
		/// </summary>
		/// <param name="text">the text to log</param>
		public void LogCheatAction(string text)
		{
			m_cheatLog.Info(text);
		}

		/// <summary>
		/// Writes a line to the cheat log file
		/// </summary>
		/// <param name="text">the text to log</param>
		public void LogDualIPAction(string text)
		{
			m_dualIPLog.Info(text);
		}

		/// <summary>
		/// Writes a line to the inventory log file
		/// </summary>
		/// <param name="text">the text to log</param>
		public void LogInventoryAction(string text)
		{
			m_inventoryLog.Info(text);
		}

		#endregion

		#region Database

		/// <summary>
		/// Initializes the database
		/// </summary>
		/// <returns>True if the database was successfully initialized</returns>
		public bool InitDB()
		{
			if (m_database == null)
			{
				m_database = ObjectDatabase.GetObjectDatabase(Configuration.DBType, Configuration.DBConnectionString);

				try
				{
					//We will search our assemblies for DataTables by reflection so
					//it is not neccessary anymore to register new tables with the
					//server, it is done automatically!
					foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
					{
						// Walk through each type in the assembly
						assembly.GetTypes().AsParallel().ForAll(type =>
						{
							if (!type.IsClass || type.IsAbstract)
							{
								return;
							}

							var attrib = type.GetCustomAttributes<DataTable>(false);
							if (attrib.Any())
							{
								if (log.IsInfoEnabled)
									log.InfoFormat("Registering table: {0}", type.FullName);

								m_database.RegisterDataObject(type);
							}
						});
					}
				}
				catch (DatabaseException e)
				{
					if (log.IsErrorEnabled)
						log.Error("Error registering Tables", e);

					return false;
				}
			}

			if (log.IsInfoEnabled)
				log.Info("Database Initialization: true");

			return true;
		}

		/// <summary>
		/// Function called at X interval to write the database to disk
		/// </summary>
		/// <param name="sender">Object that generated the event</param>
		protected void SaveTimerProc(object sender)
		{
			lock (_saveTimerLock)
			{
				ThreadPriority oldPriority = Thread.CurrentThread.Priority;

				try
				{
					long startTick = MonotonicTime.NowMs;

					if (log.IsInfoEnabled)
						log.Info("Saving database...");

					(int count, long elapsed) players = (0, 0);
					(int count, long elapsed) keepDoors = (0, 0);
					(int count, long elapsed) guilds = (0, 0);
					(int count, long elapsed) boats = (0, 0);
					(int count, long elapsed) factions = (0, 0);
					(int count, long elapsed) accountAssistanceCrafting = (0, 0);
					(int count, long elapsed) npcs = (0, 0);
					(int count, long elapsed) crafting = (0, 0);
					(int count, long elapsed) appeals = (0, 0);
					(int count, long elapsed) zoneXpItems = (0, 0);
					(int count, long elapsed) itemDataCache = (0, 0);
					(int count, long elapsed) eloMatchups = (0, 0);

					if (m_database != null)
					{
						Thread.CurrentThread.Priority = ThreadPriority.Lowest;
						Save(ClientService.Instance.SavePlayers, ref players);
						Save(DoorMgr.SaveKeepDoors, ref keepDoors);
						Save(GuildMgr.SaveAllGuilds, ref guilds);
						Save(BoatMgr.SaveAllBoats, ref boats);
						Save(FactionMgr.SaveAllAggroToFaction, ref factions);
						Save(AccountAssistanceCraftingManager.Instance.SaveDirtyAccounts, ref accountAssistanceCrafting);
						Save(NpcMgr.SaveNPCs, ref npcs);
						// Save(CraftingProgressMgr.Save, ref crafting); [BT] Unused.
						Save(AppealMgr.Save, ref appeals);
						Save(ExplorationKillItem.SavePendingTemplates, ref zoneXpItems);
						Save(EloRatingService.SaveClassMatchups, ref eloMatchups);
					}

					startTick = MonotonicTime.NowMs - startTick;

					if (log.IsInfoEnabled)
					{
						StringBuilder stringBuilder = new();
						stringBuilder.Append($"Saving completed in {startTick}ms\n");
						stringBuilder.Append($"   {nameof(players)}: {players.count} in {players.elapsed}ms\n");
						stringBuilder.Append($" {nameof(keepDoors)}: {keepDoors.count} in {keepDoors.elapsed}ms\n");
						stringBuilder.Append($"    {nameof(guilds)}: {guilds.count} in {guilds.elapsed}ms\n");
						stringBuilder.Append($"     {nameof(boats)}: {boats.count} in {boats.elapsed}ms\n");
						stringBuilder.Append($"  {nameof(factions)}: {factions.count} in {factions.elapsed}ms\n");
						stringBuilder.Append($"  {nameof(crafting)}: {crafting.count} in {crafting.elapsed}ms\n");
						stringBuilder.Append($"   {nameof(appeals)}: {appeals.count} in {appeals.elapsed}ms\n");
						stringBuilder.Append($"   {nameof(npcs)}: {npcs.count} in {npcs.elapsed}ms\n");
						stringBuilder.Append($" {nameof(zoneXpItems)}: {zoneXpItems.count} in {zoneXpItems.elapsed}ms\n");
						stringBuilder.Append($" {nameof(accountAssistanceCrafting)}: {accountAssistanceCrafting.count} in {accountAssistanceCrafting.elapsed}ms\n");
						stringBuilder.Append($" {nameof(itemDataCache)}: {itemDataCache.count} in {itemDataCache.elapsed}ms\n");
						stringBuilder.Append($" {nameof(eloMatchups)}: {eloMatchups.count} in {eloMatchups.elapsed}ms");
						log.Info(stringBuilder.ToString());
					}
				}
				catch (Exception e)
				{
					if (log.IsErrorEnabled)
						log.Error("SaveTimerProc", e);
				}
				finally
				{
					Thread.CurrentThread.Priority = oldPriority;
					m_timer?.Change(SaveInterval * MINUTE_CONV, Timeout.Infinite);
				}
			}

			static void Save(Func<int> save, ref (int count, long elapsed) result)
			{
				result.elapsed = MonotonicTime.NowMs;
				result.count = save();
				result.elapsed = MonotonicTime.NowMs - result.elapsed;
			}
		}

		#endregion

		#region Constructors

		/// <summary>
		/// Default game server constructor
		/// </summary>
		protected GameServer() : this(new GameServerConfiguration()) { }

		/// <summary>
		/// Constructor with a given configuration
		/// </summary>
		/// <param name="config">A valid game server configuration</param>
		protected GameServer(GameServerConfiguration config) : base(config)
		{
			log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

			// [BT]
			TaskScheduler.UnobservedTaskException += (sender, args) => {
				if (log.IsErrorEnabled)
					log.Error("Unobserved task exception occurred", args.Exception);

				args.SetObserved();
			};

			m_gmLog = LoggerManager.Create(Configuration.GMActionsLoggerName);
			m_cheatLog = LoggerManager.Create(Configuration.CheatLoggerName);
			m_dualIPLog = LoggerManager.Create(Configuration.DualIPLoggerName);
			m_inventoryLog = LoggerManager.Create(Configuration.InventoryLoggerName);

			if (log.IsDebugEnabled)
			{
				log.Debug("Current directory is: " + Directory.GetCurrentDirectory());
				log.Debug("Gameserver root directory is: " + Configuration.RootDirectory);
				log.Debug("Changing directory to root directory");
			}

			Directory.SetCurrentDirectory(Configuration.RootDirectory);

			try
			{
				CheckAndInitDB();

				if (log.IsInfoEnabled)
					log.Info("Game Server Initialization finished!");
			}
			catch (Exception e)
			{
				if (log.IsFatalEnabled)
					log.Fatal("GameServer initialization failed!", e);
				throw new ApplicationException("Fatal Error: Could not initialize Game Server", e);
			}
		}

		protected virtual void CheckAndInitDB()
		{
			if (!InitDB() || m_database == null)
			{
				if (log.IsErrorEnabled)
					log.Error("Could not initialize DB, please check path/connection string");
				throw new ApplicationException("DB initialization error");
			}
		}
		#endregion
	}
}
