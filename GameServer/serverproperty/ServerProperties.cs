using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using DOL.Database;

namespace DOL.GS.ServerProperties
{
	/// <summary>
	/// The abstract ServerProperty class that also defines the
	/// static Init and Load methods for other properties that inherit
	/// </summary>
	public abstract class Properties
	{
		/// <summary>
		/// Defines a logger for this class.
		/// </summary>
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

		/// <summary>
		/// Init the properties
		/// </summary>
		public static void InitProperties()
		{
			var propDict = AllDomainProperties;
			foreach (var prop in propDict)
			{
				Load(prop.Value.Item1, prop.Value.Item2, prop.Value.Item3);
			}
			
			// Refresh static dict values for display
			AllCurrentProperties = propDict.ToDictionary(k => k.Key, v => v.Value.Item2.GetValue(null));
		}

		// Properties: feel free to improve the SPs in the
		// categories below, or extend the category list.

		#region SYSTEM / DEBUG

        [ServerProperty("blackthorn", "economy_guard_enabled", "Monitor account XP and generated money rates, write audit summaries, and alert staff. Changes require restart.", true)]
        public static bool ECONOMY_GUARD_ENABLED;

        [ServerProperty("blackthorn", "economy_guard_auto_shutdown", "Arm graceful emergency shutdown and a persistent restart lock on critical absolute thresholds. Calibrate in alert-only mode before enabling. No bans or rollbacks.", false)]
        public static bool ECONOMY_GUARD_AUTO_SHUTDOWN;

        [ServerProperty("blackthorn", "economy_guard_discord_webhook_url", "Private staff Discord webhook URL for economy alerts. Empty disables Discord; local logs and staff chat remain active. Requires DiscordNotificationsEnabled in server configuration. Changes require restart.", "")]
        public static string ECONOMY_GUARD_DISCORD_WEBHOOK_URL;

        [ServerProperty("blackthorn", "economy_guard_money_warning_minute", "Generated copper per account in a rolling minute before warning (1 platinum = 10000000 copper). Transfers and GM grants excluded.", 10000000L)]
        public static long ECONOMY_GUARD_MONEY_WARNING_MINUTE;

        [ServerProperty("blackthorn", "economy_guard_money_warning_hour", "Generated copper per account in a rolling hour before warning.", 50000000L)]
        public static long ECONOMY_GUARD_MONEY_WARNING_HOUR;

        [ServerProperty("blackthorn", "economy_guard_money_critical_minute", "Generated copper per account in a rolling minute before critical alert and shutdown when armed.", 100000000L)]
        public static long ECONOMY_GUARD_MONEY_CRITICAL_MINUTE;

        [ServerProperty("blackthorn", "economy_guard_global_money_critical_minute", "Generated copper across all monitored player accounts in a rolling minute before critical alert. Calibrate for launch population before arming shutdown.", 1000000000L)]
        public static long ECONOMY_GUARD_GLOBAL_MONEY_CRITICAL_MINUTE;

        [ServerProperty("blackthorn", "realm_money_transfer_enabled", "Allow the Realm Money Exchange NPC to move shared account money between realms. Changes require restart.", true)]
        public static bool REALM_MONEY_TRANSFER_ENABLED;

        [ServerProperty("blackthorn", "realm_money_transfer_fee_bps", "Realm Money Exchange fee in basis points (500 = 5%).", 500)]
        public static int REALM_MONEY_TRANSFER_FEE_BPS;

        [ServerProperty("blackthorn", "realm_money_transfer_min_rate_bps", "Lower bound for a realm exchange rate in basis points (5000 = 0.5x).", 5000)]
        public static int REALM_MONEY_TRANSFER_MIN_RATE_BPS;

        [ServerProperty("blackthorn", "realm_money_transfer_max_rate_bps", "Upper bound for a realm exchange rate in basis points (15000 = 1.5x).", 15000)]
        public static int REALM_MONEY_TRANSFER_MAX_RATE_BPS;

        [ServerProperty("blackthorn", "realm_money_transfer_quote_seconds", "Seconds before a confirmed exchange quote expires.", 30)]
        public static int REALM_MONEY_TRANSFER_QUOTE_SECONDS;

        [ServerProperty("blackthorn", "economy_guard_xp_warning_minute", "XP as fractions of the current full level per account in a rolling minute before warning. Includes bonuses; levels below 10 excluded from XP rate alarms.", 1.5)]
        public static double ECONOMY_GUARD_XP_WARNING_MINUTE;

        [ServerProperty("blackthorn", "economy_guard_xp_warning_hour", "XP level fractions per account in a rolling hour before warning.", 10.0)]
        public static double ECONOMY_GUARD_XP_WARNING_HOUR;

        [ServerProperty("blackthorn", "economy_guard_xp_critical_minute", "XP level fractions per account in a rolling minute before critical alert and shutdown when armed. Levels below 10 excluded.", 10.0)]
        public static double ECONOMY_GUARD_XP_CRITICAL_MINUTE;

		/// <summary>
		/// TempProperties to register
		/// </summary>
		[ServerProperty("system", "tempproperties_to_register", "Serialized list of tempprop string, separated by semi-colon for be registered when a player disconnect", "LastPotionItemUsedTick;SpellAvailableTime;ItemUseDelay;LastChargedItemUsedTick")]
		public static string TEMPPROPERTIES_TO_REGISTER;
		/// <summary>
		/// Do we activate TempProperties manager Checkup on log in
		/// </summary>
		[ServerProperty("system", "activate_temp_properties_manager_checkup", "Do we activate TempProperties manager Checkup on log in?", true)]
		public static bool ACTIVATE_TEMP_PROPERTIES_MANAGER_CHECKUP;
		/// <summary>
		/// Do we activate TempProperties manager Checkup debug
		/// </summary>
		[ServerProperty("log", "activate_temp_properties_manager_checkup_debug", "Do we activate TempProperties manager Checkup debug?", false)]
		public static bool ACTIVATE_TEMP_PROPERTIES_MANAGER_CHECKUP_DEBUG;
		/// <summary>
		/// Enable Debug mode - used to alter some features during server startup to make debugging easier
		/// Can be changed while server is running but may require restart to enable all debug features
		/// </summary>
		[ServerProperty("system", "enable_debug", "Enable Debug mode? Used to alter some features during server startup to make debugging easier", false)]
		public static bool ENABLE_DEBUG;

		/// <summary>
		/// Enable route-scoped API cost profiling and detailed endpoint rankings.
		/// </summary>
		[ServerProperty("system", "api_cost_profiling_enabled", "Collect route-scoped API latency, response size, database, game-service, and error cost statistics", true)]
		public static bool API_COST_PROFILING_ENABLED;

		/// <summary>
		/// Enable server-wide database diagnostic aggregation independently of route-scoped API costs.
		/// API cost profiling still observes database work performed inside profiled API requests.
		/// </summary>
		[ServerProperty("system", "database_diagnostics_enabled", "Collect server-wide database operation counters and histograms outside route-scoped API profiling", false)]
		public static bool DATABASE_DIAGNOSTICS_ENABLED;

		/// <summary>
		/// Use raw RNG instead of Deck of Cards
		/// </summary>
		[ServerProperty("system", "override_deck_rng", "Should we use raw RNG instead of Deck-Of-Cards normalization?", false)]
		public static bool OVERRIDE_DECK_RNG;

		/// <summary>
		/// Maximum length for reward quest description text to prevent client crashes
		/// </summary>
		[ServerProperty("system", "max_rewardquest_description_length", "Maximum length for reward quest description text to prevent client crashes.", 1000)]
		public static int MAX_REWARDQUEST_DESCRIPTION_LENGTH;

		/// <summary>
		/// If the server should only accept connections from staff
		/// </summary>
		[ServerProperty("system", "staff_login", "Staff Login Only - Edit this to set weather you wish staff to be the only ones allowed to Log in values True,False", false)]
		public static bool STAFF_LOGIN;

		/// <summary>
		/// The minimum client version required to connect
		/// </summary>
		[ServerProperty("system", "client_version_min", "Minimum Client Version - Edit this to change which client version at the least have to be used: -1 = any, 1.80 = 180", -1)]
		public static int CLIENT_VERSION_MIN;

		/// <summary>
		/// What is the maximum client type allowed to connect
		/// </summary>
		[ServerProperty("system", "client_type_max", "What is the maximum client type allowed to connect", -1)]
		public static int CLIENT_TYPE_MAX;

		/// <summary>
		/// The maximum client version required to connect
		/// </summary>
		[ServerProperty("system", "client_version_max", "Maximum Client Version - Edit this to change which client version at the most have to be used: -1 = any, 1.80 = 180", -1)]
		public static int CLIENT_VERSION_MAX;

		/// <summary>
		/// Enable RC4 encryption for communication between the client and the server
		/// </summary>
		[ServerProperty("system", "client_enable_encryption_rc4", "Enable client RC4 encryption - Advanced user only, you need a special launcher to enable encryption", false)]
		public static bool CLIENT_ENABLE_ENCRYPTION_RC4;

		/// <summary>
		/// Enable decrypting 1.127 and 1.130 clients that use RSA key transport (requires a server RSA
		/// private key whose public half is patched into the client; see client_rsa_private_key_file).
		/// </summary>
		[ServerProperty("system", "client_enable_encryption_rsa", "Enable RSA-OAEP key transport + RC4 handling for 1.127 and 1.130 clients (requires client_rsa_private_key_file; read at startup)", false)]
		public static bool CLIENT_ENABLE_ENCRYPTION_RSA;

		/// <summary>
		/// Path (relative to /etc/blackthorn-srv) to the PEM RSA private key used to decrypt the RSA key transport.
		/// </summary>
		[ServerProperty("system", "client_rsa_private_key_file", "PEM RSA private key file for RSA key-transport decryption, relative to /etc/blackthorn-srv", "game-rsa-private.pem")]
		public static string CLIENT_RSA_PRIVATE_KEY_FILE;

		/// <summary>
		/// Should the server load quests
		/// </summary>
		[ServerProperty("system", "load_quests", "Should the server load quests, values True,False", true)]
		public static bool LOAD_QUESTS;

		/// <summary>
		/// Should the server load reward quests
		/// </summary>
		[ServerProperty("system", "load_reward_quests", "Should the server load reward quests, values True,False", true)]
		public static bool LOAD_REWARD_QUESTS;

		/// <summary>
		/// Should the server load Buff Tokens
		/// </summary>
		[ServerProperty("system", "load_buff_tokens", "Should the server load buff tokens (npc and items), values True,False", true)]
		public static bool LOAD_BUFF_TOKENS;

		/// <summary>
		/// Should the server load Arrow Summoning items
		/// </summary>
		[ServerProperty("system", "load_arrow_summoning", "Should the server load Arrow Summoning items, values True,False", true)]
		public static bool LOAD_ARROW_SUMMONING;

		/// <summary>
		/// Should the server load Housing items
		/// </summary>
		[ServerProperty("system", "load_housing_items", "Should the server load Housing items, values True,False", true)]
		public static bool LOAD_HOUSING_ITEMS;

		/// <summary>
		/// Should the server load Housing NPC
		/// </summary>
		[ServerProperty("system", "load_housing_npc", "Should the server load Housing npc, values True,False", true)]
		public static bool LOAD_HOUSING_NPC;

		/// <summary>
		/// Disable Bug Reports
		/// </summary>
		[ServerProperty("system", "disable_bug_reports", "Set to true to disable bug reporting, and false to enable bug reporting", true)]
		public static bool DISABLE_BUG_REPORTS;
		/// <summary>
		/// Max bug repots in Queue
		/// </summary>
		[ServerProperty("system", "max_bugreport_queue", "Maximum number of bug reports allowed in queue.  0 to disabled max check", 100)]
		public static int MAX_BUGREPORT_QUEUE;

		/// <summary>
		/// The max number of players on the server
		/// </summary>
		[ServerProperty("system", "max_players", "Max Players - Edit this to set the maximum players allowed to connect at the same time", 4000)]
		public static int MAX_PLAYERS;

		/// <summary>
		/// What class should the server use for players
		/// </summary>
		[ServerProperty("system", "player_class", "What class should the server use for players", "DOL.GS.GamePlayer")]
		public static string PLAYER_CLASS;

		/// <summary>
		/// A serialised list of RegionIDs that will load objects
		/// </summary>
		[ServerProperty("system", "debug_load_regions", "Serialized list of region IDs that will load objects, separated by semi-colon (leave this blank to load all regions normally)", "")]
		public static string DEBUG_LOAD_REGIONS;

		/// <summary>
		/// A serialised list of disabled expansion IDs
		/// </summary>
		[ServerProperty("system", "disabled_expansions", "Serialized list of disabled expansions IDs, expansion IDs are client type seperated by ;", "")]
		public static string DISABLED_EXPANSIONS = string.Empty;

		/// <summary>
		/// Server Language
		/// </summary>
		[ServerProperty("system", "server_language", "Language of your server. It can be EN, FR or DE.", "EN")]
		public static string SERV_LANGUAGE;

		/// <summary>
		/// allow_change_language
		/// </summary>
		[ServerProperty("system", "allow_change_language", "Should we allow clients to change their language ?", false)]
		public static bool ALLOW_CHANGE_LANGUAGE;

		/// <summary>
		/// Allow player to change their character face after creation through customizing ?
		/// </summary>
		[ServerProperty("system", "allow_customize_face_after_creation", "Allow player to change their character face after creation through customizing ?", true)]
		public static bool ALLOW_CUSTOMIZE_FACE_AFTER_CREATION;

		/// <summary>
		/// Allow player to change their character starting stats after creation through customizing ?
		/// </summary>
		[ServerProperty("system", "allow_customize_stats_after_creation", "Allow player to change their character starting stats after creation through customizing ?", true)]
		public static bool ALLOW_CUSTOMIZE_STATS_AFTER_CREATION;

		/// <summary>
		/// StatSave Interval
		/// </summary>
		[ServerProperty("system", "statsave_interval", "Interval (in minutes) at which performance statistics are saved to the database. 0 or less to deactivate.", 0)]
		public static int STATSAVE_INTERVAL;

		/// <summary>
		/// Bug Report Email Addresses
		/// </summary>
		[ServerProperty("system", "bug_report_email_addresses", "set to the email addresses you want bug reports sent to (bug reports will only send if the user has set an email address for his account, multiple addresses seperate with ;", "")]
		public static string BUG_REPORT_EMAIL_ADDRESSES;

		/// <summary>
		/// Ban Hackers
		/// </summary>
		[ServerProperty("system", "ban_hackers", "Should we ban hackers, if set to true, bans will be done, if set to false, kicks will be done", false)]
		public static bool BAN_HACKERS;

		/// <summary>
		/// Teleport (and eventually kick) players caught moving faster than allowed
		/// </summary>
		[ServerProperty("system", "speedhack_teleport", "If true, players caught moving too fast are teleported back and kicked after repeated teleports. If false, detections are only written to the cheat log (lagging players were getting pulled back).", false)]
		public static bool SPEEDHACK_TELEPORT;

		/// <summary>
		/// Is the database translated
		/// </summary>
		[ServerProperty("system", "db_language", "What language is the DB", "EN")]
		public static string DB_LANGUAGE;

		[ServerProperty("system", "statprint_frequency", "Interval (in milliseconds) at which performance statistics are gathered and print to the server console. 0 or less to deactivate.", 30000)]
		public static int STATPRINT_FREQUENCY;

		/// <summary>
		/// Should users be able to create characters in all realms using the same account
		/// </summary>
		[ServerProperty("system", "allow_all_realms", "should we allow characters to be created on all realms using a single account", false)]
		public static bool ALLOW_ALL_REALMS;

		/// <summary>
		/// This will Allow/Disallow dual loggins
		/// </summary>
		[ServerProperty("system", "allow_dual_logins", "Disable to disallow players to connect with more than 1 account at a time.", true)]
		public static bool ALLOW_DUAL_LOGINS;

		/// <summary>
		/// The emote delay
		/// </summary>
		[ServerProperty("system", "emote_delay", "The emote delay, default 3000ms before another emote.", 3000)]
		public static int EMOTE_DELAY;

		/// <summary>
		/// Command spam protection delay
		/// </summary>
		[ServerProperty("system", "command_spam_delay", "The spam delay, default 1500ms before the same command can be issued again.", 1500)]
		public static int COMMAND_SPAM_DELAY;

		/// <summary>
		/// This specifies the max number of inventory items to send in an update packet
		/// </summary>
		[ServerProperty("system", "max_items_per_packet", "Max number of inventory items sent per packet.", 30)]
		public static int MAX_ITEMS_PER_PACKET;

		/// <summary>
		/// Display centered screen messages if a player enters an area.
		/// </summary>
		[ServerProperty("system", "display_area_enter_screen_desc", "Display centered screen messages if a player enters an area.", false)]
		public static bool DISPLAY_AREA_ENTER_SCREEN_DESC;

		/// <summary>
		/// Whether or not to enable the audit log
		/// </summary>
		[ServerProperty("system", "enable_audit_log", "Whether or not to enable the audit log", false)]
		public static bool ENABLE_AUDIT_LOG;
		
		/// <summary>
		/// Enable a periodic server shutdown. If you run your server into a batch loop, this performs a restart.
		/// </summary>
		[ServerProperty("system", "hours_uptime_between_shutdown", "Hours between a scheduled server shutdown (-1 = no scheduled restart)", -1)]
		public static int HOURS_UPTIME_BETWEEN_SHUTDOWN;

		/// <summary>
		/// Use the NPC Guild Scripts
		/// </summary>
		[ServerProperty("system", "use_npcguildscripts", "Use the NPC Guild Scripts", true)]
		public static bool USE_NPCGUILDSCRIPTS;

		[ServerProperty("system", "game_loop_tick_rate", "How many ticks per second the game loop tries to run at. If it can't keep up, the logic will effectively run slower than intended.", 30)]
		public static int GAME_LOOP_TICK_RATE;

		#endregion

		#region LOGGING

		/// <summary>
		/// Log All GM commands
		/// </summary>
		[ServerProperty("system", "log_all_gm_commands", "Log all GM commands on the server", false)]
		public static bool LOG_ALL_GM_COMMANDS;

		/// <summary>
		/// Should the server Log trades
		/// </summary>
		[ServerProperty("system", "log_trades", "Should the server Log all trades a player makes, values True,False", false)]
		public static bool LOG_TRADES;

		/// <summary>
		/// Log Email Addresses
		/// </summary>
		[ServerProperty("system", "log_email_addresses", "set to the email addresses you want logs automatically emailed to, multiple addresses seperate with ;", "")]
		public static string LOG_EMAIL_ADDRESSES;

		/// <summary>
		/// Enable inventory logging (trade, loot, buy, sell, quests,...)
		/// </summary>
		[ServerProperty("log", "log_inventory", "Enable inventory logging (trade, loot, buy, sell, quests,...)", false)]
		public static bool LOG_INVENTORY;

		/// <summary>
		/// Log a per-kill XP breakdown for every group member, used to diagnose XP differences within a group
		/// </summary>
		[ServerProperty("log", "log_group_xp_audit", "Log a per-kill XP breakdown for every group member (diagnostic, verbose)", false)]
		public static bool LOG_GROUP_XP_AUDIT;

		/// <summary>
		/// Enable trade logging in inventory log (log_inventory must be enabled)
		/// </summary>
		[ServerProperty("log", "log_inventory_trade", "Enable trade logging in inventory log (log_inventory must be enabled)", true)]
		public static bool LOG_INVENTORY_TRADE;

		/// <summary>
		/// Enable craft logging in inventory log (log_inventory must be enabled)
		/// </summary>
		[ServerProperty("log", "log_inventory_craft", "Enable craft logging in inventory log (log_inventory must be enabled)", true)]
		public static bool LOG_INVENTORY_CRAFT;

		/// <summary>
		/// Enable loot logging in inventory log (log_inventory must be enabled)
		/// </summary>
		[ServerProperty("log", "log_inventory_loot", "Enable loot logging in inventory log (log_inventory must be enabled)", true)]
		public static bool LOG_INVENTORY_LOOT;

		/// <summary>
		/// Enable quest logging in inventory log (log_inventory must be enabled)
		/// </summary>
		[ServerProperty("log", "log_inventory_quest", "Enable quest logging in inventory log (log_inventory must be enabled)", true)]
		public static bool LOG_INVENTORY_QUEST;

		/// <summary>
		/// Enable merchant logging in inventory log (log_inventory must be enabled)
		/// </summary>
		[ServerProperty("log", "log_inventory_merchant", "Enable merchant logging in inventory log (log_inventory must be enabled)", true)]
		public static bool LOG_INVENTORY_MERCHANT;

		/// <summary>
		/// Enable other logging in inventory log (log_inventory must be enabled)
		/// </summary>
		[ServerProperty("log", "log_inventory_other", "Enable other logging in inventory log (log_inventory must be enabled)", true)]
		public static bool LOG_INVENTORY_OTHER;
		#endregion

		#region SERVER

		/// <summary>
		/// Enable/Disable Autokick Timer
		/// </summary>
		[ServerProperty("server", "player idle kick", "Enable auto kick for inactive players", false)]
		public static bool KICK_IDLE_PLAYER_STATUS;

		/// <summary>
		/// How long before kicking inactive player
		/// </summary>
		[ServerProperty("server", "minutes to kick", "How many minutes before kicking inactive player to char screen <Default 1hr> ", 60)]
		public static int KICK_IDLE_PLAYER_TIME;

		/// <summary>
		/// Disable quit timers for players?
		/// </summary>
		[ServerProperty("server", "disable_quit_timer", "Allow players to log out without waiting?", false)]
		public static bool DISABLE_QUIT_TIMER;

		/// <summary>
		/// Enable the internal launcher login queue.
		/// </summary>
		[ServerProperty("server", "enable_login_queue", "Enable the internal launcher login queue when max_players is reached.", false)]
		public static bool ENABLE_LOGIN_QUEUE;

		/// <summary>
		/// How long a queue grant reserves a login slot.
		/// </summary>
		[ServerProperty("server", "login_queue_grant_seconds", "How many seconds a queue grant reserves a login slot for the launcher before it returns to the queue.", 300)]
		public static int LOGIN_QUEUE_GRANT_SECONDS;

		/// <summary>
		/// How long a disconnected launcher queue entry can stay idle before cleanup.
		/// </summary>
		[ServerProperty("server", "login_queue_stale_seconds", "How many seconds a queue entry may remain without launcher activity before it is removed.", 300)]
		public static int LOGIN_QUEUE_STALE_SECONDS;

		/// <summary>
		/// How long an unexpectedly disconnected player keeps their queue admission spot.
		/// </summary>
		[ServerProperty("server", "login_queue_reconnect_reservation_seconds", "How many seconds an unexpectedly disconnected player keeps their queue admission spot.", 300)]
		public static int LOGIN_QUEUE_RECONNECT_RESERVATION_SECONDS;

		/// <summary>
		/// Maximum number of launcher/game login handshakes processed concurrently.
		/// Set to -1 or less to disable login throttling. A value of 0 blocks all login admissions for testing.
		/// </summary>
		[ServerProperty("server", "login_queue_concurrent_logins", "Maximum number of launcher/game login handshakes processed concurrently. Set to -1 or less to disable login throttling. A value of 0 blocks all login admissions for testing.", 50)]
		public static int LOGIN_QUEUE_CONCURRENT_LOGINS;

		/// <summary>
		/// WebSocket bridge for the browser client
		/// </summary>
		[ServerProperty("server", "websocket_bridge_port", "Port of the WebSocket bridge browser clients connect through (ws://host:port/game); 0 to disable", 0)]
		public static int WEBSOCKET_BRIDGE_PORT;

		[ServerProperty("server", "websocket_bridge_origins", "Comma separated page origins allowed to open the WebSocket bridge (e.g. https://play.example.com); blank allows any", "")]
		public static string WEBSOCKET_BRIDGE_ORIGINS;

		[ServerProperty("server", "websocket_bridge_max_per_ip", "Most WebSocket bridge connections one address may hold at once", 4)]
		public static int WEBSOCKET_BRIDGE_MAX_PER_IP;

		/// <summary>
		/// Enable Discord Webhook?
		/// </summary>
		[ServerProperty("server", "Discord_Webhook_Active", "Enable Discord webhook?", false)]
		public static bool DISCORD_ACTIVE;

		/// <summary>
		/// Server-owned webhook used for anti-macro alerts.
		/// </summary>
		[ServerProperty(
			"blackthorn",
			"anti_macro_discord_webhook_url",
			"Server-owned Discord webhook URL for anti-macro alerts. Leave empty to disable.",
			"https://discord.com/api/webhooks/1533862633021640835/XWus94H02kyOjk0oWIONknZcujAwXCrrRTw1YkHgINx0XVT6fxRCa9y23bRI7Oe3kh0_")]
		public static string ANTI_MACRO_DISCORD_WEBHOOK_URL;

		[ServerProperty("blackthorn", "action_timing_detection_enabled", "Master switch for all action-timing tracking. When false, packet telemetry, raw captures, persistence, and timestamp logging are disabled. This system never blocks actions or automatically punishes players.", false)]
		public static bool ACTION_TIMING_DETECTION_ENABLED;

		[ServerProperty("blackthorn", "action_timing_pair_model_enabled", "Also store the original pair model's data: pair buckets, chain buckets and raw captures started by a repeated pair. Off by default; the one-key burst model does not need them.", false)]
		public static bool ACTION_TIMING_PAIR_MODEL_ENABLED;

		[ServerProperty("blackthorn", "action_timing_timestamp_logging_enabled", "Temporarily log each action's client and server timestamp while validating telemetry.", false)]
		public static bool ACTION_TIMING_TIMESTAMP_LOGGING_ENABLED;

		[ServerProperty("blackthorn", "action_timing_controlled_test_accounts", "Comma-separated account names whose complete action streams should be captured during labelled tests.", "")]
		public static string ACTION_TIMING_CONTROLLED_TEST_ACCOUNTS;

		/// <summary>
		/// Ticket notifications webhook URL
		/// </summary>
		[ServerProperty("blackthorn", "ticket_notifications_webhook_url", "Discord webhook URL for the ticket-notifications channel.", "")]
		public static string TICKET_NOTIFICATIONS_WEBHOOK_URL;
		
		/// <summary>
		/// RvRWebhook ID
		/// </summary>
		[ServerProperty("atlas", "Discord_AlbChat_Webhook_ID", "The id of the webhook for all Albion chat", "")]
		public static string DISCORD_ALBCHAT_WEBHOOK_ID;

		/// <summary>
		/// RvRWebhook ID
		/// </summary>
		[ServerProperty("atlas", "Discord_HibChat_Webhook_ID", "The id of the webhook for Hibernia chat", "")]
		public static string DISCORD_HIBCHAT_WEBHOOK_ID;

		/// <summary>
		/// RvRWebhook ID
		/// </summary>
		[ServerProperty("atlas", "Discord_MidChat_Webhook_ID", "The id of the webhook for Midgard chat", "")]
		public static string DISCORD_MIDCHAT_WEBHOOK_ID;

		/// <summary>
		/// Tester Role
		/// </summary>
		[ServerProperty("atlas", "tester_login", "Allow only testers and staff to login", false)]
		public static bool TESTER_LOGIN;

		/// <summary>
		/// The slowmode duration for /advice in seconds
		/// </summary>
		[ServerProperty("atlas", "advice_slowmode_length", "The slowmode duration for /advice in seconds", 60)]
		public static int ADVICE_SLOWMODE_LENGTH;

		/// <summary>
		/// The slowmode duration for /trade in seconds
		/// </summary>
		[ServerProperty("atlas", "trade_slowmode_length", "The slowmode duration for /trade in seconds", 60)]
		public static int TRADE_SLOWMODE_LENGTH;

		/// <summary>
		/// The slowmode duration for /lfg in seconds
		/// </summary>
		[ServerProperty("atlas", "lfg_slowmode_length", "The slowmode duration for /lfg in seconds", 60)]
		public static int LFG_SLOWMODE_LENGTH;

		[ServerProperty("lfg", "posting_expiration_hours", "Hours until LFG posting expires", 2)]
		public static int LFG_POSTING_EXPIRATION_HOURS;

		/// <summary>
		/// The first factor in the PVE mob damage equation. Lower hits harder.
		/// </summary>
		[ServerProperty("atlas", "pve_mob_damage_f1", "The first factor in the PVE mob damage equation. Lower hits harder.", 2.5)]
		public static double PVE_MOB_DAMAGE_F1;

		/// <summary>
		/// The second factor in the PVE mob damage equation. Lower hits harder.
		/// </summary>
		[ServerProperty("atlas", "pve_mob_damage_f2", "The second factor in the PVE mob damage equation. Lower hits harder.", 120.0)]
		public static double PVE_MOB_DAMAGE_F2;

		/// <summary>
		/// A multiplier applied to PVE mob weapon damage after the level-based damage equation.
		/// </summary>
		[ServerProperty("atlas", "pve_mob_damage_multiplier", "Global PVE mob weapon damage multiplier. For example, 1.25 increases damage by 25%.", 1.25)]
		public static double PVE_MOB_DAMAGE_MULTIPLIER;

		/// <summary>
		/// Enable integrated serverlistupdate script?
		/// </summary>
		[ServerProperty("server", "serverlistupdate_enabled", "Enable in-built serverlistupdate script?", false)]
		public static bool SERVERLISTUPDATE_ENABLED;

		/// <summary>
		/// The username for server list update.
		/// </summary>
		[ServerProperty("server", "serverlistupdate_user", "Username for serverlistupdate.", "")]
		public static string SERVER_LIST_UPDATE_USER;

		/// <summary>
		/// The password for server list update.
		/// </summary>
		[ServerProperty("server", "serverlistupdate_password", "Password for serverlistupdate.", "")]
		public static string SERVER_LIST_UPDATE_PASS;

		/// <summary>
		/// Post 1.108 Passive RA 9-Tiers
		/// </summary>
		[ServerProperty("server", "use_new_passives_ras_scaling", "Use new passives realmabilities scaling (1.108+) ?", false)]
		public static bool USE_NEW_PASSIVES_RAS_SCALING;

		/// <summary>
		/// Post 1.108 Active RA 5-Tiers
		/// </summary>
		[ServerProperty("server", "use_new_actives_ras_scaling", "Use new actives realmabilities (5-Tiers) scaling (1.108+) ?", false)]
		public static bool USE_NEW_ACTIVES_RAS_SCALING;

		/// <summary>
		/// Use pre 1.105 train or livelike
		/// </summary>
		[ServerProperty("server", "custom_train", "Train is custom pre-1.105 one ? (false set it to livelike 1.105+)", true)]
		public static bool CUSTOM_TRAIN;

		/// <summary>
		/// Record news in database
		/// </summary>
		[ServerProperty("server", "record_news", "Record News in database?", true)]
		public static bool RECORD_NEWS;

		/// <summary>
		/// The Server Message of the Day
		/// </summary>
		[ServerProperty("server", "motd", "The Server Message of the Day - Edit this to set what is displayed when a level 2+ character enters the game for the first time, set to \"\" for nothing", "Welcome to a Dawn of Light server, please edit this MOTD")]
		public static string MOTD;

		/// <summary>
		/// The message players get when they enter the game past level 1
		/// </summary>
		[ServerProperty("server", "starting_msg", "The Starting Mesage - Edit this to set what is displayed when a level 1 character enters the game for the first time, set to \"\" for nothing", "Welcome for your first time to a Dawn of Light server, please edit this Starter Message")]
		public static string STARTING_MSG;

		/// <summary>
		/// The broadcast type
		/// </summary>
		[ServerProperty("server", "broadcast_type", "Broadcast Type - Edit this to change what /b does, values 0 = disabled, 1 = area, 2 = visibility distance, 3 = zone, 4 = region, 5 = realm, 6 = server", 1)]
		public static int BROADCAST_TYPE;

		/// <summary>
		/// Anon Modifier
		/// </summary>
		[ServerProperty("server", "anon_modifier", "Various modifying options for anon, 0 = default, 1 = /who shows player but as ANON, -1 = disabled", 0)]
		public static int ANON_MODIFIER;

		/// <summary>
		/// Death Messages All Realms
		/// </summary>
		[ServerProperty("server", "death_messages_all_realms", "Set to true if you want all realms to see other realms death and kill messages", false)]
		public static bool DEATH_MESSAGES_ALL_REALMS;

		/// <summary>
		/// Disable Instances
		/// </summary>
		[ServerProperty("server", "disable_instances", "Enable or disable instances on the server", false)]
		public static bool DISABLE_INSTANCES;

		/// <summary>
		/// Save QuestItems into Database
		/// </summary>
		[ServerProperty("server", "save_quest_mobs_into_database", "set false if you don't want this", true)]
		public static bool SAVE_QUEST_MOBS_INTO_DATABASE;

		/// <summary>
		/// This specifies the max amount of people in one battlegroup.
		/// </summary>
		[ServerProperty("server", "battlegroup_max_member", "Max number of members allowed in a battlegroup.", 64)]
		public static int BATTLEGROUP_MAX_MEMBER;

		/// <summary>
		/// Enable the BG leader icon shown on the map for all BG members.
		/// </summary>
		[ServerProperty("server", "battlegroup_leader_icon_enabled", "Enable BG leader icon on the map.", false)]
		public static bool BATTLEGROUP_LEADER_ICON_ENABLED;

		/// <summary>
		/// Enable the /bg beam command that puts a coloured beam on BG members.
		/// </summary>
		[ServerProperty("server", "battlegroup_beam_enabled", "Enable /bg beam command.", false)]
		public static bool BATTLEGROUP_BEAM_ENABLED;

		/// <summary>
		///  This specifies the max amount of people in one group.
		/// </summary>
		[ServerProperty("server", "group_max_member", "Max number of members allowed in a group.", 8)]
		public static int GROUP_MAX_MEMBER;

        /// <summary>
        ///  This specifies the max amount of people in one group in Thidranki.
        /// </summary>
        [ServerProperty("server", "group_max_member_thidranki", "Max number of members allowed in a group in Thidranki.", 8)]
        public static int GROUP_MAX_MEMBER_THIDRANKI;

        [ServerProperty("thidranki", "thidranki_participation_yellow_mob_worth", "XP value of yellow mobs for Thidranki participation tick rewards", 5)]
        public static int THIDRANKI_PARTICIPATION_YELLOW_MOB_WORTH;

        /// <summary>
        /// Define toughness for Thidranki keep doors: 100 is 100% player's damages inflicted.
        /// </summary>
        [ServerProperty("thidranki", "thidranki_door_toughness", "This value is % of total damages inflicted to Thidranki doors. (100=full damages)", 100)]
        public static int THIDRANKI_DOOR_TOUGHNESS;

        /// <summary>
        /// Define toughness for Thidranki keep walls: 100 is 100% player's damages inflicted.
        /// </summary>
        [ServerProperty("thidranki", "thidranki_wall_toughness", "This value is % of total damages inflicted to Thidranki walls. (100=full damages)", 100)]
        public static int THIDRANKI_WALL_TOUGHNESS;

        /// <summary>
        /// Thidranki doors base health value.
        /// </summary>
        [ServerProperty("thidranki", "thidranki_doors_base_health", "Thidranki doors base health. Will be multiplied by the keep's base level.", 50)]
        public static int THIDRANKI_DOORS_BASE_HEALTH;

        /// <summary>
        /// Define absorption for Thidranki keep doors.
        /// </summary>
        [ServerProperty("thidranki", "thidranki_door_absorption", "Absorption value for Thidranki doors (0.5 = 50%)", 0.3)]
        public static double THIDRANKI_DOOR_ABSORPTION;

        /// <summary>
        /// Define absorption for Thidranki keep walls and components.
        /// </summary>
        [ServerProperty("thidranki", "thidranki_wall_absorption", "Absorption value for Thidranki walls (0.5 = 50%)", 0.6)]
        public static double THIDRANKI_WALL_ABSORPTION;

        /// <summary>
        /// Define resist for Thidranki keep doors.
        /// </summary>
        [ServerProperty("thidranki", "thidranki_door_resist", "Resist value for Thidranki doors", 20)]
        public static int THIDRANKI_DOOR_RESIST;

        /// <summary>
        /// Define resist for Thidranki keep walls and components.
        /// </summary>
        [ServerProperty("thidranki", "thidranki_wall_resist", "Resist value for Thidranki walls", 50)]
        public static int THIDRANKI_WALL_RESIST;

        /// <summary>
        /// [BT] Scale item procs and charges for bolstered players (Thidranki, Old Frontiers).
        /// </summary>
        [ServerProperty("blackthorn", "bolster_scale_item_spells", "Scale item procs and charges up for bolstered players (Thidranki, Old Frontiers)", true)]
        public static bool BOLSTER_SCALE_ITEM_SPELLS;

        /// <summary>
        /// [BT] Grant styles and spells from the bolster-projected spec level (Thidranki, Old Frontiers).
        /// </summary>
        [ServerProperty("blackthorn", "bolster_grants_skills", "List the styles and spells of bolstered players' projected spec levels in Thidranki and Old Frontiers, on separate launcher quickbars, instead of swapping spells behind their names", true)]
        public static bool BOLSTER_GRANTS_SKILLS;

        /// <summary>
        /// [BT] Allow the frontier Taskmaster to spawn at all.
        /// </summary>
        [ServerProperty("blackthorn", "taskmaster_enabled", "Allow the frontier Taskmaster to spawn. False despawns him and keeps him away.", false)]
        public static bool TASKMASTER_ENABLED;

        /// <summary>
        /// [BT] Earliest UTC time the Taskmaster may spawn, so the fastest levellers can't farm him in the first days after launch.
        /// </summary>
        [ServerProperty("blackthorn", "taskmaster_spawn_not_before_utc", "Earliest UTC date/time the Taskmaster may spawn (yyyy-MM-dd or yyyy-MM-dd HH:mm). Empty spawns him as soon as the usual conditions are met.", "2026-12-01 00:00")]
        public static string TASKMASTER_SPAWN_NOT_BEFORE_UTC;

        /// <summary>
        /// Sets the disabled commands for the server split by ;
        /// </summary>
        [ServerProperty("server", "disabled_commands", "Serialized list of disabled commands separated by semi-colon, example /realm;/toon;/quit", "")]
		public static string DISABLED_COMMANDS;

		/// <summary>
		/// Disable Appeal System
		/// </summary>
		[ServerProperty("server", "disable_appeal_system", "Disable the /Appeal System", false)]
		public static bool DISABLE_APPEALSYSTEM;

		/// <summary>
		/// Use Database Language datas instead of files (if empty = build the table from files)
		/// </summary>
		[ServerProperty("server", "use_dblanguage", "Use Database Language datas instead of files (if empty = build the table from files)", false)]
		public static bool USE_DBLANGUAGE;

		/// <summary>
		/// Update existing rows within the LanguageSystem table from language files.
		/// </summary>
		[ServerProperty("server", "update_existing_db_system_sentences_from_files", "Update existing rows within the LanguageSystem table from language files.", false)]
		public static bool UPDATE_EXISTING_DB_SYSTEM_SENTENCES_FROM_FILES;

		/// <summary>
		/// Set the maximum number of objects allowed in a region.  Smaller numbers offer better performance.  This is used to allocate arrays for both Regions and GamePlayers
		/// </summary>
		[ServerProperty("server", "region_max_objects", "Set the maximum number of objects allowed in a region.  Smaller numbers offer better performance.  This can't be changed while the server is running. (256 - 65535)", (ushort)30000)]
		public static ushort REGION_MAX_OBJECTS;

		/// <summary>
		/// Show logins
		/// </summary>
		[ServerProperty("server", "show_logins", "Show login messages when players log in and out of game?", true)]
		public static bool SHOW_LOGINS;

		/// <summary>
		/// Show logins channel
		/// </summary>
		[ServerProperty("server", "show_logins_channel", "What channel should be used for login messages? See eChatType, default is System.", (byte)0)]
		public static byte SHOW_LOGINS_CHANNEL;

		/// <summary>
		/// Enable PvE Speed
		/// </summary>
		[ServerProperty("server", "enable_pve_speed", "Set to true if you wish to enable the extra 25% increase to speed when not in combat or an RvR zone", false)]
		public static bool ENABLE_PVE_SPEED;

		/// <summary>
		/// Enable Encumberance Speed loss
		/// </summary>
		[ServerProperty("server", "enable_encumberance_speed_loss", "Set to true if you wish to enable the encumberance speed loss", true)]
		public static bool ENABLE_ENCUMBERANCE_SPEED_LOSS;

		/// <summary>
		/// Property to enable "forced" Tooltip send when Update are made to player skills, or player effects.
		/// </summary>
		[ServerProperty("server", "use_new_tooltip_forcedupdate", "Set to true if you wish to enable the new 1.110+ Tooltip Forced update each time the server send a skill to a new client.", true)]
		public static bool USE_NEW_TOOLTIP_FORCEDUPDATE;

		/// <summary>
		/// Property to enable crush/slash/thrust determining damage variance for polearms and 2H weapons
		/// </summary>
		[ServerProperty("server", "enable_albion_advanced_weapon_spec", "Set to true to determine damage variance for polearms and 2H weapons on 1H crush/slash/thrust spec.", true)]
		public static bool ENABLE_ALBION_ADVANCED_WEAPON_SPEC;
		
		/// <summary>
		/// Property to enable free respecs
		/// </summary>
		[ServerProperty("server", "free_respec", "Set to true to always allow respecs", false)]
		public static bool FREE_RESPEC;

		/// <summary>
		/// Enable/disable mob death tracking for exploration items
		/// </summary>
		[ServerProperty("server", "mob_death_tracking_enabled", "Enable/disable mob death tracking", true)]
		public static bool MOB_DEATH_TRACKING_ENABLED;

		/// <summary>
		/// Only drop exploration items from rare mobs
		/// </summary>
		[ServerProperty("server", "exploration_rare_mob_only", "Only drop exploration items from rare mobs", false)]
		public static bool EXPLORATION_RARE_MOB_ONLY;

		/// <summary>
		/// Days to track mob deaths for determining rarity
		/// </summary>
		[ServerProperty("server", "mob_death_window_days", "Days to track mob deaths", 14)]
		public static int MOB_DEATH_WINDOW_DAYS;

		/// <summary>
		/// Bottom percentile considered rare for exploration drops
		/// </summary>
		[ServerProperty("server", "exploration_rare_mob_percentile", "Bottom percentile considered rare", 20)]
		public static int EXPLORATION_RARE_MOB_PERCENTILE;

		[ServerProperty("exploration", "exploration_legacy_write_enabled", "Write discoveries to the legacy player_explored table. Keep enabled until normalized backfill validation is complete.", true)]
		public static bool EXPLORATION_LEGACY_WRITE_ENABLED;

		[ServerProperty("exploration", "exploration_normalized_write_enabled", "Write discoveries to the normalized exploration tables. Enable before starting the backfill.", false)]
		public static bool EXPLORATION_NORMALIZED_WRITE_ENABLED;

		[ServerProperty("exploration", "exploration_normalized_read_enabled", "Read discoveries exclusively from the normalized exploration tables after backfill validation.", false)]
		public static bool EXPLORATION_NORMALIZED_READ_ENABLED;
        #endregion

        #region CHAT
        /// <summary>
        /// Enable Cross-Realm Chat for Advice Channel
        /// </summary>
        [ServerProperty("chat", "enable_advice_xrealm_chat", "Enable Cross-Realm Chat for Advice Channel", false)]
        public static bool ENABLE_ADVICE_XREALM_CHAT;
        #endregion

        #region WORLD
        /// <summary>
        /// Epic encounters strength: 100 is 100% base strength
        /// </summary>
        [ServerProperty("world", "set_difficulty_on_epic_encounters", "Tune encounters taggued <Epic Encounter>. 0 means auto adaptative, others values are % of the initial difficulty (100%=initial difficulty)", 100)]
		public static int SET_DIFFICULTY_ON_EPIC_ENCOUNTERS;

		/// <summary>
		/// Master toggle for the raid encounter auto-scaling system
		/// </summary>
		[ServerProperty("world", "raid_scaling_enabled", "Toggles the raid encounter auto-scaling system (roster snapshot, HP/AF scaling, roster lockout, bonus loot, participation rewards). When false, encounters never activate and epic NPCs use the legacy per-attacker armor scaling. Flipping it off mid-fight does not clear already-active encounters - they end normally, it only prevents new snapshots.", true)]
		public static bool RAID_SCALING_ENABLED;

		/// <summary>
		/// Raid size a raid encounter is balanced around, and below which it isn't scaled up
		/// </summary>
		[ServerProperty("world", "raid_scaling_baseline_size", "Raid encounter scaling: roster size the encounter is balanced around. Smaller rosters fight the unscaled encounter.", 8)]
		public static int RAID_SCALING_BASELINE_SIZE;

		/// <summary>
		/// Raid size above which a raid encounter isn't scaled up anymore
		/// </summary>
		[ServerProperty("world", "raid_scaling_max_size", "Raid encounter scaling: roster size cap. Larger raids fight the capped version of the encounter.", 80)]
		public static int RAID_SCALING_MAX_SIZE;

		/// <summary>
		/// Health added per roster member above the baseline, as a fraction of the baseline health pool
		/// </summary>
		[ServerProperty("world", "raid_scaling_hp_per_extra_player", "Raid encounter scaling: health added per roster member above the baseline, as a fraction of the baseline health pool.", 0.10)]
		public static double RAID_SCALING_HP_PER_EXTRA_PLAYER;

		/// <summary>
		/// Fraction of the roster expected to be registered as active at any given time
		/// </summary>
		[ServerProperty("world", "raid_scaling_active_fraction", "Raid encounter scaling: fraction of the roster expected to be active at any given time. Attacking, healing, buffing and debuffing the encounter all register, so support roles count too.", 0.75)]
		public static double RAID_SCALING_ACTIVE_FRACTION;

		/// <summary>
		/// Armor factor increase applied when none of the expected attackers is attacking
		/// </summary>
		[ServerProperty("world", "raid_scaling_af_idle_weight", "Raid encounter scaling: armor factor increase applied when none of the expected attackers is attacking.", 0.75)]
		public static double RAID_SCALING_AF_IDLE_WEIGHT;

		/// <summary>
		/// Sliding window during which a roster member who landed an attack still counts as active for armor scaling
		/// </summary>
		[ServerProperty("world", "raid_scaling_activity_window_seconds", "Raid encounter scaling: sliding window, in seconds, during which a roster member who landed an attack still counts as active for armor scaling.", 30)]
		public static int RAID_SCALING_ACTIVITY_WINDOW_SECONDS;

		/// <summary>
		/// Roster members above the baseline needed for one bonus loot roll
		/// </summary>
		[ServerProperty("world", "raid_scaling_item_share_size", "Raid encounter scaling: roster members above the baseline needed for one bonus loot roll.", 5)]
		public static int RAID_SCALING_ITEM_SHARE_SIZE;

		/// <summary>
		/// Minutes a participant who logged out stays eligible for encounter rewards
		/// </summary>
		[ServerProperty("world", "raid_scaling_quit_grace_minutes", "Raid encounter scaling: minutes a participant who logged out stays eligible for the encounter's personal rewards. Rewards earned while logged out are handed over on the next login.", 20)]
		public static int RAID_SCALING_QUIT_GRACE_MINUTES;

		/// <summary>
		/// A serialised list of disabled RegionIDs
		/// </summary>
		[ServerProperty("world", "disabled_regions", "Serialized list of disabled region IDs, separated by semi-colon or a range with a dash (ie 1-5;7;9)", "")]
		public static string DISABLED_REGIONS = string.Empty;

		/// <summary>
		/// Should the server disable the tutorial zone
		/// </summary>
		[ServerProperty("world", "disable_tutorial", "should the server disable the tutorial zone", false)]
		public static bool DISABLE_TUTORIAL;

		[ServerProperty("world", "world_item_decay_time", "How long (milliseconds) will an item dropped on the ground stay in the world.", (uint) 180000)]
		public static uint WORLD_ITEM_DECAY_TIME;

		[ServerProperty("world", "campfire_duration_minutes", "How many minutes a Tinderbox campfire remains in the world before vanishing.", 10)]
		public static int CAMPFIRE_DURATION_MINUTES;

		[ServerProperty("world", "world_pickup_distance", "How far before you can no longer pick up an object (loot for example).", 256)]
		public static int WORLD_PICKUP_DISTANCE;

		[ServerProperty("world", "world_day_increment", "Larger increments make shorter days. Because night time is 25% faster, it should ideally be a multiple of 4.", (uint) 24)]
		public static uint WORLD_DAY_INCREMENT;

		[ServerProperty("world", "world_npc_update_interval", "How often (milliseconds) will npc's broadcast updates to the clients.", (uint) 5000)]
		public static uint WORLD_NPC_UPDATE_INTERVAL;

		[ServerProperty("world", "world_object_update_interval", "How often (milliseconds) will objects (static, housing, doors) broadcast updates to the clients.", (uint) 30000)]
		public static uint WORLD_OBJECT_UPDATE_INTERVAL;

		[ServerProperty("world", "world_player_update_interval", "How often (milliseconds) will players be checked for updates.", (uint) 1000)]
		public static uint WORLD_PLAYER_UPDATE_INTERVAL;

		[ServerProperty("world", "weather_check_interval", "How often (milliseconds) will weather be checked for a chance to start a storm.", 5 * 60 * 1000)]
		public static int WEATHER_CHECK_INTERVAL;

		[ServerProperty("world", "weather_chance", "What is the chance of starting a storm.", 5)]
		public static int WEATHER_CHANCE;

		[ServerProperty("world", "weather_log_events", "Should weather events be shown in the Log (and on the console).", true)]
		public static bool WEATHER_LOG_EVENTS;

		[ServerProperty("world", "weather_snow_enabled", "Snow for everyone. Off: no falling or settled snow on any launcher client (the weather packet tells btmod), and blizzards bring no snow. Changes reach players in the world within ~20 s.", true)]
		public static bool WEATHER_SNOW_ENABLED;

		[ServerProperty("world", "blizzard_enabled", "Scheduled blizzards over each realm's lands (see blizzard_regions).", true)]
		public static bool BLIZZARD_ENABLED;

		[ServerProperty("world", "blizzard_interval_min", "Shortest time (minutes, real time) from one blizzard's start to the next in the same realm.", 180)]
		public static int BLIZZARD_INTERVAL_MIN;

		[ServerProperty("world", "blizzard_interval_max", "Longest time (minutes, real time) from one blizzard's start to the next in the same realm.", 240)]
		public static int BLIZZARD_INTERVAL_MAX;

		[ServerProperty("world", "blizzard_duration", "How long a blizzard lasts (minutes, real time): build-up, peak and taper.", 45)]
		public static int BLIZZARD_DURATION;

		[ServerProperty("world", "blizzard_regions", "Regions that get scheduled blizzards, comma separated; each gets its own staggered schedule (frontier zones in them too; see blizzard_clear_zones).", "239,240,241")]
		public static string BLIZZARD_REGIONS;

		[ServerProperty("world", "blizzard_clear_zones", "Zones that stay clear during a blizzard, comma separated zone IDs (104 Muspelheim: snow must not lie on lava).", "104")]
		public static string BLIZZARD_CLEAR_ZONES;

		[ServerProperty("world", "blizzard_region_rarity", "Regions with fewer blizzards, comma separated region:N (only every Nth of its scheduled blizzards happens). 241:2 = Hibernia half as often.", "241:2")]
		public static string BLIZZARD_REGION_RARITY;

		[ServerProperty("world", "autobot_max", "Most autonomous bots (/autobot) in the world at once. Each is a full player object ticked on the game loop.", 5000)]
		public static int AUTOBOT_MAX;

		[ServerProperty("world", "autobot_quests_enabled", "Allow autonomous bots to quest. False overrides individual party settings for existing, new and restored bots.", true)]
		public static bool AUTOBOT_QUESTS_ENABLED = true;

		[ServerProperty("world", "server_los_enabled", "Calculate line of sight on the server from collision assets. If false, or in zones without collision assets, the client's line of sight replies are used.", true)]
		public static bool SERVER_LOS_ENABLED = true;

		[ServerProperty("world", "check_los_before_aggro", "Should we perform LoS checks before allowing standard NPCs to aggro from proximity.", true)]
		public static bool CHECK_LOS_BEFORE_AGGRO;

		[ServerProperty("world", "check_los_before_aggro_fnf", "Should we perform LoS checks before allowing FnF turrets to aggro from proximity. If false, they will attempt to cast behind walls.", false)]
		public static bool CHECK_LOS_BEFORE_AGGRO_FNF;

		[ServerProperty("world", "check_los_during_npc_ranged_attack", "Should NPCs perform LoS checks during ranged attacks.", false)]
		public static bool CHECK_LOS_DURING_NPC_RANGED_ATTACK;

		[ServerProperty("world", "check_los_during_ranged_attack_minimum_interval", "The minimum interval (milliseconds) between two LoS checks performed during a ranged attack. Used by NPCs only.", 200)]
		public static int CHECK_LOS_DURING_RANGED_ATTACK_MINIMUM_INTERVAL;

		[ServerProperty("world", "check_range_at_npc_ranged_attack_end", "Should NPCs check range at the end of a ranged attack.", false)]
		public static bool CHECK_RANGE_AT_NPC_RANGED_ATTACK_END;

		[ServerProperty("world", "check_los_during_player_cast", "Should players perform LoS checks during spell casts.", true)]
		public static bool CHECK_LOS_DURING_PLAYER_CAST;

		[ServerProperty("world", "check_los_during_npc_cast", "Should NPCs perform LoS checks during spell casts.", false)]
		public static bool CHECK_LOS_DURING_NPC_CAST;

		[ServerProperty("world", "check_los_during_cast_minimum_interval", "The minimum interval (milliseconds) between two LoS checks performed during a spell cast.", 200)]
		public static int CHECK_LOS_DURING_CAST_MINIMUM_INTERVAL;

		[ServerProperty("world", "check_range_at_npc_cast_end", "Should NPCs check range at the end of a spell cast.", false)]
		public static bool CHECK_RANGE_AT_NPC_CAST_END;

		[ServerProperty("world", "los_check_timeout", "After how long (milliseconds) should a los check timeout. If less than 0, the default ECS timer interval will be used.", 1500)]
		public static int LOS_CHECK_TIMEOUT;

		[ServerProperty("world", "gravestone_decay_time", "Minimum time (days) before a gravestone is removed from the world. 0 means no gravestones will be removed.", 7)]
		public static int GRAVESTONE_DECAY_TIME;

		/// <summary>
		/// HPs gained per champion's level
		/// </summary>
		[ServerProperty("world", "hps_per_championlevel", "The amount of extra HPs gained each time you reach a new Champion's Level", 40)]
		public static int HPS_PER_CHAMPIONLEVEL;

		/// <summary>
		/// Time player must wait after failed task
		/// </summary>
		[ServerProperty("world", "task_pause_ticks", "Time player must wait after failed task check to get new chance for a task, in milliseconds", 5 * 60 * 1000)]
		public static int TASK_PAUSE_TICKS;

		/// <summary>
		/// Should we handle tasks with items
		/// </summary>
		[ServerProperty("world", "task_give_random_item", "Task is also rewarded with ROG ?", false)]
		public static bool TASK_GIVE_RANDOM_ITEM;

		/// <summary>
		/// Should we enable Zone Bonuses?
		/// </summary>
		[ServerProperty("world", "enable_zone_bonuses", "Are Zone Bonuses Enabled?", false)]
		public static bool ENABLE_ZONE_BONUSES;

		/// <summary>
		/// List of ZoneId where personnal mount is allowed
		/// </summary>
		[ServerProperty("world", "allow_personnal_mount_in_regions", "CSV Regions where player mount is allowed", "")]
		public static string ALLOW_PERSONNAL_MOUNT_IN_REGIONS;

		/// <summary>
		/// Display the zonepoint with a choosen model
		/// </summary>
		[ServerProperty("world", "zonepoint_npctemplate", "Display the zonepoint with the following npctemplate. 0 for no display", 0)]
		public static int ZONEPOINT_NPCTEMPLATE;
		#endregion

		#region RATES
		/// <summary>
		/// Xp Cap for a player.  Given in percent of level.  Default is 125%
		/// </summary>
		[ServerProperty("rates", "XP_Cap_Percent", "Maximum XP a player can earn given in percent of their level. Default is 125%", 125)]
		public static int XP_CAP_PERCENT;

		/// <summary>
		/// Xp Cap for a player vs player kill.  Given in percent of level.  Default is 125%
		/// </summary>
		[ServerProperty("rates", "XP_PVP_Cap_Percent", "Maximum XP a player can earn killing another player, given in percent of their level. Default is 125%", 125)]
		public static int XP_PVP_CAP_PERCENT;

		/// <summary>
		/// The Experience Rate
		/// </summary>
		[ServerProperty("rates", "xp_rate", "The Experience Points Rate Modifier - Edit this to change the rate at which you gain experience points e.g 1.5 is 50% more 2.0 is twice the amount (100%) 0.5 is half the amount (50%)", 1.0)]
		public static double XP_RATE;

		/// <summary>
		/// The CL Experience Rate
		/// </summary>
		[ServerProperty("rates", "cl_xp_rate", "The Champion Level Experience Points Rate Modifier - Edit this to change the rate at which you gain CL experience points e.g 1.5 is 50% more 2.0 is twice the amount (100%) 0.5 is half the amount (50%)", 1.0)]
		public static double CL_XP_RATE;

		/// <summary>
		/// RvR Zones XP Rate
		/// </summary>
		[ServerProperty("rates", "rvr_zones_xp_rate", "The RvR zones Experience Points Rate Modifier", 1.0)]
		public static double RvR_XP_RATE;

		/// <summary>
		/// Number of yellow con kills that each exploration item should be worth in XP
		/// </summary>
		[ServerProperty("exploration", "exploration_kills_per_item", "Number of yellow con kills that each exploration item should be worth in XP", 15)]
		public static int EXPLORATION_KILLS_PER_ITEM;

		/// <summary>
		/// Maximum number of exploration items that can be used per level
		/// </summary>
		[ServerProperty("exploration", "exploration_items_per_level", "Maximum number of exploration items that can be used per level", 10)]
		public static int EXPLORATION_ITEMS_PER_LEVEL;

		/// <summary>
		/// The Realm Points Rate
		/// </summary>
		[ServerProperty("rates", "rp_rate", "The Realm Points Rate Modifier - Edit this to change the rate at which you gain realm points e.g 1.5 is 50% more 2.0 is twice the amount (100%) 0.5 is half the amount (50%)", 1.0)]
		public static double RP_RATE;

		/// <summary>
		/// The Bounty Points Rate
		/// </summary>
		[ServerProperty("rates", "bp_rate", "The Bounty Points Rate Modifier - Edit this to change the rate at which you gain bounty points e.g 1.5 is 50% more 2.0 is twice the amount (100%) 0.5 is half the amount (50%)", 1.0)]
		public static double BP_RATE;

		/// <summary>
		/// Extra armor factor granted to players per level when calculating incoming melee damage
		/// </summary>
		[ServerProperty("rates", "player_extra_af_per_level", "Extra armor factor added to players per level when they are hit by melee attacks. 0.4 matches the Camelot Herald formula, Phoenix used 0.9.", 0.55)]
		public static double PLAYER_EXTRA_AF_PER_LEVEL;

		/// <summary>
		/// The damage players do against monsters with melee
		/// </summary>
		[ServerProperty("rates", "pve_melee_damage", "The PvE Melee Damage Modifier - Edit this to change the amount of melee damage done when fighting mobs e.g 1.5 is 50% more damage 2.0 is twice the damage (100%) 0.5 is half the damage (50%)", 1.0)]
		public static double PVE_MELEE_DAMAGE;

		/// <summary>
		/// The damage players do against monsters with spells
		/// </summary>
		[ServerProperty("rates", "pve_spell_damage", "The PvE Spell Damage Modifier - Edit this to change the amount of spell damage done when fighting mobs e.g 1.5 is 50% more damage 2.0 is twice the damage (100%) 0.5 is half the damage (50%)", 1.0)]
		public static double PVE_SPELL_DAMAGE = 1.0;

		/// <summary>
		/// The damage players do against players with melee
		/// </summary>
		[ServerProperty("rates", "pvp_melee_damage", "The PvP Melee Damage Modifier - Edit this to change the amount of melee damage done when fighting players e.g 1.5 is 50% more damage 2.0 is twice the damage (100%) 0.5 is half the damage (50%)", 1.0)]
		public static double PVP_MELEE_DAMAGE;

		/// <summary>
		/// The damage players do against players with spells
		/// </summary>
		[ServerProperty("rates", "pvp_spell_damage", "The PvP Spell Damage Modifier - Edit this to change the amount of spell damage done when fighting players e.g 1.5 is 50% more damage 2.0 is twice the damage (100%) 0.5 is half the damage (50%)", 1.0)]
		public static double PVP_SPELL_DAMAGE;

		/// <summary>
		/// The % value of gainrps when heal a players recently damaged in rvr.
		/// </summary>
		[ServerProperty("rates", "heal_pvp_damage_value_rp", "How many % of heal final value is obtained in rps?", 8)]
		public static int HEAL_PVP_DAMAGE_VALUE_RP;

		/// <summary>
		/// The highest possible Block Rate against an Enemy (Hard Cap)
		/// </summary>
		[ServerProperty("rates", "block_cap", "Block Rate Cap Modifier - Edit this to change the highest possible block rate against an enemy (Hard Cap) in game e.g .60 = 60%", 1.00)]
		public static double BLOCK_CAP;

		///<summary>
		/// The highest possible Evade Rate against an Enemy (Hard Cap)
		/// </summary>
		[ServerProperty("rates", "evade_cap", "Evade Rate Cap Modifier - Edit this to change the highest possible evade rate against an enemy (Hard Cap) in game e.g .50 = 50%", 0.50)]
		public static double EVADE_CAP;

		///<summary>
		///The highest possible Parry Rate against an Enemy (Hard Cap)
		/// </summary>
		[ServerProperty("rates", "parry_cap", "Parry Rate Cap Modifier - Edit this to change the highest possible parry rate against an enemy (Hard Cap) in game e.g .50 = 50%", 0.50)]
		public static double PARRY_CAP;

		/// <summary>
		/// The money drop modifier
		/// </summary>
		[ServerProperty("rates", "money_drop", "Money Drop Modifier - Edit this to change the amount of money which is dropped e.g 1.5 is 50% more 2.0 is twice the amount (100%) 0.5 is half the amount (50%)", 1.0)]
		public static double MONEY_DROP;
		
		/// <summary>
		/// Additional money drop modifier for named monsters
		/// </summary>
		[ServerProperty("rates", "named_mob_money_drop_multiplier", "Additional money multiplier applied when a named monster is killed", 10.0)]
		public static double NAMED_MOB_MONEY_DROP_MULTIPLIER;
		
		/// <summary>
		/// The small chest drop chance
		/// </summary>
		[ServerProperty("rates", "base_smallchest_chance", "Percentage chance that a mob will drop a small chest of money", 10)]
		public static int BASE_SMALLCHEST_CHANCE;
		
		/// <summary>
		/// The math multiplier for small chest value
		/// </summary>
		[ServerProperty("rates", "smallchest_multiplier", "The math multiplier for small chest value. Increase for more gold", 10)]
		public static int SMALLCHEST_MULTIPLIER;
		
		/// <summary>
		/// The large chest drop chance
		/// </summary>
		[ServerProperty("rates", "base_largechest_chance", "Percentage chance that a mob will drop a large chest of money", 5)]
		public static int BASE_LARGECHEST_CHANCE;
		
		/// <summary>
		/// The math multiplier for small chest value
		/// </summary>
		[ServerProperty("rates", "largechest_multiplier", "The math multiplier for large chest value. Increase for more gold", 17)]
		public static int LARGECHEST_MULTIPLIER;
		
		/// <summary>
		/// The time until a player is worth rps again after death
		/// </summary>
		[ServerProperty("rates", "rp_worth_seconds", "Realm Points Worth Seconds - Edit this to change how many seconds until a player is worth RPs again after being killed ", 300)]
		public static int RP_WORTH_SECONDS;

		/// <summary>
		/// Health Regen Rate
		/// </summary>
		[ServerProperty("rates", "health_regen_amount_modifier", "Health regen amount modifier", 1.0)]
		public static double HEALTH_REGEN_AMOUNT_MODIFIER;

		/// <summary>
		/// Endurance Regen Rate
		/// </summary>
		[ServerProperty("rates", "endurance_regen_amount_modifier", "Endurance regen amount modifier", 1.0)]
		public static double ENDURANCE_REGEN_AMOUNT_MODIFIER;

        /// <summary>
        /// The Endurance buff regen cap
        /// </summary>
        [ServerProperty("rates", "endurance_regen_cap", "Endurance buff regen cap", 5.0)]
        public static double ENDURANCE_BUFF_REGEN_CAP;

        /// <summary>
        /// Mana Regen Rate
        /// </summary>
        [ServerProperty("rates", "mana_regen_amount_modifier", "Mana regen amount modifier", 1.0)]
		public static double MANA_REGEN_AMOUNT_MODIFIER;

		[ServerProperty("rates", "mana_regen_amount_halved_below_50_percent", "Should the mana regen amount be halved below 50%? Affects list casters only.", true)]
		public static bool MANA_REGEN_AMOUNT_HALVED_BELOW_50_PERCENT;

		/// <summary>
		/// Items sell ratio
		/// </summary>
		[ServerProperty("rates", "item_sell_ratio", "Merchants are buying items at the % of initial value", 50)]
		public static int ITEM_SELL_RATIO;

		/// <summary>
		/// Chance for condition loss on weapons and armor
		/// </summary>
		[ServerProperty("rates", "item_condition_loss_chance", "What chance does armor or weapon have to lose condition?", 5)]
		public static int ITEM_CONDITION_LOSS_CHANCE;

		/// <summary>
		/// Under level 35 mount speed, live like = 135
		/// </summary>
		[ServerProperty("rates", "mount_under_level_35_speed", "What is the speed of player controlled mounts under level 35?", (short)135)]
		public static short MOUNT_UNDER_LEVEL_35_SPEED;

		/// <summary>
		/// Over level 35 mount speed, live like = 145
		/// </summary>
		[ServerProperty("rates", "mount_over_level_35_speed", "What is the speed of player controlled mounts over level 35?", (short)145)]
		public static short MOUNT_OVER_LEVEL_35_SPEED;

		/// <summary>
		/// Relic Bonus Modifier
		/// </summary>
		[ServerProperty("rates", "relic_owning_bonus", "Relic Owning Bonus in percent per relic (default 10%) in effect when owning enemy relic", (short)10)]
		public static short RELIC_OWNING_BONUS;

        /// <summary>
        /// Shield Swap Endurance Cost
        /// </summary>
        [ServerProperty("rates", "shield_swap_endo_cost", "The amount of endurance it costs to swap a shield in with weapon sets.", (short)10)]
        public static short SHIELD_SWAP_ENDURANCE_COST;

        #endregion

        #region NPCs
        /// <summary>
        /// Doppelganger realm point value
        /// </summary>
        [ServerProperty("npc", "doppelganger_realm_points", "Realm point value of doppelgangers.", 400)]
		public static int DOPPELGANGER_REALM_POINTS;

		/// <summary>
		/// Doppelganger bounty point value
		/// </summary>
		[ServerProperty("npc", "doppelganger_bounty_points", "Bounty point value of doppelgangers.", 250)]
		public static int DOPPELGANGER_BOUNTY_POINTS;

		[ServerProperty("npc", "force_mob_autoset_stats", "Should standard NPCs have their stat automatically set using server properties (discarding database values).", true)]
		public static bool FORCE_MOB_AUTOSET_STATS;

		/// <summary>
		/// Base Value to use when auto-setting STR stat.
		/// </summary>
		[ServerProperty("npc", "mob_autoset_str_base", "Base Value to use when auto-setting STR stat.", (short)30)]
		public static short MOB_AUTOSET_STR_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting STR stat.
		/// </summary>
		[ServerProperty("npc", "mob_autoset_str_multiplier", "Multiplier to use when auto-setting STR stat. Multiplied by 10 when applied.", 1.0)]
		public static double MOB_AUTOSET_STR_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting CON stat.
		/// </summary>
		[ServerProperty("npc", "mob_autoset_con_base", "Base Value to use when auto-setting CON stat.", (short)30)]
		public static short MOB_AUTOSET_CON_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting CON stat.
		/// </summary>
		[ServerProperty("npc", "mob_autoset_con_multiplier", "Multiplier to use when auto-setting CON stat.", 1.0)]
		public static double MOB_AUTOSET_CON_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting DEX stat.
		/// </summary>
		[ServerProperty("npc", "mob_autoset_dex_base", "Base Value to use when auto-setting DEX stat.", (short)30)]
		public static short MOB_AUTOSET_DEX_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting DEX stat.
		/// </summary>
		[ServerProperty("npc", "mob_autoset_dex_multiplier", "Multiplier to use when auto-setting DEX stat.", 1.0)]
		public static double MOB_AUTOSET_DEX_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting QUI stat.
		/// </summary>
		[ServerProperty("npc", "mob_autoset_qui_base", "Base Value to use when auto-setting qui stat.", (short)30)]
		public static short MOB_AUTOSET_QUI_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting QUI stat.
		/// </summary>
		[ServerProperty("npc", "mob_autoset_qui_multiplier", "Multiplier to use when auto-setting QUI stat.", 1.0)]
		public static double MOB_AUTOSET_QUI_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting INT stat.
		/// </summary>
		[ServerProperty("npc", "mob_autoset_int_base", "Base Value to use when auto-setting INT stat.", (short)30)]
		public static short MOB_AUTOSET_INT_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting INT stat.
		/// </summary>
		[ServerProperty("npc", "mob_autoset_int_multiplier", "Multiplier to use when auto-setting INT stat.", 1.0)]
		public static double MOB_AUTOSET_INT_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting pet STR stat.
		/// </summary>
		[ServerProperty("npc", "pet_autoset_str_base", "Base Value to use when auto-setting Pet STR stat.", (short)30)]
		public static short PET_AUTOSET_STR_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting pet STR stat.
		/// </summary> 
		[ServerProperty("npc", "pet_autoset_str_multiplier", "Multiplier to use when auto-setting Pet STR stat. Multiplied by 10 when applied.", 1.0)]
		public static double PET_AUTOSET_STR_MULTIPLIER;
		
		/// Base Value to use when auto-setting pet CON stat.
		/// </summary>
		[ServerProperty("npc", "pet_autoset_con_base", "Base Value to use when auto-setting Pet CON stat.", (short)30)]
		public static short PET_AUTOSET_CON_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting pet CON stat.
		/// </summary>
		[ServerProperty("npc", "pet_autoset_con_multiplier", "Multiplier to use when auto-setting Pet CON stat.", 1.0)]
		public static double PET_AUTOSET_CON_MULTIPLIER;

		/// Base Value to use when auto-setting Pet DEX stat.
		/// </summary>
		[ServerProperty("npc", "pet_autoset_dex_base", "Base Value to use when auto-setting Pet DEX stat.", (short)30)]
		public static short PET_AUTOSET_DEX_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting pet DEX stat.
		/// </summary>
		[ServerProperty("npc", "pet_autoset_dex_multiplier", "Multiplier to use when auto-setting Pet DEX stat.", 1.0)]
		public static double PET_AUTOSET_DEX_MULTIPLIER;

		/// Base Value to use when auto-setting Pet QUI stat.
		/// </summary>
		[ServerProperty("npc", "pet_autoset_qui_base", "Base Value to use when auto-setting Pet QUI stat.", (short)30)]
		public static short PET_AUTOSET_QUI_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting pet QUI stat.
		/// </summary>
		[ServerProperty("npc", "pet_autoset_qui_multiplier", "Multiplier to use when auto-setting Pet QUI stat. ", 1.0)]
		public static double PET_AUTOSET_QUI_MULTIPLIER;

		/// <summary>
		/// Multiplier to use when auto-setting pet INT stat.
		/// INT is the stat used for spell damage for mobs/pets
		/// </summary>
		[ServerProperty("npc", "pet_autoset_int_base", "Multiplier to use when auto-setting Pet INT stat.", (short)30)]
		public static short PET_AUTOSET_INT_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting pet INT stat.
		/// INT is the stat used for spell damage for mobs/pets
		/// </summary>
		[ServerProperty("npc", "pet_autoset_int_multiplier", "Multiplier to use when auto-setting Pet INT stat.", 1.0)]
		public static double PET_AUTOSET_INT_MULTIPLIER;

		// Necro pet stat properties

		/// <summary>
		/// Base value to use when setting strength for most necromancer pets.
		/// </summary>
		[ServerProperty("npc", "necro_pet_str_base", "Base value to use when setting strength for most necromancer pets.", (short)60)]
		public static short NECRO_PET_STR_BASE;

		/// <summary>
		/// Multiplier to use when setting strength for most necromancer pets.
		/// </summary>
		[ServerProperty("npc", "necro_pet_str_multiplier", "Multiplier to use when setting strength for most necromancer pets.", 1.0)]
		public static double NECRO_PET_STR_MULTIPLIER;

		/// <summary>
		/// Base value to use when setting constitution for most necromancer pets.
		/// </summary>
		[ServerProperty("npc", "necro_pet_con_base", "Base value to use when setting constitution for most necromancer pets.", (short)60)]
		public static short NECRO_PET_CON_BASE;

		/// <summary>
		/// Multiplier to use when setting constitution for most necromancer pets.
		/// </summary>
		[ServerProperty("npc", "necro_pet_con_multiplier", "Multiplier to use when setting constitution for most necromancer pets.", 0.5)]
		public static double NECRO_PET_CON_MULTIPLIER;

		/// <summary>
		/// Base value to use when setting dexterity for most necromancer pets.
		/// </summary>
		[ServerProperty("npc", "necro_pet_dex_base", "Base value to use when setting dexterity for most necromancer pets.", (short)60)]
		public static short NECRO_PET_DEX_BASE;

		/// <summary>
		/// Multiplier to use when setting dexterity for most necromancer pets.
		/// </summary>
		[ServerProperty("npc", "necro_pet_dex_multiplier", "Multiplier to use when setting dexterity for most necromancer pets.", 0.0)]
		public static double NECRO_PET_DEX_MULTIPLIER;

		/// <summary>
		/// Base value to use when setting quickness for most necromancer pets.
		/// </summary>
		[ServerProperty("npc", "necro_pet_qui_base", "Base value to use when setting quickness for most necromancer pets.", (short)60)]
		public static short NECRO_PET_QUI_BASE;

		/// <summary>
		/// Multiplier to use when setting quickness for most necromancer pets.
		/// </summary>
		[ServerProperty("npc", "necro_pet_qui_multiplier", "Multiplier to use when setting quickness for most necromancer pets.", 0.3333)]
		public static double NECRO_PET_QUI_MULTIPLIER;

		/// <summary>
		/// Base value to use when setting intelligence for most necromancer pets.
		/// </summary>
		[ServerProperty("npc", "necro_pet_int_base", "Base value to use when setting intelligence for most necromancer pets.", (short)60)]
		public static short NECRO_PET_INT_BASE;

		/// <summary>
		/// Multiplier to use when setting intelligence for most necromancer pets.
		/// </summary>
		[ServerProperty("npc", "necro_pet_int_multiplier", "Multiplier to use when setting intelligence for most necromancer pets.", 0.3333)]
		public static double NECRO_PET_INT_MULTIPLIER;

		/// <summary>
		/// Base value to use when setting strength for greater necroservant pets.
		/// </summary>
		[ServerProperty("npc", "necro_greater_pet_str_base", "Base value to use when setting strength for greater necroservant pets.", (short)60)]
		public static short NECRO_GREATER_PET_STR_BASE;

		/// <summary>
		/// Multiplier to use when setting strength for greater necroservant pets.
		/// </summary>
		[ServerProperty("npc", "necro_greater_pet_str_multiplier", "Multiplier to use when setting strength for greater necroservant pets.", 0.0)]
		public static double NECRO_GREATER_PET_STR_MULTIPLIER;

		/// <summary>
		/// Base value to use when setting constitution forgreater necroservant pets.
		/// </summary>
		[ServerProperty("npc", "necro_greater_pet_con_base", "Base value to use when setting constitution for greater necroservant pets.", (short)60)]
		public static short NECRO_GREATER_PET_CON_BASE;

		/// <summary>
		/// Multiplier to use when setting constitution for greater necroservant pets.
		/// </summary>
		[ServerProperty("npc", "necro_greater_pet_con_multiplier", "Multiplier to use when setting constitution for greater necroservant pets.", 0.3333)]
		public static double NECRO_GREATER_PET_CON_MULTIPLIER;

		/// <summary>
		/// Base value to use when setting dexterity for greater necroservant pets.
		/// </summary>
		[ServerProperty("npc", "necro_greater_pet_dex_base", "Base value to use when setting dexterity for greater necroservant pets.", (short)60)]
		public static short NECRO_GREATER_PET_DEX_BASE;

		/// <summary>
		/// Multiplier to use when setting dexterity for greater necroservant pets.
		/// </summary>
		[ServerProperty("npc", "necro_greater_pet_dex_multiplier", "Multiplier to use when setting dexterity for greater necroservant pets.", 0.5)]
		public static double NECRO_GREATER_PET_DEX_MULTIPLIER;

		/// <summary>
		/// Base value to use when setting quickness for greater necroservant pets.
		/// </summary>
		[ServerProperty("npc", "necro_greater_pet_qui_base", "Base value to use when setting quickness for greater necroservant pets.", (short)60)]
		public static short NECRO_GREATER_PET_QUI_BASE;

		/// <summary>
		/// Multiplier to use when setting quickness for greater necroservant pets.
		/// </summary>
		[ServerProperty("npc", "necro_greater_pet_qui_multiplier", "Multiplier to use when setting quickness for greater necroservant pets.", 1.0)]
		public static double NECRO_GREATER_PET_QUI_MULTIPLIER;

		/// <summary>
		/// Base value to use when setting intelligence for greater necroservant pets.
		/// </summary>
		[ServerProperty("npc", "necro_greater_pet_int_base", "Base value to use when setting intelligence for greater necroservant pets.", (short)60)]
		public static short NECRO_GREATER_PET_INT_BASE;

		/// <summary>
		/// Multiplier to use when setting intelligence for greater necroservant pets.
		/// </summary>
		[ServerProperty("npc", "necro_greater_pet_int_multiplier", "Multiplier to use when setting intelligence for greater necroservant pets.", 0.3333)]
		public static double NECRO_GREATER_PET_INT_MULTIPLIER;

		/// <summary>
		/// How often should pets think?
		/// </summary>
		[ServerProperty("npc", "pet_think_interval", "How often should pets think?", 600)]
		public static int PET_THINK_INTERVAL;

		/// <summary>
		/// Scale pet spell values according to their level?
		/// </summary>
		[ServerProperty("npc", "pet_bd_commander_taunt_multiplier", "Percentage of damage that BD commanders get as extra aggro when taunting, e.g. a taunting BD commander gets 150% normal aggro at 50, 200% at 100, 250% at 150 etc. ", 150)]
		public static int PET_BD_COMMANDER_TAUNT_VALUE;

		/// <summary>
		/// Minimum respawn time for npc's without a set respawninterval
		/// </summary>
		[ServerProperty("npc", "npc_min_respawn_interval", "Minimum respawn time, in minutes, for npc's without a set respawninterval", 5)]
		public static int NPC_MIN_RESPAWN_INTERVAL;

		/// <summary>
		/// Respawn Interval for Shrouded Isles Epic Encounter
		/// </summary>
		[ServerProperty("world", "set_si_epic_encounter_respawninterval", "Respawn Time, in minutes, for Epic Encounters in Shrouded Isles", 60)]
		public static int SET_SI_EPIC_ENCOUNTER_RESPAWNINTERVAL;

		/// <summary>
		/// Respawn Interval for Normal Epic Game Boss Encounter
		/// </summary>
		[ServerProperty("world", "set_epic_game_encounter_respawninterval", "Respawn Time, in minutes, for Normal Epic Game Encounters", 60)]
		public static int SET_EPIC_GAME_ENCOUNTER_RESPAWNINTERVAL;

		/// <summary>
		/// Respawn Interval for Epic Quest Mobs
		/// </summary>
		[ServerProperty("world", "set_epic_quest_encounter_respawninterval", "Respawn Time, in minutes, for Epic Quest Encounters", 30)]
		public static int SET_EPIC_QUEST_ENCOUNTER_RESPAWNINTERVAL;

		/// <summary>
		/// How long a monster's body stays on the ground after it dies
		/// </summary>
		[ServerProperty("world", "monster_corpse_duration", "Seconds a monster's body stays on the ground after death, for players who have not discovered its species in their bestiary (never longer than its respawn); right-clicking it digs through it like /dig and discovers the species. 0 = no bodies.", 120)]
		public static int MONSTER_CORPSE_DURATION;

		/// <summary>
		/// How often an autonomous bot digs through a monster's body
		/// </summary>
		[ServerProperty("world", "autobot_dig_corpse_chance", "Percent chance, per kill, that a nearby autonomous bot (/autobot) that has not discovered the monster's species walks to its body and digs through it like /dig, when its party is safe. 0 = bots never dig.", 30)]
		public static int AUTOBOT_DIG_CORPSE_CHANCE;

		/// <summary>
		/// Weapon damage cap for epic encounters that use melee weapons
		/// </summary>
		[ServerProperty("npc", "set_epic_encounter_weapon_damage_cap", "Maximum damage cap multipler for epic encounters that use melee weapons", 1.5)]
		public static double SET_EPIC_ENCOUNTER_WEAPON_DAMAGE_CAP;

		/// <summary>
		/// Allow Roam
		/// </summary>
		[ServerProperty("npc", "allow_roam", "Allow mobs to roam on the server", true)]
		public static bool ALLOW_ROAM;

		/// <summary>
		/// Chance for NPC to roam.
		/// </summary>
		[ServerProperty("npc", "gamenpc_roam_cooldown_min", "Minimum duration in seconds between two roams.", 5)]
		public static int GAMENPC_ROAM_COOLDOWN_MIN;

		/// <summary>
		/// Chance for NPC to roam.
		/// </summary>
		[ServerProperty("npc", "gamenpc_roam_cooldown_max", "Maximum duration in seconds between two roams.", 40)]
		public static int GAMENPC_ROAM_COOLDOWN_MAX;

		/// <summary>
		/// How often, in milliseconds, to check follow distance.  Lower numbers make NPC follow closer but increase load on server.
		/// </summary>
		[ServerProperty("npc", "gamenpc_followcheck_time", "How often, in milliseconds, to check follow distance. Lower numbers make NPC follow closer but increase load on server.", 100)]
		public static int GAMENPC_FOLLOWCHECK_TIME;

		/// <summary>
		/// Override the classtype of any npc with a classtype of DOL.GS.GameNPC
		/// </summary>
		[ServerProperty("npc", "gamenpc_default_classtype", "Change the classtype of any npc of classtype DOL.GS.GameNPC to this.", "DOL.GS.GameNPC")]
		public static string GAMENPC_DEFAULT_CLASSTYPE;

		/// <summary>
		/// Chances for npc (including pet) to style (chance is calculated randomly according to this value + the number of style the NPC own)
		/// </summary>
		[ServerProperty("npc", "gamenpc_chances_to_style", "Change the chance to fire a style for a mob or a pet", 20)]
		public static int GAMENPC_CHANCES_TO_STYLE;

		/// <summary>
		/// NPCs heal when a target is below what percentage of their health?
		/// </summary>
		[ServerProperty("npc", "npc_heal_threshold", "NPCs heal targets whose health falls below this percentage.", 75)]
		public static int NPC_HEAL_THRESHOLD;

		/// <summary>
		/// Pets heal when a target is below what percentage of their health?
		/// </summary>
		[ServerProperty("npc", "pet_heal_threshold", "Pets (including charmed NPCs, excluding Bonedancer pets) heal targets whose health falls below this percentage.", 50)]
		public static int PET_HEAL_THRESHOLD;

		/// <summary>
		/// Bonedancer healer pets heal when a target is below what percentage of their health?
		/// </summary>
		[ServerProperty("npc", "bonedancer_healer_pets_heal_threshold", "Bonedancer healer pets heal targets whose health falls below this percentage.", 90)]
		public static int BONEDANCER_HEALER_PET_HEAL_THRESHOLD;

		/// <summary>
		/// Expand the Wild Minion RA to also improve crit chance for ranged and spell attacks?
		/// </summary>
		[ServerProperty("npc", "expand_wild_minion", "Expand the Wild Minion RA to also improve crit chance for ranged and spell attacks?", false)]
		public static bool EXPAND_WILD_MINION;

		#endregion

		#region PVP / RVR

		/// <summary>
		/// PvP Immunity Timer - Killed by Mobs
		/// </summary>
		[ServerProperty("pvp", "Timer_Killed_By_Mob", "Immunity Timer When player killed in PvP, in seconds", 10)]
		public static int TIMER_KILLED_BY_MOB;

		/// <summary>
		/// PvP Immunity Timer - Killed by Player
		/// </summary>
		[ServerProperty("pvp", "Timer_Killed_By_Player", "Immunity Timer When player killed in PvP, in seconds", 10)]
		public static int TIMER_KILLED_BY_PLAYER;

		/// <summary>
		/// PvP Immunity Timer - Region Changed
		/// </summary>
		[ServerProperty("pvp", "Timer_Region_Changed", "Immunity Timer when player changes regions, in seconds", 10)]
		public static int TIMER_REGION_CHANGED;

		/// <summary>
		/// PvP Immunity Timer - Game Entered
		/// </summary>
		[ServerProperty("pvp", "Timer_Game_Entered", "Immunity Timer when player enters the game, in seconds", 10)]
		public static int TIMER_GAME_ENTERED;

		/// <summary>
		/// PvP Immunity Timer - Teleport
		/// </summary>
		[ServerProperty("pvp", "Timer_PvP_Teleport", "Immunity Timer when player teleports within the same region, in seconds", 10)]
		public static int TIMER_PVP_TELEPORT;

		/// <summary>
		/// Time after a relic lost in nature is returning to his ReturnRelicPad pad
		/// </summary>
		[ServerProperty("pvp", "Relic_Return_Time", "A lost relic will automatically returns to its defined point, in seconds", 20 * 60)]
		public static int RELIC_RETURN_TIME;

		/// <summary>
		/// Allow all realms access to DF
		/// </summary>
		[ServerProperty("pvp", "allow_all_realms_df", "Should we allow all realms access to DF", false)]
		public static bool ALLOW_ALL_REALMS_DF;

		/// <summary>
		/// Open Darkness Falls to every realm until the first qualifying frontier keep is taken.
		/// The flag is persisted and automatically disabled by the DF keep-capture handler.
		/// </summary>
		[ServerProperty("pvp", "open_all_realms_df_until_first_keep", "Open Darkness Falls to all realms until the first qualifying frontier keep is taken, then automatically disable this mode", true)]
		public static bool OPEN_ALL_REALMS_DF_UNTIL_FIRST_KEEP;

		/// <summary>
		/// Allow Bounty Points to be gained in Battlegrounds
		/// </summary>
		[ServerProperty("pvp", "allow_bps_in_bgs", "Allow bounty points to be gained in battlegrounds", false)]
		public static bool ALLOW_BPS_IN_BGS;

		/// <summary>
		/// This if the server battleground zones are open to players
		/// </summary>
		[ServerProperty("pvp", "bg_zones_open", "Can the players teleport to battleground", true)]
		public static bool BG_ZONES_OPENED;

		/// <summary>
		/// Message to display to player if BG zones are closed
		/// </summary>
		[ServerProperty("pvp", "bg_zones_closed_message", "Message to display to player if BG zones are closed", "The battlegrounds are not open on this server.")]
		public static string BG_ZONES_CLOSED_MESSAGE;

		/// <summary>
		/// How many players are required on the relic pad to trigger the pillar?
		/// </summary>
		[ServerProperty("pvp", "relic_players_required_on_pad", "How many players are required on the relic pad to trigger the pillar?", 16)]
		public static int RELIC_PLAYERS_REQUIRED_ON_PAD;

		/// <summary>
		/// Ignore too long outcoming packet or not
		/// </summary>
		[ServerProperty("pvp", "enable_minotaur_relics", "Shall we enable Minotaur Relics ?", false)]
		public static bool ENABLE_MINOTAUR_RELICS;

		/// <summary>
		/// Enable WarMap manager
		/// </summary>
		[ServerProperty("pvp", "enable_warmapmgr", "Shall we enable the WarMap manager ?", false)]
		public static bool ENABLE_WARMAPMGR;

		#region Unlock Teleport
        /// <summary>
        /// Enable Charge Ability to use a Target (Object)
        /// </summary>
        [ServerProperty("pvp", "enable_charge_target", "Enable Charge Ability needs a Target", false)]
        public static bool ENABLE_CHARGE_TARGET;
        #endregion
		
		/// <summary>
		/// Toggle con loss on PvP server type
		/// </summary>
		[ServerProperty("pvp", "pvp_death_con_loss", "Loose con on pvp death on PvP servertype", true)]
		public static bool PVP_DEATH_CON_LOSS;

		/// <summary>
		/// Whether releasing in a battleground should teleport the player to the portal keep
		/// </summary>
		[ServerProperty("pvp", "bg_release_to_portal_keep", "Whether releasing in a battleground should teleport the player to the portal keep", false)]
		public static bool BG_RELEASE_TO_PORTAL_KEEP;

		[ServerProperty("pvp", "enable_1v1_fight_tracking", "Enable tracking of 1v1 PvP fight metrics to database", true)]
		public static bool ENABLE_1V1_FIGHT_TRACKING;

		[ServerProperty("pvp", "enable_elo_rating_system", "Enable ELO rating calculation for 1v1 PvP fights", true)]
		public static bool ENABLE_ELO_RATING_SYSTEM;

		[ServerProperty("pvp", "enable_group_fight_tracking", "Enable tracking of group PvP fight metrics to database", true)]
		public static bool ENABLE_GROUP_FIGHT_TRACKING;

		[ServerProperty("pvp", "enable_rvr_level_gap_damage_normalization", "Enable damage-only level-gap normalization between opposing player-owned combatants in RvR", true)]
		public static bool ENABLE_RVR_LEVEL_GAP_DAMAGE_NORMALIZATION;

		[ServerProperty("pvp", "rvr_level_gap_minimum_level", "Lowest player level eligible for RvR level-gap damage normalization", 36)]
		public static int RVR_LEVEL_GAP_MINIMUM_LEVEL;

		[ServerProperty("pvp", "rvr_level_gap_maximum_level", "Highest player level eligible for RvR level-gap damage normalization", 50)]
		public static int RVR_LEVEL_GAP_MAXIMUM_LEVEL;

		[ServerProperty("pvp", "rvr_level_gap_physical_outgoing_max", "Maximum physical damage multiplier for the lower-level combatant at the full configured level gap", 1.98)]
		public static double RVR_LEVEL_GAP_PHYSICAL_OUTGOING_MAX;

		[ServerProperty("pvp", "rvr_level_gap_physical_incoming_min", "Minimum physical damage multiplier dealt by the higher-level combatant at the full configured level gap", 0.43)]
		public static double RVR_LEVEL_GAP_PHYSICAL_INCOMING_MIN;

		[ServerProperty("pvp", "rvr_level_gap_magic_outgoing_max", "Maximum magic damage multiplier for the lower-level combatant at the full configured level gap", 1.98)]
		public static double RVR_LEVEL_GAP_MAGIC_OUTGOING_MAX;

		[ServerProperty("pvp", "rvr_level_gap_magic_incoming_min", "Minimum magic damage multiplier dealt by the higher-level combatant at the full configured level gap", 0.43)]
		public static double RVR_LEVEL_GAP_MAGIC_INCOMING_MIN;

		[ServerProperty("pvp", "rvr_level_gap_unscaled_levels", "Level gap that remains completely unscaled before the RvR normalization curve starts", 1)]
		public static int RVR_LEVEL_GAP_UNSCALED_LEVELS;

		[ServerProperty("pvp", "rvr_level_gap_curve_exponent", "Exponent applied to normalized RvR level gap; lower values strengthen middle gaps", 0.75)]
		public static double RVR_LEVEL_GAP_CURVE_EXPONENT;

		#endregion

		#region Daily / Weekly / Monthly / Beetle Quest
		/// <summary>
		/// The value of Daily Quest realmpoints reward
		/// </summary>
		[ServerProperty("quest", "daily_rvr_reward", "Daily Quest realmpoints reward", 0)]
		public static int DAILY_RVR_REWARD;
		
		/// <summary>
		/// The value of Weekly Quest realmpoints reward
		/// </summary>
		[ServerProperty("quest", "weekly_rvr_reward", "Weekly Quest realmpoints reward", 0)]
		public static int WEEKLY_RVR_REWARD;
		
		/// <summary>
		/// The value of Monthly Quest realmpoints reward
		/// </summary>
		[ServerProperty("quest", "monthly_rvr_reward", "Monthly Quest realmpoints reward", 0)]
		public static int MONTHLY_RVR_REWARD;
		
		/// <summary>
		/// The value of Hardcore RvR Quest realmpoints reward
		/// </summary>
		[ServerProperty("quest", "hardcore_rvr_reward", "Hardcore Quest realmpoints reward", 0)]
		public static int HARDCORE_RVR_REWARD;
		
		/// <summary>
		/// The value of Beetle RvR Quest realmpoints reward
		/// </summary>
		[ServerProperty("quest", "beetle_rvr_reward", "Beetle Quest realmpoints reward", 0)]
		public static int BEETLE_RVR_REWARD;
		#endregion

		#region KEEPS
		/// <summary>
		/// The number of players needed for claiming
		/// </summary>
		[ServerProperty("keeps", "claim_num", "Players Needed For Claim - Edit this to change the amount of players required to claim a keep, towers are half this amount", 8)]
		public static int CLAIM_NUM;

		/// <summary>
		/// Use Keep Balancing
		/// </summary>
		[ServerProperty("keeps", "use_keep_balancing", "Set to true if you want keeps to be higher level in NF the less you have, and lower level the more you have", false)]
		public static bool USE_KEEP_BALANCING;

		/// <summary>
		/// Use Live Keep Bonuses
		/// </summary>
		[ServerProperty("keeps", "use_live_keep_bonuses", "Set to true if you want to use the live keeps bonuses, for example 3% extra xp", false)]
		public static bool USE_LIVE_KEEP_BONUSES;

		/// <summary>
		/// Load Hookpoints
		/// </summary>
		[ServerProperty("keeps", "load_hookpoints", "Load keep hookpoints", true)]
		public static bool LOAD_HOOKPOINTS;

		/// <summary>
		/// Cooldown in seconds between keep hookpoint purchases per player.
		/// </summary>
		[ServerProperty("keeps", "hookpoint_buy_cooldown_seconds", "Cooldown in seconds between keep hookpoint purchases per player. Set to 0 to disable.", 120)]
		public static int HOOKPOINT_BUY_COOLDOWN_SECONDS;

		/// <summary>
		/// Load Keeps
		/// </summary>
		[ServerProperty("keeps", "load_keeps", "Load keeps", true)]
		public static bool LOAD_KEEPS = true;

		[ServerProperty("pathfinding", "enable_keep_wall_pathfinding", "Use baked breached keep geometry and block intact keep-wall breach polygons at runtime", false)]
		public static bool ENABLE_KEEP_WALL_PATHFINDING;

		/// <summary>
		/// The level keeps start at when not claimed - please note only levels 4 and 5 are supported correctly at this time
		/// </summary>
		[ServerProperty("keeps", "starting_keep_level", "The level an unclaimed keep starts at.", 4)]
		public static int STARTING_KEEP_LEVEL;

		/// <summary>
		/// The level keeps start at when claimed - please note only levels 4 and 5 are supported correctly at this time
		/// </summary>
		[ServerProperty("keeps", "starting_keep_claim_level", "The level a claimed keep starts at.", 1)]
		public static int STARTING_KEEP_CLAIM_LEVEL;

		/// <summary>
		/// The maximum keep level - please note only levels 4 and 5 are supported correctly at this time
		/// </summary>
		[ServerProperty("keeps", "max_keep_level", "The maximum keep level.", 5)]
		public static int MAX_KEEP_LEVEL;

		/// <summary>
		/// Enable the keep upgrade timer to slowly raise keep levels
		/// </summary>
		[ServerProperty("keeps", "enable_keep_upgrade_timer", "Enable the keep upgrade timer to slowly raise keep levels?", false)]
		public static bool ENABLE_KEEP_UPGRADE_TIMER;

		/// <summary>
		/// Duration in minutes that a keep remains in combat after being attacked
		/// </summary>
		[ServerProperty("keeps", "keep_combat_timeout_minutes", "Duration in minutes that a keep remains in combat after being attacked (prevents claiming, releasing, and repair)", 15)]
		public static int KEEP_COMBAT_TIMEOUT_MINUTES;

		/// <summary>
		/// Percent of a keep object max health that must be damaged within the rolling window before keep combat refreshes
		/// </summary>
		[ServerProperty("keeps", "keep_combat_damage_threshold_percent", "Percent of a keep object max health that must be damaged within the rolling window before keep combat refreshes. Set to 0 for legacy per-hit refresh behavior.", 2)]
		public static int KEEP_COMBAT_DAMAGE_THRESHOLD_PERCENT;

		/// <summary>
		/// Rolling window in minutes used to accumulate keep object damage before refreshing keep combat
		/// </summary>
		[ServerProperty("keeps", "keep_combat_damage_window_minutes", "Rolling window in minutes used to accumulate keep object damage before refreshing keep combat. Set to 0 for legacy per-hit refresh behavior.", 2)]
		public static int KEEP_COMBAT_DAMAGE_WINDOW_MINUTES;

		/// <summary>
		/// Define toughness for keep and tower walls: 100 is 100% player's damages inflicted.
		/// </summary>
		[ServerProperty("keeps", "set_structures_toughness", "This value is % of total damages inflicted to walls. (100=full damages)", 100)]
		public static int SET_STRUCTURES_TOUGHNESS;

		/// <summary>
		/// Define toughness for keep doors: 100 is 100% player's damages inflicted.
		/// </summary>
		[ServerProperty("keeps", "set_keep_door_toughness", "This value is % of total damages inflicted to level 1 door. (100=full damages)", 100)]
		public static int SET_KEEP_DOOR_TOUGHNESS;

		/// <summary>
		/// Define toughness for tower doors: 100 is 100% player's damages inflicted.
		/// </summary>
		[ServerProperty("keeps", "set_tower_door_toughness", "This value is % of total damages inflicted to level 1 door. (100=full damages)", 100)]
		public static int SET_TOWER_DOOR_TOUGHNESS;

		/// <summary>
		/// Define toughness for relic keep doors: 100 is 100% player's damages inflicted. Lower values = tougher doors.
		/// </summary>
		[ServerProperty("keeps", "set_relic_door_toughness", "This value is % of total damages inflicted to relic doors. (50=half damages, very tough)", 50)]
		public static int SET_RELIC_DOOR_TOUGHNESS;

		/// <summary>
		/// Define absorption for keep doors and components.
		/// </summary>
		[ServerProperty("keeps", "keep_door_absorption", "Absorption value for keep doors (0.5 = 50%)", 0.95)]
		public static double KEEP_DOOR_ABSORPTION;
        
        [ServerProperty("keeps", "keep_wall_absorption", "Absorption value for keep walls and components (0.5 = 50%)", 0.99)]
        public static double KEEP_WALL_ABSORPTION;

		/// <summary>
		/// Define resist for keep doors.
		/// </summary>
		[ServerProperty("keeps", "keep_door_resist", "Resist value for keep doors", 80)]
		public static int KEEP_DOOR_RESIST;

		/// <summary>
		/// Define resist for keep walls and components.
		/// </summary>
		[ServerProperty("keeps", "keep_wall_resist", "Resist value for keep walls", 95)]
		public static int KEEP_WALL_RESIST;

		/// <summary>
		/// Allow player pets to attack keep walls
		/// </summary>
		[ServerProperty("keeps", "structures_allowpetattack", "Allow player pets to attack keep and tower walls?", true)]
		public static bool STRUCTURES_ALLOWPETATTACK;

		/// <summary>
		/// Allow player pets to attack keep and tower doors
		/// </summary>
		[ServerProperty("keeps", "doors_allowpetattack", "Allow player pets to attack keep and tower doors?", true)]
		public static bool DOORS_ALLOWPETATTACK;

		/// <summary>
		/// Multiplier used in determining RP reward for claiming towers.
		/// </summary>
		[ServerProperty("keeps", "tower_rp_claim_multiplier", "Integer multiplier used in determining RP reward for claiming towers.", 100)]
		public static int TOWER_RP_CLAIM_MULTIPLIER;

		/// <summary>
		/// Multiplier used in determining RP reward for keeps.
		/// </summary>
		[ServerProperty("keeps", "keep_rp_claim_multiplier", "Integer multiplier used in determining RP reward for claiming keeps.", 1000)]
		public static int KEEP_RP_CLAIM_MULTIPLIER;

		/// <summary>
		/// Turn on logging of keep captures
		/// </summary>
		[ServerProperty("keeps", "log_keep_captures", "Turn on logging of keep captures?", false)]
		public static bool LOG_KEEP_CAPTURES;

		/// <summary>
		/// Base RP value of a keep
		/// </summary>
		[ServerProperty("keeps", "keep_rp_base", "Base RP value of a keep", 0)] // Previously 4500.
		public static int KEEP_RP_BASE;

		[ServerProperty("keeps", "keep_min_rp_value", "Minimum RP value of a keep or tower when captured", 100)]
		public static int KEEP_MIN_RP_VALUE;

		/// <summary>
		/// Base RP value of a tower
		/// </summary>
		[ServerProperty("keeps", "tower_rp_base", "Base RP value of a tower", 0)] // Previously 500.
		public static int TOWER_RP_BASE;

		/// <summary>
		/// The number of seconds from last kill the this lord is worth no RP
		/// </summary>
		[ServerProperty("keeps", "lord_rp_worth_seconds", "The number of seconds from last kill the this lord is worth no RP.", 300)]
		public static int LORD_RP_WORTH_SECONDS;

		/// <summary>
		/// Multiplier used to add or subtract RP worth based on keep level difference from 50.
		/// </summary>
		[ServerProperty("keeps", "keep_rp_multiplier", "Integer multiplier used to increase/decrease RP worth based on keep level difference from 50.", 0)] // Previously 50.
		public static int KEEP_RP_MULTIPLIER;
		
		/// <summary>
		/// Multiplier used to add XP worth after killing Lord.
		/// </summary>
		[ServerProperty("keeps", "keep_xp_worth_multiplier", "Integer multiplier used to increase XP worth based on killing the lord.", 1)]
		public static int KEEP_XP_WORTH_MULTIPLIER;

		/// <summary>
		/// Multiplier used to add or subtract RP worth based on tower level difference from 50.
		/// </summary>
		[ServerProperty("keeps", "tower_rp_multiplier", "Integer multiplier used to increase/decrease RP worth based on tower level difference from 50.", 0)] // Previously 50.
		public static int TOWER_RP_MULTIPLIER;

		/// <summary>
		/// Multiplier used to add or subtract RP worth based on upgrade level > 1
		/// </summary>
		[ServerProperty("keeps", "upgrade_multiplier", "Integer multiplier used to increase/decrease RP worth based on upgrade level (0..10)", 100)]
		public static int UPGRADE_MULTIPLIER;

		/// <summary>
		/// Multiplier used to determine keep level changes when balancing.  For each keep above or below normal multiply by this.
		/// </summary>
		[ServerProperty("keeps", "keep_balance_multiplier", "Multiplier used to determine keep level changes when balancing.  For each keep above or below normal multiply by this.", 1.0)]
		public static double KEEP_BALANCE_MULTIPLIER;

		/// <summary>
		/// Multiplier used to determine keep level changes when balancing.  For each keep above or below normal multiply by this.
		/// </summary>
		[ServerProperty("keeps", "tower_balance_multiplier", "Multiplier used to determine tower level changes when balancing.  For each keep above or below normal multiply by this.", 0.15)]
		public static double TOWER_BALANCE_MULTIPLIER;

		/// <summary>
		/// Balance Towers and Keeps separately
		/// </summary>
		[ServerProperty("keeps", "balance_towers_separate", "Balance Towers and Keeps separately?", true)]
		public static bool BALANCE_TOWERS_SEPARATE;

		/// <summary>
		/// Multiplier used to determine keep guard levels.  This is applied to the bonus level (usually 4) and added after balance adjustments.
		/// </summary>
		[ServerProperty("keeps", "keep_guard_level_multiplier", "Multiplier used to determine keep guard levels.  This is applied to the bonus level (usually 4) and added after balance adjustments.", 1.6)]
		public static double KEEP_GUARD_LEVEL_MULTIPLIER;

		/// <summary>
		/// Modifier used to adjust damage for pets on keep components
		/// </summary>
		[ServerProperty("keeps", "pet_damage_multiplier", "Modifier used to adjust damage for pets classes.", 1.0)]
		public static double PET_DAMAGE_MULTIPLIER;

		/// <summary>
		/// Modifier used to adjust damage for pet spam classes (currently animist and theurgist) on keep components
		/// </summary>
		[ServerProperty("keeps", "pet_spam_damage_multiplier", "Modifier used to adjust damage for pet spam classes (currently animist and theurgist).", 1.0)]
		public static double PET_SPAM_DAMAGE_MULTIPLIER;

		/// <summary>
		/// Multiplier used to determine keep guard levels.  This is applied to the bonus level (usually 4) and added after balance adjustments.
		/// </summary>
		[ServerProperty("keeps", "tower_guard_level_multiplier", "Multiplier used to determine tower guard levels.  This is applied to the bonus level (usually 4) and added after balance adjustments.", 1.0)]
		public static double TOWER_GUARD_LEVEL_MULTIPLIER;

		/// <summary>
		/// Keeps to load. 0 for Old Keeps, 1 for new keeps, 2 for both.
		/// </summary>
		[ServerProperty("keeps", "use_new_keeps", "Appearance Keeps Components to load. 0 for Old Appearance Keeps Components, 1 for New Appearance Keeps Components. 2 is no longer used but load 0 for compatibility.", 0)]
		public static int USE_NEW_KEEPS;

		/// <summary>
		/// Should guards loaded from db be equipped by Keepsystem? (false=load equipment from db)
		/// </summary>
		[ServerProperty("keeps", "autoequip_guards_loaded_from_db", "Should guards loaded from db be equipped by Keepsystem? (false=load equipment from db)", true)]
		public static bool AUTOEQUIP_GUARDS_LOADED_FROM_DB;

		/// <summary>
		/// Should guards loaded from db be modeled by Keepsystem? (false=load from db)
		/// </summary>
		[ServerProperty("keeps", "automodel_guards_loaded_from_db", "Should guards loaded from db be modeled by Keepsystem? (false=load from db)", true)]
		public static bool AUTOMODEL_GUARDS_LOADED_FROM_DB;

		/// <summary>
		/// Are unclaimed keeps considered the enemy in PvP mode?
		/// </summary>
		[ServerProperty("keeps", "pvp_unclaimed_keeps_enemy", "Are unclaimed keeps considered the enemy in PvP mode?", false)]
		public static bool PVP_UNCLAIMED_KEEPS_ENEMY;

		/// <summary>
		/// Grace period in minutes to allow relog near enemy structure after link death
		/// </summary>
		[ServerProperty("keeps", "NearKeepRelogGracePeriod", "The grace period in minutes, to allow to relog near an enemy structure.", 3)]
		public static int NEAR_KEEP_RELOG_GRACE_PERIOD;

		/// <summary>
		/// Should players that exceed BG level cap be moved out of BG when logging in?
		/// </summary>
		[ServerProperty("keeps", "teleport_login_bg_level_exceeded", "Should players that exceed BG level cap be moved out of BG when logging in?", true)]
		public static bool TELEPORT_LOGIN_BG_LEVEL_EXCEEDED;

		/// <summary>
		/// Do you allowed player to climb towers?
		/// </summary>
		[ServerProperty("keeps", "allow_tower_climb", "Do you allowed player to climb towers? Set True for yes, False for not.", false)]
		public static bool ALLOW_TOWER_CLIMB;

		/// <summary>
		/// Keep guard heal when a target is below what percentage of their health?
		/// </summary>
		[ServerProperty("keeps", "keep_heal_threshold", "Keep guards heal targets whose health falls below this value.", 60)]
		public static int KEEP_HEAL_THRESHOLD;
		
		/// <summary>
		/// Base Value to use when auto-setting STR stat.
		/// </summary>
		[ServerProperty("keeps", "guard_autoset_str_base", "Base Value to use when auto-setting STR stat. ", (short)20)]
		public static short GUARD_AUTOSET_STR_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting STR stat.
		/// </summary>
		[ServerProperty("keeps", "guard_autoset_str_multiplier", "Multiplier to use when auto-setting STR stat.  Multiplied by 10 when used.", 0.7)]
		public static double GUARD_AUTOSET_STR_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting CON stat.
		/// </summary>
		[ServerProperty("keeps", "guard_autoset_con_base", "Base Value to use when auto-setting CON stat. ", (short)30)]
		public static short GUARD_AUTOSET_CON_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting CON stat.
		/// </summary>
		[ServerProperty("keeps", "guard_autoset_con_multiplier", "Multiplier to use when auto-setting CON stat. ", 0.0)]
		public static double GUARD_AUTOSET_CON_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting QUI stat.
		/// </summary>
		[ServerProperty("keeps", "guard_autoset_qui_base", "Base Value to use when auto-setting qui stat. ", (short)40)]
		public static short GUARD_AUTOSET_QUI_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting QUI stat.
		/// </summary>
		[ServerProperty("keeps", "guard_autoset_qui_multiplier", "Multiplier to use when auto-setting QUI stat. ", 0.0)]
		public static double GUARD_AUTOSET_QUI_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting DEX stat.
		/// </summary>
		[ServerProperty("keeps", "guard_autoset_dex_base", "Base Value to use when auto-setting DEX stat. ", (short)1)]
		public static short GUARD_AUTOSET_DEX_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting DEX stat.
		/// </summary>
		[ServerProperty("keeps", "guard_autoset_dex_multiplier", "Multiplier to use when auto-setting DEX stat. ", 1.0)]
		public static double GUARD_AUTOSET_DEX_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting INT stat.
		/// </summary>
		[ServerProperty("keeps", "guard_autoset_int_base", "Base Value to use when auto-setting INT stat. ", (short)30)]
		public static short GUARD_AUTOSET_INT_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting INT stat.
		/// </summary>
		[ServerProperty("keeps", "guard_autoset_int_multiplier", "Multiplier to use when auto-setting INT stat. ", 1.0)]
		public static double GUARD_AUTOSET_INT_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting STR stat.
		/// </summary>
		[ServerProperty("keeps", "lord_autoset_str_base", "Base Value to use when auto-setting STR stat. ", (short)20)]
		public static short LORD_AUTOSET_STR_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting STR stat.
		/// </summary>
		[ServerProperty("keeps", "lord_autoset_str_multiplier", "Multiplier to use when auto-setting STR stat.  Multiplied by 10 when used.", 0.8)]
		public static double LORD_AUTOSET_STR_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting CON stat.
		/// </summary>
		[ServerProperty("keeps", "lord_autoset_con_base", "Base Value to use when auto-setting CON stat. ", (short)30)]
		public static short LORD_AUTOSET_CON_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting CON stat.
		/// </summary>
		[ServerProperty("keeps", "lord_autoset_con_multiplier", "Multiplier to use when auto-setting CON stat. ", 0)]
		public static double LORD_AUTOSET_CON_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting QUI stat.
		/// </summary>
		[ServerProperty("keeps", "lord_autoset_qui_base", "Base Value to use when auto-setting qui stat. ", (short)60)]
		public static short LORD_AUTOSET_QUI_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting QUI stat.
		/// </summary>
		[ServerProperty("keeps", "lord_autoset_qui_multiplier", "Multiplier to use when auto-setting QUI stat. ", 0)]
		public static double LORD_AUTOSET_QUI_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting DEX stat.
		/// </summary>
		[ServerProperty("keeps", "lord_autoset_dex_base", "Base Value to use when auto-setting DEX stat. ", (short)2)]
		public static short LORD_AUTOSET_DEX_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting DEX stat.
		/// </summary>
		[ServerProperty("keeps", "lord_autoset_dex_multiplier", "Multiplier to use when auto-setting DEX stat. ", 2.0)]
		public static double LORD_AUTOSET_DEX_MULTIPLIER;

		/// <summary>
		/// Base Value to use when auto-setting INT stat.
		/// </summary>
		[ServerProperty("keeps", "lord_autoset_int_base", "Base Value to use when auto-setting INT stat. ", (short)30)]
		public static short LORD_AUTOSET_INT_BASE;

		/// <summary>
		/// Multiplier to use when auto-setting INT stat.
		/// </summary>
		[ServerProperty("keeps", "lord_autoset_int_multiplier", "Multiplier to use when auto-setting INT stat. ", 1.0)]
		public static double LORD_AUTOSET_INT_MULTIPLIER;

		/// <summary>
		/// Respawn time for keep guards in minutes.
		/// </summary>
		[ServerProperty("keeps", "guard_respawn", "Respawn time for keep guards in minutes.", 15)]
		public static int GUARD_RESPAWN;

		/// <summary>
		/// Respawn variance for keep guards in minutes.
		/// </summary>
		[ServerProperty("keeps", "guard_respawn_variance", "Respawn variance for keep guards in minutes.", 10)]
		public static int GUARD_RESPAWN_VARIANCE;
		
		/// <summary>
		/// Doors base health value.
		/// </summary>
		[ServerProperty("keeps", "keep_doors_base_health", "Keep doors base health. Will be multiplied by the keep's base level.", 200)]
		public static int KEEP_DOORS_BASE_HEALTH;

		/// <summary>
		/// Doors health upgrade modifier.
		/// </summary>
		[ServerProperty("keeps", "keep_doors_health_upgrade_modifier", "The modifier used to calculate the extra amount of door health per upgrade.", 1.0)]
		public static double KEEP_DOORS_HEALTH_UPGRADE_MODIFIER;

		/// <summary>
		/// Components base health value.
		/// </summary>
		[ServerProperty("keeps", "keep_components_base_health", "Keep components base health. Will be multiplied by the keep's base level.", 200)]
		public static int KEEP_COMPONENTS_BASE_HEALTH;

		/// <summary>
		/// Components health upgrade modifier.
		/// </summary>
		[ServerProperty("keeps", "keep_components_health_upgrade_modifier", "The modifier used to calculate the extra amount of component health per upgrade.", 1.0)]
		public static double KEEP_COMPONENTS_HEALTH_UPGRADE_MODIFIER;

		/// <summary>
		/// Relic gates health value.
		/// </summary>
		[ServerProperty("keeps", "relic_doors_health", "Relic gates health value", 180000)]
		public static int RELIC_DOORS_HEALTH;

		#endregion

		#region SUPPLY SYSTEM
		/// <summary>
		/// Scouting post capture time (seconds)
		/// </summary>
		[ServerProperty("supply", "scouting_post_capture_time", "Scouting post capture time (seconds)", 30)]
		public static int SCOUTING_POST_CAPTURE_TIME;

		/// <summary>
		/// Scouting post detection range (units)
		/// </summary>
		[ServerProperty("supply", "scouting_post_detection_range", "Scouting post detection range (units)", 20000)]
		public static int SCOUTING_POST_DETECTION_RANGE;

		/// <summary>
		/// Frontier participation points for capturing a supply camp
		/// </summary>
		[ServerProperty("supply", "supply_camp_capture_participation", "Frontier participation points for capturing a supply camp", 15)]
		public static int SUPPLY_CAMP_CAPTURE_PARTICIPATION;

		/// <summary>
		/// Frontier participation points for capturing a scouting post
		/// </summary>
		[ServerProperty("supply", "scouting_post_capture_participation", "Frontier participation points for capturing a scouting post", 5)]
		public static int SCOUTING_POST_CAPTURE_PARTICIPATION;

		/// <summary>
		/// Scouting post decay time - time until post becomes neutral without refresh (minutes)
		/// </summary>
		[ServerProperty("supply", "scouting_post_decay_time", "Scouting post decay time - time until neutral without refresh (minutes)", 15)]
		public static int SCOUTING_POST_DECAY_TIME;

		/// <summary>
		/// Ballista base damage
		/// </summary>
		[ServerProperty("siege", "siege_damage_ballista", "Ballista base damage", 150)]
		public static int SIEGE_DAMAGE_BALLISTA;

		[ServerProperty("siege", "siege_damage_ballista_door", "Ballista door and wall component damage before modifiers and 0-25 random bonus", 25)]
		public static int SIEGE_DAMAGE_BALLISTA_DOOR;

		/// <summary>
		/// Palintone base damage
		/// </summary>
		[ServerProperty("siege", "siege_damage_palintone", "Palintone base damage", 150)]
		public static int SIEGE_DAMAGE_PALINTONE;

		[ServerProperty("siege", "siege_damage_palintone_door", "Palintone door and wall component damage before modifiers and 0-25 random bonus", 25)]
		public static int SIEGE_DAMAGE_PALINTONE_DOOR;

		/// <summary>
		/// Catapult base damage
		/// </summary>
		[ServerProperty("siege", "siege_damage_catapult", "Catapult base damage", 150)]
		public static int SIEGE_DAMAGE_CATAPULT;

		/// <summary>
		/// Trebuchet base damage
		/// </summary>
		[ServerProperty("siege", "siege_damage_trebuchet", "Trebuchet base damage", 175)]
		public static int SIEGE_DAMAGE_TREBUCHET;


		/// <summary>
		/// Ram mini (level 0) base damage
		/// </summary>
		[ServerProperty("siege", "siege_damage_ram_mini", "Mini ram base damage", 75)]
		public static int SIEGE_DAMAGE_RAM_MINI;

		/// <summary>
		/// Ram light (level 1) base damage
		/// </summary>
		[ServerProperty("siege", "siege_damage_ram_light", "Light ram base damage", 150)]
		public static int SIEGE_DAMAGE_RAM_LIGHT;

		/// <summary>
		/// Ram medium (level 2) base damage
		/// </summary>
		[ServerProperty("siege", "siege_damage_ram_medium", "Medium ram base damage", 250)]
		public static int SIEGE_DAMAGE_RAM_MEDIUM;

		/// <summary>
		/// Ram heavy (level 3) base damage
		/// </summary>
		[ServerProperty("siege", "siege_damage_ram_heavy", "Heavy ram base damage", 320)]
		public static int SIEGE_DAMAGE_RAM_HEAVY;

		/// <summary>
		/// Ballista max health
		/// </summary>
		[ServerProperty("siege", "siege_health_ballista", "Ballista max health", 10000)]
		public static int SIEGE_HEALTH_BALLISTA;

		/// <summary>
		/// Palintone max health
		/// </summary>
		[ServerProperty("siege", "siege_health_palintone", "Palintone max health", 10000)]
		public static int SIEGE_HEALTH_PALINTONE;

		/// <summary>
		/// Catapult max health
		/// </summary>
		[ServerProperty("siege", "siege_health_catapult", "Catapult max health", 10000)]
		public static int SIEGE_HEALTH_CATAPULT;

		/// <summary>
		/// Trebuchet max health
		/// </summary>
		[ServerProperty("siege", "siege_health_trebuchet", "Trebuchet max health", 10000)]
		public static int SIEGE_HEALTH_TREBUCHET;

		/// <summary>
		/// Ram mini (level 0) max health
		/// </summary>
		[ServerProperty("siege", "siege_health_ram_mini", "Mini ram max health", 10000)]
		public static int SIEGE_HEALTH_RAM_MINI;

		/// <summary>
		/// Ram light (level 1) max health
		/// </summary>
		[ServerProperty("siege", "siege_health_ram_light", "Light ram max health", 10000)]
		public static int SIEGE_HEALTH_RAM_LIGHT;

		/// <summary>
		/// Ram medium (level 2) max health
		/// </summary>
		[ServerProperty("siege", "siege_health_ram_medium", "Medium ram max health", 10000)]
		public static int SIEGE_HEALTH_RAM_MEDIUM;

		/// <summary>
		/// Ram heavy (level 3) max health
		/// </summary>
		[ServerProperty("siege", "siege_health_ram_heavy", "Heavy ram max health", 10000)]
		public static int SIEGE_HEALTH_RAM_HEAVY;

		/// <summary>
		/// Oil cauldron max health
		/// </summary>
		[ServerProperty("siege", "siege_health_cauldron", "Oil cauldron max health", 10000)]
		public static int SIEGE_HEALTH_CAULDRON;

		#endregion

		#region CAMP
		/// <summary>
		/// Siege merchant health per enemy player near the camp
		/// </summary>
		[ServerProperty("camp", "camp_merchant_health", "Siege merchant health granted per enemy player near the camp. The merchant's max health is this value multiplied by the number of enemy players within 2500 units", 10000)]
		public static int CAMP_MERCHANT_HEALTH;

		/// <summary>
		/// Seconds after a capture during which the camp's siege merchant cannot be attacked
		/// </summary>
		[ServerProperty("camp", "camp_capture_immunity", "Seconds after a capture during which the camp's siege merchant cannot be attacked", 900)]
		public static int CAMP_CAPTURE_IMMUNITY;

		/// <summary>
		/// Seconds before a slain camp guard respawns
		/// </summary>
		[ServerProperty("camp", "camp_guard_respawn_time", "Seconds before a slain camp guard respawns", 300)]
		public static int CAMP_GUARD_RESPAWN_TIME;

		/// <summary>
		/// Radius around a supply camp or scouting post used for siege pool kill credit, defender tick rewards, and capture participation credit
		/// </summary>
		[ServerProperty("camp", "camp_siege_radius", "Radius around a supply camp or scouting post used for siege pool kill credit, defender tick rewards, and capture participation credit", 3000)]
		public static int CAMP_SIEGE_RADIUS;

		/// <summary>
		/// Maximum frontier resources a supply camp can store
		/// </summary>
		[ServerProperty("camp", "camp_resource_cap", "Maximum supplies a supply camp can store", 100)]
		public static int CAMP_RESOURCE_CAP;

		/// <summary>
		/// Seconds between each frontier resource a held supply camp generates
		/// </summary>
		[ServerProperty("camp", "camp_resource_interval", "Seconds between each supply a held supply camp generates", 60)]
		public static int CAMP_RESOURCE_INTERVAL;

		/// <summary>
		/// Maximum frontier resources a keep can store
		/// </summary>
		[ServerProperty("camp", "keep_resource_cap", "Maximum supplies a keep can store", 250)]
		public static int KEEP_RESOURCE_CAP;

		/// <summary>
		/// Percent faster a held supply camp generates supplies for each enemy relic its realm holds
		/// </summary>
		[ServerProperty("camp", "relic_camp_resource_rate_percent", "Percent faster a held supply camp generates supplies for each enemy relic its realm holds", 25)]
		public static int RELIC_CAMP_RESOURCE_RATE_PERCENT;

		/// <summary>
		/// Percent of a keep door or wall's health added to each resource repair for each enemy relic the repairer's realm holds
		/// </summary>
		[ServerProperty("camp", "relic_repair_bonus_percent", "Percent of a keep door or wall's health added to each resource repair for each enemy relic the repairer's realm holds", 5)]
		public static int RELIC_REPAIR_BONUS_PERCENT;

		[ServerProperty("camp", "keep_resource_alert_interval", "Minutes between guild reminders while a keep's guards are waiting for resources to respawn", 15)]
		public static int KEEP_RESOURCE_ALERT_INTERVAL;

		/// <summary>
		/// Siege blueprint price at the camp siege merchant, in copper
		/// </summary>
		[ServerProperty("camp", "siege_blueprint_price", "Siege blueprint price at the camp siege merchant, in copper", 50000)]
		public static int SIEGE_BLUEPRINT_PRICE;

		/// <summary>
		/// Frontier resources needed to build a mini ram
		/// </summary>
		[ServerProperty("camp", "siege_resource_cost_mini_ram", "Supplies needed to build a mini ram", 10)]
		public static int SIEGE_RESOURCE_COST_MINI_RAM;

		/// <summary>
		/// Frontier resources needed to build a light ram
		/// </summary>
		[ServerProperty("camp", "siege_resource_cost_light_ram", "Supplies needed to build a light ram", 15)]
		public static int SIEGE_RESOURCE_COST_LIGHT_RAM;

		/// <summary>
		/// Frontier resources needed to build a medium ram
		/// </summary>
		[ServerProperty("camp", "siege_resource_cost_medium_ram", "Supplies needed to build a medium ram", 20)]
		public static int SIEGE_RESOURCE_COST_MEDIUM_RAM;

		/// <summary>
		/// Frontier resources needed to build a heavy ram
		/// </summary>
		[ServerProperty("camp", "siege_resource_cost_heavy_ram", "Supplies needed to build a heavy ram", 25)]
		public static int SIEGE_RESOURCE_COST_HEAVY_RAM;

		/// <summary>
		/// Frontier resources needed to build a catapult
		/// </summary>
		[ServerProperty("camp", "siege_resource_cost_catapult", "Supplies needed to build a catapult", 15)]
		public static int SIEGE_RESOURCE_COST_CATAPULT;

		/// <summary>
		/// Frontier resources needed to build a palintone
		/// </summary>
		[ServerProperty("camp", "siege_resource_cost_palintone", "Supplies needed to build a palintone", 20)]
		public static int SIEGE_RESOURCE_COST_PALINTONE;

		/// <summary>
		/// Frontier resources needed to build a ballista
		/// </summary>
		[ServerProperty("camp", "siege_resource_cost_ballista", "Supplies needed to build a ballista", 15)]
		public static int SIEGE_RESOURCE_COST_BALLISTA;

		/// <summary>
		/// Frontier resources needed to build a trebuchet
		/// </summary>
		[ServerProperty("camp", "siege_resource_cost_trebuchet", "Supplies needed to build a trebuchet", 30)]
		public static int SIEGE_RESOURCE_COST_TREBUCHET;

		#endregion

		#region PVE / TOA
		/// <summary>
		/// Allow currency exchange?
		/// </summary>
		[ServerProperty("pve", "currency_exchange_allow", "Allow players to exchange aurulite/blood seals/glass/scales by giving them to a merchant who takes the desired currency, i.e. you can give glass to dragon merchants to get scales?", true)]
		public static bool CURRENCY_EXCHANGE_ALLOW;

		/// <summary>
		/// Currency exchange values, i.e. you need 10 aurulite to get 1 dragon scale.
		/// </summary>
		[ServerProperty("pve", "currency_exchange_values", "Value of special currencies for currency conversion.", "atlanteanglass|1;aurulite|4;dragonscales|40;BloodSeal|1000")]
		public static string CURRENCY_EXCHANGE_VALUES;

		/// <summary>
		/// Allow currencies to be exchanged for BPs?
		/// </summary>
		[ServerProperty("pve", "bp_exchange_allow", "Allow players to exchange special currencies for BPs by giving them to BP merchants?", true)]
		public static bool BP_EXCHANGE_ALLOW;

		/// <summary>
		/// BP exchange values.  Each item grants x BPs.
		/// </summary>
		[ServerProperty("pve", "bp_exchange_values", "Value of special currencies in BPs.", "atlanteanglass|1;aurulite|4;dragonscales|40;BloodSeal|1000")]
		public static string BP_EXCHANGE_VALUES;

		/// <summary>
		/// Initial percent chance of a mob BAFing for a single attacker
		/// </summary>
		[ServerProperty("pve", "baf_initial_chance", "Percent chance for a mob to bring a friend when attacked by a single attacker.  Each multiples of 100 guarantee an add, so a cumulative chance of 250% guarantees two adds with a 50% chance of a third.", 0)]
		public static int BAF_INITIAL_CHANCE;

		/// <summary>
		/// Added percent chance of a mob BAFing for each attacker past the first
		/// </summary>
		[ServerProperty("pve", "baf_additional_chance", "Percent chance for a mob to bring a friend for each additional attacker.  Each multiples of 100 guarantee an add, so a cumulative chance of 250% guarantees two adds with a 50% chance of a third.", 50)]
		public static int BAF_ADDITIONAL_CHANCE;

		/// <summary>
		/// Health percentage below which an NPC configured to call for help schedules its call.
		/// </summary>
		[ServerProperty("pve", "baf_call_health_percent", "Health percentage below which an NPC with BAF set to Call schedules a call to nearby friends within 10 seconds. Set to 0 to disable calls for help.", 50)]
		public static int BAF_CALL_HEALTH_PERCENT;

		/// <summary>
		/// Do BAF mobs attack the player who pulled?
		/// </summary>
		[ServerProperty("pve", "baf_mobs_attack_puller", "Do mobs brought by friends only attack the character who pulled them?  If false, mobs attack random players near the puller.", false)]
		public static bool BAF_MOBS_ATTACK_PULLER;

		/// <summary>
		/// Do BAF mobs attack characters in the same BG as the pulling character?
		/// </summary>
		[ServerProperty("pve", "baf_mobs_attack_bg_members", "Do mobs brought by friends attack random nearby players in the puller's battlegroup?  If false, mobs only attack characters in the pulling player's group.", false)]
		public static bool BAF_MOBS_ATTACK_BG_MEMBERS;

		/// <summary>
		/// Is the number of mobs added by BAF based on the number of nearby players in the puller's BG?
		/// </summary>
		[ServerProperty("pve", "baf_mobs_count_bg_members", "Is the number of mobs brought by a friend based on the number of nearby players in the pulling player's battlegroup?  If false, the number of mobs brought is determined by the number of players in the pulling player's group.", false)]
		public static bool BAF_MOBS_COUNT_BG_MEMBERS;			

		/// <summary>
		/// Adjustment to missrate per number of attackers
		/// </summary>
		[ServerProperty("pve", "missrate_reduction_per_attackers", "Adjustment to missrate per number of attackers", 0)]
		public static int MISSRATE_REDUCTION_PER_ATTACKERS;

		/// <summary>
		/// Spell damage reduction multiplier based on hitchance below 55%.
		/// Default is 4.3, which will produce the minimum 1 damage at a 33% chance to hit
		/// Lower numbers reduce damage reduction
		/// </summary>
		[ServerProperty("pve", "spell_hitchance_damage_reduction_multiplier", "Spell damage reduction multiplier based on hitchance if < 55%. Lower numbers reduce damage reduction.", 4.3)]
		public static double SPELL_HITCHANCE_DAMAGE_REDUCTION_MULTIPLIER;

		/// <summary>
		/// TOA Artifact XP rate
		/// </summary>
		[ServerProperty("pve", "artifact_xp_rate", "Adjust the rate at which all artifacts gain xp.  Higher numbers mean slower XP gain. XP / this = result", 350)]
		public static int ARTIFACT_XP_RATE;

		/// <summary>
		/// TOA Scroll drop rate
		/// </summary>
		[ServerProperty("pve", "scroll_drop_rate", "Adjust the drop rate (percent chance) for scrolls.", 25)]
		public static int SCROLL_DROP_RATE;

		/// <summary>
		/// Max camp bonus
		/// </summary>
		[ServerProperty("pve", "max_camp_bonus", "Max camp bonus, 0.55 = 55%", 0.55)]
		public static double MAX_CAMP_BONUS;

		/// <summary>
		/// Max camp bonus
		/// </summary>
		[ServerProperty("pve", "max_dungeon_camp_bonus", "Max camp bonus, 0.55 = 55%", 0.66)]
		public static double MAX_DUNGEON_CAMP_BONUS;

		/// <summary>
		/// Minutes an NPC spawn must remain alive and unkilled before its camp bonus fully resets.
		/// </summary>
		[ServerProperty("pve", "camp_rest_minutes", "Minutes an NPC spawn must remain alive and unkilled before its camp bonus fully resets. Also forgives the downlevel camp XP penalty.", 30)]
		public static int CAMP_REST_MINUTES;

		/// <summary>
		/// Minimum privilege level to be able to enter Atlantis through teleporters.
		/// </summary>
		[ServerProperty("pve", "atlantis_teleport_plvl", "Set the minimum privilege level required to enter Atlantis zones.", 2)]
		public static int ATLANTIS_TELEPORT_PLVL;
		
		/// <summary>
		/// Time Before Adventure Wings Instances Destroy when Empty
		/// </summary>
		[ServerProperty("pve", "adventurewing_time_to_destroy", "Set the time before Instanced Adventure Wings (Catacombs) are destroy when empty (in minutes).", 5)]
		public static int ADVENTUREWING_TIME_TO_DESTROY;

		/// <summary>
		/// Aurulite Loot Generator Drop Base Chance
		/// </summary>
		[ServerProperty("pve", "lootgenerator_aurulite_base_chance", "Base chance for dropping Aurulite using Loot Generator.", 10)]
		public static int LOOTGENERATOR_AURULITE_BASE_CHANCE;

		/// <summary>
		/// Aurulite Loot Generator Amount Ratio
		/// </summary>
		[ServerProperty("pve", "lootgenerator_aurulite_amount_ratio", "Modify the final count of Aurulite Loot Generator drop. (TotalCount * lootgenerator_aurulite_amount_ratio)", 0.5)]
		public static double LOOTGENERATOR_AURULITE_AMOUNT_RATIO;
		
		/// <summary>
		/// Aurulite Loot Generator Named Boost Count
		/// </summary>
		[ServerProperty("pve", "lootgenerator_aurulite_named_count", "Increase count of Aurulite Loot Generator drop for Named mobs. (count * lootgenerator_aurulite_named_count)", 1.5)]
		public static double LOOTGENERATOR_AURULITE_NAMED_COUNT;
				
		/// <summary>
		/// Atlantean Glass Loot Generator Drop Base Chance
		/// </summary>
		[ServerProperty("pve", "lootgenerator_atlanteanglass_base_chance", "Base chance for dropping Atlantean Glass using Loot Generator.", 20)]
		public static int LOOTGENERATOR_ATLANTEANGLASS_BASE_CHANCE;
		
		/// <summary>
		/// Atlantean Glass Loot Generator Named Boost Count
		/// </summary>
		[ServerProperty("pve", "lootgenerator_atlanteanglass_named_count", "Increase count of Atlantean Glass Loot Generator drop for Named mobs. (count * lootgenerator_atlanteanglass_named_count)", 1.5)]
		public static double LOOTGENERATOR_ATLANTEANGLASS_NAMED_COUNT;
		
		/// <summary>
		/// Dragon Scales Loot Generator Drop Base Chance
		/// </summary>
		[ServerProperty("pve", "lootgenerator_dragonscales_base_chance", "Base chance for dropping Dragon Scales using Loot Generator.", 15)]
		public static int LOOTGENERATOR_DRAGONSCALES_BASE_CHANCE;
		
		/// <summary>
		/// Dragon Scales Loot Generator Named Boost Count
		/// </summary>
		[ServerProperty("pve", "lootgenerator_dragonscales_named_count", "Multiplier for number of scales dropped from named mobs, including named dragons.  Must be an integer.", 2)]
		public static int LOOTGENERATOR_DRAGONSCALES_NAMED_COUNT;	
		
		/// <summary>
		/// Dreaded Seals Loot Generator Starting Level
		/// </summary>
		[ServerProperty("pve", "lootgenerator_dreadedseals_starting_level", "Mob level to start dropping Dreaded Glowing Seals", 25)]
		public static int LOOTGENERATOR_DREADEDSEALS_STARTING_LEVEL;

		/// <summary>
		/// Dreaded Seals Loot Generator Drop Chance Per Level
		/// </summary>
		[ServerProperty("pve", "lootgenerator_dreadedseals_drop_chance_per_level", "Increase in Dreaded Glowing Seal drop chance per level, in hundredths of a percent.", 25)]
		public static int LOOTGENERATOR_DREADEDSEALS_DROP_CHANCE_PER_LEVEL;

		/// <summary>
		/// Dreaded Seals Loot Generator Base Chance
		/// </summary>
		[ServerProperty("pve", "lootgenerator_dreadedseals_base_chance", "Base chance to drop a Dreaded Seal, in hundredths of a percent", 25)]
		public static int LOOTGENERATOR_DREADEDSEALS_BASE_CHANCE;

		/// <summary>
		/// Dreaded Seals Loot Generator Named Boost Chance
		/// </summary>
		[ServerProperty("pve", "lootgenerator_dreadedseals_named_chance", "Increase chance of Dreaded Seals Loot Generator drop for Named mobs. (count * lootgenerator_dreadedseals_named_chance)", 1.5)]
		public static double LOOTGENERATOR_DREADEDSEALS_NAMED_CHANCE;

		/// <summary>
		/// Dreaded Seal multipliers by level
		/// </summary>
		[ServerProperty("pve", "dreadedseals_level_multiplier", "Level based multipliers for RPs and BPs awarded when turning in dreaded seals.", "21|2;26|3;31|5;36|30;41|70;46|150;50|300")]
		public static string DREADEDSEALS_LEVEL_MULTIPLIER;

		/// <summary>
		/// Dreaded Seal RP values before level multiplier and BP rate
		/// </summary>
		[ServerProperty("pve", "dreadedseals_bp_values", "BP values of dreaded seal types before level multiplier and BP rate is applied.", "glowing_dreaded_seal|3.334;sanguine_dreaded_seal|3.334;lambent_dreaded_seal|33.334;lambent_dreaded_seal2|33.334;fulgent_dreaded_seal|166.667;effulgent_dreaded_seal|833.334")]
		public static string DREADEDSEALS_BP_VALUES;

		/// <summary>
		/// Dreaded Seal BP values before level multiplier and RP rate
		/// </summary>
		[ServerProperty("pve", "dreadedseals_rp_values", "RP values of dreaded seal types before level multiplier and RP rate is applied.", "glowing_dreaded_seal|10;sanguine_dreaded_seal|10;lambent_dreaded_seal|100;lambent_dreaded_seal2|100;fulgent_dreaded_seal|500;effulgent_dreaded_seal|2500")]
		public static string DREADEDSEALS_RP_VALUES;

		/// <summary>
		/// PvE Experience Loss Start Level
		/// </summary>
		[ServerProperty("pve", "pve_exp_loss_level", "Which level should players killed in PvE start losing experience?", (byte)6)]
		public static byte PVE_EXP_LOSS_LEVEL;

		/// <summary>
		/// PvE Conn Loss Start Level
		/// </summary>
		[ServerProperty("pve", "pve_con_loss_level", "Which level should players killed in PvE start losing constitution?", (byte)6)]
		public static byte PVE_CON_LOSS_LEVEL;

		#endregion

		#region HOUSING
		/// <summary>
		/// Maximum number of houses supported on this server.  Limits the size of the housing array used for updates
		/// </summary>
		[ServerProperty("housing", "max_num_houses", "Max number of houses supported on this server.", 5000)]
		public static int MAX_NUM_HOUSES;

		/// <summary>
		/// The starting NPCTemplate ID to use for housing NPC's
		/// </summary>
		[ServerProperty("housing", "housing_starting_npctemplate_id", "The starting NPCTemplate ID to use for housing NPC's", 500)]
		public static int HOUSING_STARTING_NPCTEMPLATE_ID;

		/// <summary>
		/// Sets the max allowed items inside a house.
		/// </summary>
		[ServerProperty("housing", "max_indoor_house_items", "Max number of items allowed inside a players house.", 40)]
		public static int MAX_INDOOR_HOUSE_ITEMS;

		/// <summary>
		/// Max outdoor items.  If Outdoor is increased past 30 they vanish. It seems to be hardcoded in client
		/// </summary>
		[ServerProperty("housing", "max_outdoor_house_items", "Max number of items allowed in a players garden.", 30)]
		public static int MAX_OUTDOOR_HOUSE_ITEMS;

		[ServerProperty("housing", "indoor_items_depend_on_size", "If true the max number of allowed House indoor items are set like live (40, 60, 80, 100)", true)]
		public static bool INDOOR_ITEMS_DEPEND_ON_SIZE;

		[ServerProperty("housing", "housing_rent_cottage", "Rent price for a cottage.", 20L * 100L * 100L)] // 20g
		public static long HOUSING_RENT_COTTAGE;

		[ServerProperty("housing", "housing_rent_house", "Rent price for a house.", 35L * 100L * 100L)] // 35g
		public static long HOUSING_RENT_HOUSE;

		[ServerProperty("housing", "housing_rent_villa", "Rent price for a villa.", 60L * 100L * 100L)] // 60g
		public static long HOUSING_RENT_VILLA;

		[ServerProperty("housing", "housing_rent_mansion", "Rent price for a mansion.", 100L * 100L * 100L)] // 100g
		public static long HOUSING_RENT_MANSION;

		[ServerProperty("housing", "housing_lot_price_start", "Starting lot price before per hour reductions", 95L * 1000L * 100L * 100L)] // 95p
		public static long HOUSING_LOT_PRICE_START;

		[ServerProperty("housing", "housing_lot_price_per_hour", "Lot price reduction per hour.", (long)(1.2 * 1000 * 100 * 100))] // 1.2p
		public static long HOUSING_LOT_PRICE_PER_HOUR;

		[ServerProperty("housing", "housing_lot_price_minimum", "Minimum lot price.", 300L * 100L * 100L)] // 300g
		public static long HOUSING_LOT_PRICE_MINIMUM;

		/// <summary>
		/// How often, in days, is rent due?  0 for never, negative for testing repossession
		/// </summary>
		[ServerProperty("housing", "rent_due_days", "How often, in days, is rent due?  0 for never, negative for testing repossession.", 7)]
		public static int RENT_DUE_DAYS;

		/// <summary>
		/// How many rent payments can be stored in the lockbox?
		/// </summary>
		[ServerProperty("housing", "rent_lockbox_payments", "How many rent payments can be stored in the lockbox?", 4)]
		public static int RENT_LOCKBOX_PAYMENTS;

		/// <summary>
		/// The worth of 1 (one) bounty point in gold (e.g. 1 bp = 1g -> 10000, 1bp = 10g -> 100000)
		/// </summary>
		[ServerProperty("housing", "rent_bounty_point_to_gold", "The worth of 1 (one) bounty point in gold (e.g. 1 bp = 1g -> 10000, 1bp = 10g -> 100000)", 10000)]
		public static long RENT_BOUNTY_POINT_TO_GOLD;

		/// <summary>
		/// Do housing consignment merchants use BP instead of money?
		/// </summary>
		[ServerProperty("housing", "consignment_use_bp", "If true the housing consignment merchants use BP instead of money.", false)]
		public static bool CONSIGNMENT_USE_BP;

		/// <summary>
		/// Enable consignment merchants and market cache
		/// </summary>
		[ServerProperty("housing", "market_enabled", "If true the market explorers are enabled and the cache is initialized on server start.", true)]
		public static bool MARKET_ENABLED;

		/// <summary>
		/// Enable consignment merchants and market cache
		/// </summary>
		[ServerProperty("housing", "market_enable", "If true the market explorers are enabled and the cache is initialized on server start.", true)]
		public static bool MARKET_ENABLE;

		/// <summary>
		/// Enable logging of all market activity
		/// </summary>
		[ServerProperty("housing", "market_enable_log", "Enable debug logging of all market activity", false)]
		public static bool MARKET_ENABLE_LOG;

		/// <summary>
		/// What is the additional fee (%) charged to players using the market explorer?
		/// </summary>
		[ServerProperty("housing", "market_fee_percent", "What is the additional fee (%) charged to players using the market explorer?", 20)]
		public static int MARKET_FEE_PERCENT;

		/// <summary>
		/// How many items can the market search return?
		/// </summary>
		[ServerProperty("housing", "market_search_limit", "How many items can the market search return?", 300)]
		public static int MARKET_SEARCH_LIMIT;

		#endregion

		#region CLASSES
		/// <summary>
		/// Allow players to /train without having a trainer present
		/// </summary>
		[ServerProperty("classes", "allow_train_anywhere", "Allow players to use the /train command to open a trainer window anywhere in the world?", true)]
		public static bool ALLOW_TRAIN_ANYWHERE;

		/// <summary>
		/// Allow players to /train without having a trainer present
		/// </summary>
		[ServerProperty("classes", "allow_vault_command", "Allow players to use the /vault command to open the player's vault anywhere in the world?", false)]
		public static bool ALLOW_VAULT_COMMAND;

		/// <summary>
		/// Disable some classes from being created
		/// </summary>
		[ServerProperty("classes", "disabled_classes", "Serialized list of disabled classes, separated by semi-colon or a range with a dash (ie 1-5;7;9)", "")]
		public static string DISABLED_CLASSES;

		/// <summary>
		/// Disable some races from being created
		/// </summary>
		[ServerProperty("classes", "disabled_races", "Serialized list of disabled races, separated by semi-colon or a range with a dash (ie 1-5;7;9)", "")]
		public static string DISABLED_RACES;

		/// <summary>
		/// Days before your eligible for a free level in Albion
		/// </summary>
		[ServerProperty("classes", "freelevel_days_albion", "days before your eligible for a free level in Albion, use -1 to deactivate", 7)]
		public static int FREELEVEL_DAYS_ALBION;
		
		/// <summary>
		/// Days before your eligible for a free level in Midgard
		/// </summary>
		[ServerProperty("classes", "freelevel_days_midgard", "days before your eligible for a free level in Midgard, use -1 to deactivate", 7)]
		public static int FREELEVEL_DAYS_MIDGARD;

		/// <summary>
		/// Days before your eligible for a free level in Hibernia
		/// </summary>
		[ServerProperty("classes", "freelevel_days_hibernia", "days before your eligible for a free level in Hibernia, use -1 to deactivate", 7)]
		public static int FREELEVEL_DAYS_HIBERNIA;

		[ServerProperty("classes", "concentration_buff_range", "The range at which concentration buffs get disabled. 0 for unlimited.", 5000)]
		public static int CONCENTRATION_BUFF_RANGE;

		[ServerProperty("classes", "endurance_concentration_buff_range", "The range at which endurance concentration buffs get disabled. 0 for unlimited.", 1500)]
		public static int ENDURANCE_CONCENTRATION_BUFF_RANGE;

        /// <summary>
        ///  Maximum number of Concentration spells that a single caster is allowed to cast.
        /// </summary>
        [ServerProperty("classes", "max_concentration_cap", "The maximum number of Concentration spells that a single caster is allowed to cast.", 50)]
        public static int MAX_CONCENTRATION_CAP;

        /// <summary>
        /// Allow Cata Slash Level
        /// </summary>
        [ServerProperty("classes", "allow_cata_slash_level", "Allow catacombs classes to use /level command", false)]
		public static bool ALLOW_CATA_SLASH_LEVEL;

		/// <summary>
		/// Sets the Cap for Player Turrets
		/// </summary>
		[ServerProperty("classes", "turret_player_cap_count", "Sets the cap of turrets for a Player", 12)]
		public static int TURRET_PLAYER_CAP_COUNT;

		/// <summary>
		/// Sets the Area Cap for Turrets
		/// </summary>
		[ServerProperty("classes", "turret_area_cap_count", "Sets the cap of the Area for turrets", 10)]
		public static int TURRET_AREA_CAP_COUNT;
		
		[ServerProperty("classes", "turret_type_cap", "Sets the cap of the Area per turret type", 4)]
		public static int TURRET_TYPE_CAP;

		/// <summary>
		/// Sets the Circle of the Area to check for Turrets
		/// </summary>
		[ServerProperty("classes", "turret_area_cap_radius", "Sets the Radius which is checked for the turret area cap", 1000)]
		public static int TURRET_AREA_CAP_RADIUS;

		[ServerProperty("classes", "theurgist_pet_cap", "Sets the maximum number of pets a Theurgist can summon", 16)]
		public static int THEURGIST_PET_CAP;

		/// <summary>
		/// Do we want to allow items to be equipped regardless of realm?
		/// </summary>
		[ServerProperty("classes", "allow_cross_realm_items", "Do we want to allow items to be equipped regardless of realm?", false)]
		public static bool ALLOW_CROSS_REALM_ITEMS;

		/// <summary>
		/// What level should /level bring you to? 0 to disable
		/// </summary>
		[ServerProperty("classes", "slash_level_target", "What level should /level bring you to? 0 is disabled.", 0)]
		public static int SLASH_LEVEL_TARGET;

		/// <summary>
		/// What level should you have on your account to be able to use /level?
		/// </summary>
		[ServerProperty("classes", "slash_level_requirement", "What level should you have on your account be able to use /level?", 50)]
		public static int SLASH_LEVEL_REQUIREMENT;

		/// <summary>
		/// Should we allow archers to be able to use arrows from their quiver?
		/// </summary>
		[ServerProperty("classes", "allow_old_archery", "Should we allow archers to be able to use arrows from their quiver?", true)]
		public static bool ALLOW_OLD_ARCHERY;

		/// <summary>
		/// Level at which res sickness starts to apply
		/// </summary>
		[ServerProperty("classes", "ress_sickness_level", "What level should ress sickness start to apply?", (byte)6)]
		public static byte RESS_SICKNESS_LEVEL;

		[ServerProperty("classes", "volley_roof_check", "Enables roof obstruction checks for Volley", false)]
		public static bool VOLLEY_ROOF_CHECK;

		/// <summary>
		/// [BT] Master switch for the hybrid (spell-cast-bar) archery abilities: Standard Shot, Critical Shot,
		/// Long Shot, Volley, Rapid Fire. Disabling this leaves the normal ranged-attack button and the
		/// classic ability versions (Critical Shot toggle, Longshot/Volley RAs, Rapid Fire) untouched.
		/// </summary>
		[ServerProperty("classes", "enable_hybrid_archery", "Should the hybrid (spell based) archery abilities (Standard Shot, Critical Shot, Long Shot, Volley, Rapid Fire) be usable?", false)]
		public static bool ENABLE_HYBRID_ARCHERY;

		[ServerProperty("classes", "ground_target_snap_max_distance", "Max snap distance for ground-targets onto a walkable surface. Failed checks invalidate the ground target. (0 = disabled)", 16f)]
		public static float GROUND_TARGET_SNAP_MAX_DISTANCE;

		#endregion

		#region SPELLS

		[ServerProperty("spells", "hard_interrupt_on_attacked", "Should the interrupt mechanic be replaced with immediate interrupts", true)]
		public static bool HARD_INTERRUPT_ON_ATTACKED;

		[ServerProperty("spells", "spell_interrupt_duration", "How long does an interrupt last", 3000)]
		public static int SPELL_INTERRUPT_DURATION;

		[ServerProperty("spells", "spell_self_interrupt_duration", "How long does a self interrupt lasts", 2200)]
		public static int SPELL_SELF_INTERRUPT_DURATION;

		[ServerProperty("spells", "spell_charm_named_check", "Prevents charm spell to work on Named Mobs, 0 = disable, 1 = enable", 1)]
		public static int SPELL_CHARM_NAMED_CHECK;

        [ServerProperty("spells", "stacking_potion_duration_cap", "The maximum amount of time a player can stack potions to, in milliseconds.", 1800000)]
        public static int POTION_STACKING_DURATION_CAP;

        [ServerProperty("spells", "non_group_buff_duration_cap", "Maximum duration in milliseconds for timed buffs cast on players outside the caster's group", 600000)]
        public static int NON_GROUP_BUFF_DURATION_CAP;

        #endregion

        #region GUILDS / ALLIANCES
        /// <summary>
        /// The max number of guilds in an alliance
        /// </summary>
        [ServerProperty("guild", "alliance_max", "Max Guilds In Alliance - Edit this to change the maximum number of guilds in an alliance -1 = unlimited, 0=disable alliances", -1)]
		public static int ALLIANCE_MAX;

		/// <summary>
		/// The number of players needed to form a guild
		/// </summary>
		[ServerProperty("guild", "guild_num", "Players Needed For Guild Form - Edit this to change the amount of players required to form a guild", 8)]
		public static int GUILD_NUM;

		/// <summary>
		/// This enables or disables new guild dues.
		/// </summary>
		[ServerProperty("guild", "new_guild_dues", "Guild dues can be set from 1-100% if enabled, or standard 2% if not", true)]
		public static bool NEW_GUILD_DUES;

		/// <summary>
		/// This sets the guild dues max value to 0~100%.
		/// </summary>
		[ServerProperty("guild", "guild_dues_max_value", "Guild dues can be set from 1-100%", 25)]
		public static int GUILD_DUES_MAX_VALUE;

		/// <summary>
		/// Do we allow guild members from other realms
		/// </summary>
		[ServerProperty("guild", "allow_cross_realm_guilds", "Do we allow guild members from other realms?", false)]
		public static bool ALLOW_CROSS_REALM_GUILDS;

		/// <summary>
		/// How many things do we allow guilds to claim?
		/// </summary>
		[ServerProperty("guild", "guilds_claim_limit", "How many things do we allow guilds to claim?", 1)]
		public static int GUILDS_CLAIM_LIMIT;

		/// <summary>
		/// Guild Crafting Buff bonus amount
		/// </summary>
		[ServerProperty("guild", "guild_buff_crafting", "Percent speed gain for the guild crafting buff?", (ushort)5)]
		public static ushort GUILD_BUFF_CRAFTING;

		/// <summary>
		/// Guild XP Buff bonus amount
		/// </summary>
		[ServerProperty("guild", "guild_buff_xp", "Extra XP gain percent for the guild PvE XP buff?", (ushort)5)]
		public static ushort GUILD_BUFF_XP;

		/// <summary>
		/// Guild RP Buff bonus amount
		/// </summary>
		[ServerProperty("guild", "guild_buff_rp", "Extra RP gain percent for the guild RP buff?", (ushort)2)]
		public static ushort GUILD_BUFF_RP;

		/// <summary>
		/// Guild BP Buff bonus amount -  this is not available on live, disabled by default
		/// </summary>
		[ServerProperty("guild", "guild_buff_bp", "Extra BP gain percent for the guild BP buff?", (ushort)0)]
		public static ushort GUILD_BUFF_BP;

		/// <summary>
		/// Guild artifact XP Buff bonus amount
		/// </summary>
		[ServerProperty("guild", "guild_buff_artifact_xp", "Extra artifact XP gain percent for the guild artifact XP buff?", (ushort)5)]
		public static ushort GUILD_BUFF_ARTIFACT_XP;

		/// <summary>
		/// Guild masterlevel XP Buff bonus amount
		/// </summary>
		[ServerProperty("guild", "guild_buff_masterlevel_xp", "Extra masterlevel XP gain percent for the guild masterlevel XP buff?", (ushort)20)]
		public static ushort GUILD_BUFF_MASTERLEVEL_XP;

		/// <summary>
		/// How much merit to reward guild when dragon is killed, if any.
		/// </summary>
		[ServerProperty("guild", "guild_merit_on_dragon_kill", "How much merit to reward guild when dragon is killed, if any.", (ushort)0)]
		public static ushort GUILD_MERIT_ON_DRAGON_KILL;
		
		/// <summary>
		/// How much merit to reward guild when legion is killed, if any.
		/// </summary>
		[ServerProperty("guild", "guild_merit_on_legion_kill", "How much merit to reward guild when legion is killed, if any.", (ushort)0)]
		public static ushort GUILD_MERIT_ON_LEGION_KILL;

		/// <summary>
		/// When a banner is lost to the enemy how long is the wait before purchase is allowed?  In Minutes.
		/// </summary>
		[ServerProperty("guild", "guild_banner_lost_time", "When a banner is lost to the enemy how many minutes is the wait before purchase is allowed?", (ushort)1440)]
		public static ushort GUILD_BANNER_LOST_TIME;



		#endregion

		#region CRAFT / SALVAGE

		/// <summary>
		/// The crafting sellback price control at each craft (calculate a percent of raw materials used)
		/// </summary>
		[ServerProperty("craft", "crafting_adjust_product_price", "Change price to recommended value in database for product DbItemTemplate", false)]
		public static bool CRAFTING_ADJUST_PRODUCT_PRICE;
		/// <summary>
		/// The crafting price control for secondary craft (trinketing) modifier
		/// </summary>
		[ServerProperty("craft", "crafting_secondary_sellback_percent", "How many percent of raw materials cost is SellBack values", 98.572)]
		public static double CRAFTING_SECONDARYCRAFT_SELLBACK_PERCENT;

        [ServerProperty("craft", "crafting_salvage_sellback_percent", "How many percent of raw materials cost is SellBack values for salvage", 70)]
        public static double CRAFTING_SALVAGE_SELLBACK_PERCENT;

        [ServerProperty("craft", "crafting_skill_difference_to_salvage", "How how much skill below the crafting skill of an item will still be allowed to salvage. 4 tiers = 400.", 400)]
        public static int CRAFTING_SKILL_DIFFERENCE_TO_SALVAGE;

        [ServerProperty("craft", "crafting_salvage_extra_time_per_tier_below", "How many extra seconds it should take to salvage for every tier (100 skill) below the skill of the item.", 3.0f)]
        public static float CRAFTING_SALVAGE_EXTRA_TIME_SECONDS;
        
        [ServerProperty("craft", "crafting_salvage_tier_penalty_percent", "How much percent of the total salvage yield should be removed for every tier (100 skill) lower than the item's skill", 0.3f)]
        public static float CRAFTING_SALVAGE_TIER_PENALTY_PERCENT;
        /// <summary>
        /// The crafting price control for craft modifier
        /// </summary>
        [ServerProperty("craft", "crafting_sellback_percent", "How many percent of raw materials cost is SellBack values", 95)]
		public static int CRAFTING_SELLBACK_PERCENT;
		/// <summary>
		/// The crafting speed modifier
		/// </summary>
		[ServerProperty("craft", "crafting_speed", "Crafting Speed Modifier - Edit this to change the speed at which you craft e.g 1.5 is 50% faster 2.0 is twice as fast (100%) 0.5 is half the speed (50%)", 1.0)]
		public static double CRAFTING_SPEED;

		/// <summary>
		/// Crafting skill gain bonus in capital cities
		/// </summary>
		[ServerProperty("craft", "capital_city_crafting_skill_gain_bonus", "Crafting skill gain bonus % in capital cities; 5 = 5%", 5)]
		public static int CAPITAL_CITY_CRAFTING_SKILL_GAIN_BONUS;

		/// <summary>
		/// Crafting speed bonus in capital cities
		/// </summary>
		[ServerProperty("craft", "capital_city_crafting_speed_bonus", "Crafting speed bonus in capital cities; 2 = 2x, 3 = 3x, ..., 1 = standard", 1.0)]
		public static double CAPITAL_CITY_CRAFTING_SPEED_BONUS;
		
		/// <summary>
		/// Crafting speed bonus in capital cities
		/// </summary>
		[ServerProperty("craft", "keep_crafting_speed_bonus", "Crafting speed bonus in the keeps; 2 = 2x, 3 = 3x, ..., 1 = standard", 1.0)]
		public static double KEEP_CRAFTING_SPEED_BONUS;

        /// <summary>
        /// Crafting speed bonus per helped account
        /// </summary>
        [ServerProperty("craft", "crafting_speed_per_helped_account", "How much crafting speed bonus is gained per helped account. 0.01 = 1%", 0.01)]
        public static double CRAFTING_SPEED_PER_HELPED_ACCOUNT;

        /// <summary>
        /// Max crafting speed bonus from helped accounts
        /// </summary>
        [ServerProperty("craft", "crafting_speed_cap_from_helped_accounts", "What is the maximum crafting speed bonus you can get from helped accounts. 3 = 300%", 3.0)]
        public static double CRAFTING_SPEED_CAP_FROM_HELPED_ACCOUNTS;

        /// <summary>
        /// Allow any realm to craft items with a realm of 0 (no realm)
        /// </summary>
        [ServerProperty("craft", "allow_craft_norealm_items", "Allow any realm to craft items with 0 (no) realm.", false)]
		public static bool ALLOW_CRAFT_NOREALM_ITEMS;

		/// <summary>
		/// Max character crafting skill?
		/// </summary>
		[ServerProperty("craft", "crafting_max_skills", "Set character crafting skills to max level.", false)]
		public static bool CRAFTING_MAX_SKILLS;
		
		/// <summary>
		/// Max character crafting skill?
		/// </summary>
		[ServerProperty("craft", "crafting_max_skills_amount", "The amount to which set the crafting skills when using crafting_max_skills", 1)]
		public static int CRAFTING_MAX_SKILLS_AMOUNT;

		/// <summary>
		/// Use salvage per realm and get back material to use in chars realm
		/// </summary>
		[ServerProperty("salvage", "use_salvage_per_realm", "Enable to get back material to use in chars realm. Disable to get back the same material in all realms.", false)]
		public static bool USE_SALVAGE_PER_REALM;

		/// <summary>
		/// Use salvage per realm and get back material to use in chars realm
		/// </summary>
		[ServerProperty("salvage", "use_new_salvage", "Enable to use a new system calcul of salvage count based on object_type.", false)]
		public static bool USE_NEW_SALVAGE;

		#endregion

		#region ACCOUNT
		/// <summary>
		/// Allow auto-account creation  This is also set in serverconfig.xml and must be enabled for this property to work.
		/// </summary>
		[ServerProperty("account", "allow_auto_account_creation", "Allow auto-account creation  This is also set in serverconfig.xml and must be enabled for this property to work.", true)]
		public static bool ALLOW_AUTO_ACCOUNT_CREATION;

		/// <summary>
		/// Account bombing prevention
		/// </summary>
		[ServerProperty("account", "time_between_account_creation", "The time in minutes between 2 accounts creation. This avoid account bombing with dynamic ip. 0 to disable", 0)]
		public static int TIME_BETWEEN_ACCOUNT_CREATION;

		/// <summary>
		/// Account IP bombing prevention
		/// </summary>
		[ServerProperty("account", "time_between_account_creation_sameip", "The time in minutes between accounts creation from the same ip.", 15)]
		public static int TIME_BETWEEN_ACCOUNT_CREATION_SAMEIP;

		/// <summary>
		/// Total number of account allowed for the same IP
		/// </summary>
		[ServerProperty("account", "total_accounts_allowed_sameip", "Total number of account allowed for the same IP", 20)]
		public static int TOTAL_ACCOUNTS_ALLOWED_SAMEIP;

		#endregion

        #region Unlock Teleport
        /// <summary>
        /// Enable Unlock Teleporter
        /// </summary>
        [ServerProperty("teleporter", "enable_unlock_Teleporter", "Enable Teleporter to unlock locations", false)]
        public static bool ENABLE_UNLOCK_TELEPORTER;
        #endregion
        
        #region Mounts
        /// <summary>
        /// Enable Mounts
        /// </summary>
        [ServerProperty("mounts", "enable_mounts", "Enable mounts to ride a horse for example", true)]
        public static bool ENABLE_MOUNTS;
        #endregion
        
		#region ATLAS
		/// <summary>
		/// Allow claiming of BG keeps
		/// </summary>
		[ServerProperty("atlas", "allow_bg_claim", "Allow claiming of BG keeps", false)]
		public static bool ALLOW_BG_CLAIM;

		/// <summary>
		/// Enables the API endpoints on the port :5000
		/// </summary>
		[ServerProperty("atlas", "atlas_api", "Enables the API endpoints on the port :5000", false)]
		public static bool ATLAS_API;
		
		/// <summary>
		/// Maximum number of charges allowed
		/// </summary>
		[ServerProperty("atlas", "max_charge_items", "Maximum number of charges allowed", 2)]
		public static int MAX_CHARGE_ITEMS;
		
		/// <summary>
		/// Maximum numbers of entities allowed
		/// </summary>
		[ServerProperty("server", "max_entities", "Maximum numbers of entities allowed", 150000)]
		public static int MAX_ENTITIES;

		/// <summary>
		/// Max reward (in RP value) for a keep capture
		/// </summary>
		[ServerProperty("conquest", "max_keep_conquest_rp_reward", "Max reward (in RP value) for a keep capture", 25000)]
		public static int MAX_KEEP_CONQUEST_RP_REWARD;
		
		/// <summary>
		/// Bounty Poster duration in minutes
		/// </summary>
		[ServerProperty("bounty", "bounty_duration", "Bounty Poster duration in minutes", 30)]
		public static int BOUNTY_DURATION;
		
		/// <summary>
		/// Bounty minimum reward in gold
		/// </summary>
		[ServerProperty("bounty", "bounty_min_reward", "Bounty minimum reward in gold", 50)]
		public static int BOUNTY_MIN_REWARD;
		
		/// <summary>
		/// Bounty maximum reward in gold
		/// </summary>
		[ServerProperty("bounty", "bounty_max_reward", "Bounty maximum reward in gold", 1000)]
		public static int BOUNTY_MAX_REWARD;
		
		/// <summary>
		/// Bounty Reward payout rate - enter 1 for 100% (no Realm Tax), default is 0.9 for 10% tax
		/// </summary>
		[ServerProperty("bounty", "bounty_payout_rate", "Bounty Reward payout rate - 1 for 100% (no Realm Tax), default is 0.9 for 10% tax", 0.9)]
		public static double BOUNTY_PAYOUT_RATE;
		
		/// <summary>
		/// Bounty expire check interval in seconds
		/// </summary>
		[ServerProperty("bounty", "bounty_check_interval", "Bounty expire check interval in seconds", 60)]
		public static int BOUNTY_CHECK_INTERVAL;

		/// Enforces the check on the link between game account and Discord
		/// </summary>
		[ServerProperty("atlas", "force_discord_link", "Enforces the check on the link between game account and Discord", false)]
		public static bool FORCE_DISCORD_LINK;

		/// <summary>
		/// Set the password to access certain API commands as shutdown
		/// </summary>
		[ServerProperty("atlas", "api_password", "Set the password to access certain API commands as shutdown", "")]
		public static string API_PASSWORD;

		[ServerProperty("beta", "orbs_fire_sale", "All items at the orbs merchant will be free if set to true", false)]
		public static bool ORBS_FIRE_SALE;
		
		[ServerProperty("atlas", "enable_corpsesummoner", "Whether or not to enable the corpse summoner command", true)]
		public static bool ENABLE_CORPSESUMONNER;
		
		[ServerProperty("atlas", "carapace_dropchance", "The base Beetle Carapace drop chance in %", 0.01)]
		public static double CARAPACE_DROPCHANCE;
		
		[ServerProperty("atlas", "salvage_yield_multiplier", "The salvage yield multiplier", 0.5)]
		public static double SALVAGE_YIELD_MULTIPLIER;
		
		[ServerProperty("atlas", "max_craft_time", "The maximum craft time allowed in seconds. All timers above this value will be normalised to the input value", 0)]
		public static int MAX_CRAFT_TIME;

		[ServerProperty("atlas", "gm_crafting_logs", "When true, GMs craft with real timers and see a step-by-step crafting time/speed breakdown. When false, GM craft times are forced to 1 second", true)]
		public static bool GM_CRAFTING_LOGS;

		[ServerProperty("atlas", "primary_crafting_speed_bonus", "Crafting time divisor applied when crafting a recipe of the player's primary tradeskill", 1.25)]
		public static double PRIMARY_CRAFTING_SPEED_BONUS;

		[ServerProperty("atlas", "of_teleport_interval", "The seconds between OF porting ceremonies", 120)]
		public static int OF_REPORT_INTERVAL;

        [ServerProperty("atlas", "patch_notes_file", "The local Markdown file to display as server news with /sn. Relative paths are resolved from the server root directory.", "patch-notes.md")]
        public static string PATCH_NOTES_FILE;

        [ServerProperty("atlas", "patch_notes_url", "The fallback URL of the remote patch notes .txt to display with /sn when patch_notes_file is empty or unavailable", "")]
        public static string PATCH_NOTES_URL;
        
        [ServerProperty("atlas", "alt_currency_id", "The id_nb of the item to use as alternative currency (i.e. Orbs)", "")]
        public static string ALT_CURRENCY_ID;
        
        [ServerProperty("atlas", "immunity_timer_use_adaptive", "toggle adaptive vs. flat immunity timers", false)]
        public static bool IMMUNITY_TIMER_USE_ADAPTIVE;
        
        [ServerProperty("atlas", "immunity_timer_flat_length", "if non-adapative timers, the duration (in seconds) for immunity", 60)]
        public static int IMMUNITY_TIMER_FLAT_LENGTH;
        
        [ServerProperty("atlas", "immunity_timer_adaptive_length", "if adapative timers, the modifer to apply to length (i.e. stun length * 6)", 6)]
        public static int IMMUNITY_TIMER_ADAPTIVE_LENGTH;

        #endregion
        //ENABLE_ITEM_PRICE_UPDATE_SCRIPT

        #region REALM SWITCHING
        /// <summary>
        /// Enable realm switching system
        /// </summary>
        [ServerProperty("pvp", "realm_switching_enabled", "Enable the realm switching system that allows players to switch realms with restrictions", false)]
        public static bool REALM_SWITCHING_ENABLED;

        /// <summary>
        /// Time in minutes before players can access RvR after switching realms
        /// </summary>
        [ServerProperty("pvp", "realm_switch_rvr_timer_minutes", "Time in minutes before players can access RvR zones after switching to a different realm", 60)]
        public static int REALM_SWITCH_RVR_TIMER_MINUTES;

        /// <summary>
        /// Allow immediate return to original/main realm
        /// </summary>
        [ServerProperty("pvp", "allow_immediate_main_realm_return", "Allow players to immediately return to their original/main realm without timer restrictions", true)]
        public static bool ALLOW_IMMEDIATE_MAIN_REALM_RETURN;

        /// <summary>
        /// Message displayed when trying to access RvR while on timer
        /// </summary>
        [ServerProperty("pvp", "realm_switch_rvr_denied_message", "Message displayed when players try to access RvR zones while on realm switching timer", "You must wait {0} more minutes before accessing RvR zones after switching realms.")]
        public static string REALM_SWITCH_RVR_DENIED_MESSAGE;

        /// <summary>
        /// Allow access to PvE zones immediately after realm switch
        /// </summary>
        [ServerProperty("pvp", "realm_switch_pve_immediate_access", "Allow immediate access to PvE zones after switching realms", true)]
        public static bool REALM_SWITCH_PVE_IMMEDIATE_ACCESS;

        /// <summary>
        /// Log realm switching activities
        /// </summary>
        [ServerProperty("pvp", "log_realm_switching", "Log realm switching activities for monitoring and debugging", true)]
        public static bool LOG_REALM_SWITCHING;

        /// <summary>
        /// Reset timer when switching realms again
        /// </summary>
        [ServerProperty("pvp", "realm_switch_timer_reset_on_change", "Reset the RvR access timer when a player switches realms again", true)]
        public static bool REALM_SWITCH_TIMER_RESET_ON_CHANGE;

        /// <summary>
        /// Minimum level required to use realm switching
        /// </summary>
        [ServerProperty("pvp", "realm_switch_minimum_level", "Minimum character level required to switch realms", 1)]
        public static int REALM_SWITCH_MINIMUM_LEVEL;

        /// <summary>
        /// Cooldown between realm switches in minutes
        /// </summary>
        [ServerProperty("pvp", "realm_switch_cooldown_minutes", "Minimum time in minutes between realm switches for the same account", 1)]
        public static int REALM_SWITCH_COOLDOWN_MINUTES;
        #endregion



        [ServerProperty("blackthorn", "launcher_error", "launcher_error", "Your launcher is outdated, please download the latest version from https://blackthorn-daoc.com/launcher")]
        public static string LAUNCHER_ERROR;
        [ServerProperty("blackthorn", "require_launcher_login", "Require a successful Blackthorn Launcher login before accepting a game client connection.", true)]
        public static bool REQUIRE_LAUNCHER_LOGIN;
        [ServerProperty("blackthorn", "game_ip", "game_ip", "178.104.43.161")]
        public static string GAME_IP;

        /// <summary>
        /// Minimum Blackthorn client patch version allowed to enter RvR zones.
        /// Set to 0 to disable the client-version gate.
        /// </summary>
        [ServerProperty("blackthorn", "minimum_btclient_rvr_version", "Minimum Blackthorn client patch version required to enter RvR. Set to 0 to disable the gate.", 3)]
        public static int MINIMUM_BTCLIENT_RVR_VERSION;

        [ServerProperty("blackthorn", "realm_task_reward_scout_area_mult", "realm_task_reward_scout_area_mult", 0.1)]
        public static double REALM_TASK_REWARD_SCOUT_AREA_MULT;

        [ServerProperty("blackthorn", "realm_task_scout_count_per_player_mult", "realm_task_scout_count_per_player_mult", 12)]
        public static double REALM_TASK_REWARD_SCOUT_AREA_COUNT_PER_PLAYER_MULT;

        [ServerProperty("blackthorn", "realm_task_reward_kill_guards_mult", "realm_task_reward_kill_guards_mult", 1)]
        public static double REALM_TASK_REWARD_KILL_GUARDS_MULT;

        [ServerProperty("blackthorn", "realm_task_reward_kill_mobs_mult", "realm_task_reward_kill_mobs_mult", 0.5)]
        public static double REALM_TASK_REWARD_KILL_MOBS_MULT;

		[ServerProperty("blackthorn", "realm_task_kill_mobs_count_per_player_mult", "realm_task_reward_kill_mobs_count_per_player_mult", 20)]
		public static double REALM_TASK_REWARD_KILL_MOBS_COUNT_PER_PLAYER_MULT;


        [ServerProperty("blackthorn", "realm_task_reward_kill_named_mult", "realm_task_reward_kill_named_mult", 5)]
        public static double REALM_TASK_REWARD_KILL_NAMED_MULT;

        [ServerProperty("blackthorn", "realm_task_reward_kill_named_min_level", "realm_task_reward_kill_named_min_level", 65)]
        public static int REALM_TASK_REWARD_KILL_NAMED_MIN_LEVEL;

        [ServerProperty("blackthorn", "realm_task_zone_ids", "; delimited list of the zoneIds the realmtasks take part in", "214;")]
        public static string REALM_TASK_ZONE_IDS;

        [ServerProperty("blackthorn", "realm_task_zones_description", "text to display in journal", "Emain Macha")]
        public static string REALM_TASK_ZONES_DESCRIPTION;

        [ServerProperty("blackthorn", "realm_task_quest_enabled", "realm_task_enabled", false)]
        public static bool REALM_TASK_ENABLED;

        [ServerProperty("blackthorn", "director_enabled", "Enable the NPC, Spell, and Quest Director systems.", false)]
        public static bool DIRECTOR_ENABLED;

        [ServerProperty("blackthorn", "realm_task_reward_yellows_worth", "realm_task_reward_yellows_worth", 10)]
        public static int REALM_TASK_REWARD_YELLOWS_WORTH;

        [ServerProperty("blackthorn", "daily_quest_rotation_enabled", "Enable the daily rotating realm quests. One quest per realm is offerable at a time.", true)]
        public static bool DAILY_QUEST_ROTATION_ENABLED;

        [ServerProperty("blackthorn", "daily_quest_rotation_hour", "Local hour of day (0-23) at which the daily quest rotates.", 20)]
        public static int DAILY_QUEST_ROTATION_HOUR;

        [ServerProperty("blackthorn", "daily_quest_rotation_utc_offset_hours", "Fixed UTC offset in hours used to resolve the rotation hour. -5 is US Eastern with no daylight saving.", -5)]
        public static int DAILY_QUEST_ROTATION_UTC_OFFSET_HOURS;

        [ServerProperty("blackthorn", "daily_quest_rotation_categories", "; delimited list of RewardQuest.Category values that form the daily rotation pools. Each category rotates its own quest per realm, and a player may complete one quest from each category per rotation.", "Daily;Daily_Group")]
        public static string DAILY_QUEST_ROTATION_CATEGORIES;

        [ServerProperty("blackthorn", "enable_item_price_update_script", "ENABLE_ITEM_PRICE_UPDATE_SCRIPT", false)]
        public static bool ENABLE_ITEM_PRICE_UPDATE_SCRIPT;

        [ServerProperty("blackthorn", "style_stun_minimum_immunity", "The minimum immunity timer to style stuns in milliseconds", 30000)]
        public static int STYLE_STUN_MINIMUM_IMMUNITY;

        [ServerProperty("blackthorn", "style_stun_immunity_multiplier", "This times the duration of the style stun sets the immunity timer.", 6)]
        public static int STYLE_STUN_IMMUNITY_MULTIPLIER;

        [ServerProperty("blackthorn", "thid_max_cc_duration", "Max CC duration in Thidranki in milliseconds", 30000)]
        public static int THID_MAX_CC_DURATION;

        [ServerProperty("blackthorn", "enable_salvage_price_fallback", "is salvage price fallback enabled?", true)]
        public static bool ENABLE_SALVAGE_PRICE_FALLBACK;

        [ServerProperty("blackthorn", "salvage_enabled", "is salvaging enabled?", true)]
        public static bool SALVAGE_ENABLED;

        [ServerProperty("blackthorn", "disable_btmod_runtime_patches", "Disable btmod and optional client runtime patches on game launch.", false)]
        public static bool DISABLE_BTMOD_RUNTIME_PATCHES;

        [ServerProperty("blackthorn", "character_select_combos_to_delete", "CHARACTER_SELECT_COMBOS_TO_DELETE", "0x1B2612;0x1B2638;0x1B28BE;0x1B2BBA;0x1B2C76;0x1B2DE1;0x1B2EAE;0x1B2F7B;0x1B3042;0x1B3102;0x1B3B79;0x1B3B8C;0x1B3B9F;0x1B3C62;0x1B3C86;0x1B3D56;0x1B3D68;0x1B3F85;0x1B3F97;0x1B3F85;0x1B4059;0x1B406B;0x1B4272;0x1B43D4;0x1B4495;0x1B4524;0x1B10C7;0x1B10DA;0x1B11C5;0x1B11B2;0x1B1496;0x1B1555;0x1B18EB;0x1B1B3F")]
        public static string CHARACTER_SELECT_COMBOS_TO_DELETE;

        [ServerProperty("blackthorn", "class_buttons_to_delete", "class_buttons_to_delete","0x1B2D60;0x1B2B35;0x1B2A72;0x1B3E4C;0x1B3EF3;0x1B433E")]
        public static string CLASS_BUTTONS_TO_DELETE;

        [ServerProperty("blackthorn", "redis_url", "Redis url?", "")]
        public static string REDIS_URL;

        [ServerProperty("blackthorn", "rvr_kill_feed_url", "HTTPS endpoint that receives public RvR kill feed events", "")]
        public static string RVR_KILL_FEED_URL;

        [ServerProperty("blackthorn", "rvr_kill_feed_secret", "Shared secret used to authenticate RvR kill feed events", "")]
        public static string RVR_KILL_FEED_SECRET;

        [ServerProperty("blackthorn", "enable_dynamic_quest_gen", "Enable dynamic quest generator?", false)]
        public static bool ENABLE_DYNAMIC_QUEST_GEN;

        [ServerProperty("blackthorn", "blackthorn_api_key", "blackthorn_api_key", "38dnDasfusa9873njmaikdDSAFfdsasdsfnuja!")]
        public static string BTAPI_KEY;

        [ServerProperty("blackthorn", "cloudflare_email_account_id", "Cloudflare account ID for Email Sending", "")]
        public static string CLOUDFLARE_EMAIL_ACCOUNT_ID;

        [ServerProperty("blackthorn", "cloudflare_email_api_token", "Cloudflare API token with Email Sending permission", "")]
        public static string CLOUDFLARE_EMAIL_API_TOKEN;

        [ServerProperty("blackthorn", "cloudflare_email_from_email", "Verified From email address for Cloudflare Email Sending", "")]
        public static string CLOUDFLARE_EMAIL_FROM_EMAIL;

        [ServerProperty("blackthorn", "cloudflare_email_from_name", "Display name used for Cloudflare Email Sending emails", "Blackthorn")]
        public static string CLOUDFLARE_EMAIL_FROM_NAME;

        [ServerProperty("blackthorn", "require_verified_recovery_email", "Require accounts to verify a recovery email before entering the realm", true)]
        public static bool REQUIRE_VERIFIED_RECOVERY_EMAIL;

        [ServerProperty("blackthorn", "discourse_connect_secret", "Shared DiscourseConnect secret from the forum SSO settings", "")]
        public static string DISCOURSE_CONNECT_SECRET;

        [ServerProperty("blackthorn", "discourse_forum_url", "Base URL for the Discourse forum", "https://forum.blackthorn-daoc.com")]
        public static string DISCOURSE_FORUM_URL;

        [ServerProperty("blackthorn", "forum_sso_return_urls", "Semicolon-separated exact callback URLs allowed for forum SSO in addition to the legacy Discourse forum origin", "https://forumm.blackthorn-daoc.com/game-callback.php")]
        public static string FORUM_SSO_RETURN_URLS;

        [ServerProperty("blackthorn", "discord_blackthorn_errors_webhook", "errors webook hurl", "")]
        public static string DISCORD_BLACKTHORN_ERRORS_WEBHOOK;

        [ServerProperty("blackthorn", "frontier_participation_rp_reward", "How many RPs per tick for Frontier participation", 300)]
        public static int FRONTIER_PARTICIPATION_RP_REWARD;

        [ServerProperty("blackthorn", "frontier_participation_bp_reward", "How many BPs per tick for Frontier participation", 500)]
        public static int FRONTIER_PARTICIPATION_BP_REWARD;

        [ServerProperty("blackthorn", "frontier_participation_gold_reward", "How much gold per tick for Frontier participation", 25)]
        public static int FRONTIER_PARTICIPATION_GOLD_REWARD;

        [ServerProperty("blackthorn", "frontier_participation_yellow_mob_worth", "Number of yellow-con mob kills worth of XP per Frontier participation tick", 5)]
        public static int FRONTIER_PARTICIPATION_YELLOW_MOB_WORTH;
        [ServerProperty("blackthorn", "frontier_primary_port_threshold", "Number of players required for Frontier to close the primary port", 40)]
        public static int FRONTIER_PRIMARY_PORT_THRESHOLD;
        
        [ServerProperty("blackthorn", "frontier_secondary_port_threshold", "Number of players required for Frontier to close the secondary port", 80)]
        public static int FRONTIER_SECONDARY_PORT_THRESHOLD;
        
        [ServerProperty("blackthorn", "frontier_rolling_average_window", "Interval (in minutes) to use for tracking average player counts in frontier", 1)]
        public static int FRONTIER_ROLLING_AVERAGE_WINDOW;
        
        [ServerProperty("blackthorn", "frontier_portal_check_interval", "Interval (in minutes) to check if primary/secondary ports should be modified", 15)]
        public static int FRONTIER_PORTAL_CHECK_INTERVAL;
        
        [ServerProperty("blackthorn", "frontier_participation_award_interval", "Interval (in minutes) for awarding active participants", 5)]
        public static int FRONTIER_PARTICIPATION_AWARD_INTERVAL;

        [ServerProperty("blackthorn", "frontier_participation_cleanup_interval", "Interval (in minutes) for cleaning up inactive participants", 5)]
        public static int  FRONTIER_PARTICPANT_CLEANUP_INTERVAL;

        [ServerProperty("blackthorn", "taskmaster_xp_mob_count", "Number of yellow con mobs worth of XP awarded for completing a taskmaster task", 15)]
        public static int TASKMASTER_XP_MOB_COUNT;

        [ServerProperty("blackthorn", "lord_kill_xp_mob_count", "Number of yellow con mobs worth of XP awarded for lord kills", 40)]
        public static int LORD_KILL_XP_MOB_COUNT;

        [ServerProperty("blackthorn", "lord_thidranki_kill_xp_mob_count", "Number of yellow con mobs worth of XP awarded for Thidranki lord kills", 15)]
        public static int LORD_THIDRANKI_KILL_XP_MOB_COUNT;

        [ServerProperty("blackthorn", "player_xp_value_multiplier", "Value multiplied against base experience value for player kills", 5)]
        public static int PLAYER_XP_VALUE_MULTIPLIER;

        [ServerProperty("blackthorn", "crafting_xp_player_level_bottom_tier", "Below this level players will earn a certain con of xp per craft", 20)]
        public static int CRAFTING_XP_PLAYER_LEVEL_BOTTOM_TIER;

        [ServerProperty("blackthorn", "crafting_xp_player_level_middle_tier", "Below this level players will earn a certain con of xp per craft", 40)]
        public static int CRAFTING_XP_PLAYER_LEVEL_MIDDLE_TIER;

        [ServerProperty("blackthorn", "base_crafting_time_for_xp_calculation_secs", "The crafting time of the recipe after factoring out the increase from tiers will be divided by this to increase or reduce the xp", 3)]
        public static int BASE_CRAFTING_TIME_FOR_XP_CALCULATION_SECS;

        [ServerProperty("blackthorn", "max_crafting_xp_multiplier", "What is the multiplier max capped at, applies to crafts that are slower", 3.0)]
        public static double MAX_CRAFTING_XP_MULTIPLIER;

        [ServerProperty("blackthorn", "min_crafting_xp_multiplier", "What is the multiplier minimum capped at, applies to crafts that are faster", 0.5)]
        public static double MIN_CRAFTING_XP_MULTIPLIER;

        [ServerProperty("blackthorn", "frontier_dynamic_zone_XPmodifier", "XP modifier applied the active Frontier zones (multiplies the existing zone bonus)", 2.0)]
        public static double FRONTIER_DYNAMIC_ZONE_XPMODIFIER;
                
        [ServerProperty("blackthorn", "frontier_dynamic_zone_BPbonus", "BP bonus applied the active Frontier zones (adds to the existing zone bonus)", 20)]
        public static int FRONTIER_DYNAMIC_ZONE_BPBONUS;

        [ServerProperty("blackthorn", "unique_class_xp_bonus", "XP bonus for each unique class in the group", 0.05)]
        public static double UNIQUE_CLASS_XP_BONUS;

        [ServerProperty("blackthorn", "group_size_xp_bonus", "Deprecated legacy group-size XP bonuses. Grouped PvE kills now use group_xp_scaling.", "0,0,0,0,0,0,0,0")]
        public static double[] GROUP_SIZE_XP_BONUS;

        [ServerProperty("blackthorn", "group_xp_scaling", "Per-player mob XP factors for 1-8 eligible contributors. Defaults to a 9% reduction per grouped player.", "1.0,0.82,0.73,0.64,0.55,0.46,0.37,0.28")]
        public static double[] GROUP_XP_SCALING;

        [ServerProperty("blackthorn", "solo_xp_bonus", "Post-rate PvE XP bonus for solo players. 20% with xp_rate 1.0 preserves the previous 0.8 rate plus 50% solo bonus.", 0.20)]
        public static double SOLO_XP_BONUS;

        [ServerProperty("blackthorn", "downlevel_camp_xp_penalty_max", "Maximum XP penalty percent applied to downleveled killers on a fully depleted camp. 0 disables the penalty.", 50)]
        public static int DOWNLEVEL_CAMP_XP_PENALTY_MAX;

        [ServerProperty("mentorship", "mentorship_enabled", "Pay downleveled players gold for helping genuinely lower level group members.", true)]
        public static bool MENTORSHIP_ENABLED;

        [ServerProperty("mentorship", "mentorship_gap_min_gold_per_hour", "Gold per hour at the minimum level gap, before realm rank and standing.", 250.0)]
        public static double MENTORSHIP_GAP_MIN_GOLD_PER_HOUR;

        [ServerProperty("mentorship", "mentorship_gap_max_gold_per_hour", "Gold per hour at the full level gap, before realm rank and standing.", 1000.0)]
        public static double MENTORSHIP_GAP_MAX_GOLD_PER_HOUR;

        [ServerProperty("mentorship", "mentorship_min_gap", "Smallest gap between the mentor's real level and their downlevel that pays.", 10)]
        public static int MENTORSHIP_MIN_GAP;

        [ServerProperty("mentorship", "mentorship_full_gap", "Level gap that earns the full gap rate.", 40)]
        public static int MENTORSHIP_FULL_GAP;

        [ServerProperty("mentorship", "mentorship_gap_curve", "Shape of the gap rate between the minimum and full gap: 1 is a straight line, 2 starts slower.", 1.0)]
        public static double MENTORSHIP_GAP_CURVE;

        [ServerProperty("mentorship", "mentorship_rr_bonus_percent", "Most a mentor's realm rank adds to the gap rate, in percent.", 40.0)]
        public static double MENTORSHIP_RR_BONUS_PERCENT;

        [ServerProperty("mentorship", "mentorship_rr_span", "Realm ranks above RR1 needed for the full realm rank bonus.", 10)]
        public static int MENTORSHIP_RR_SPAN;

        [ServerProperty("mentorship", "mentorship_standing_bonus_percent", "Most a mentor's realm standing (rank 1 to 8) adds to the gap rate, in percent.", 60.0)]
        public static double MENTORSHIP_STANDING_BONUS_PERCENT;

        [ServerProperty("mentorship", "mentorship_group_exponent", "Group sharing: each of n mentors gets 1/n^k. 0 = no cut, 0.5 = square root, 1 = they split one mentor's pay.", 0.5)]
        public static double MENTORSHIP_GROUP_EXPONENT;

        [ServerProperty("mentorship", "mentorship_mentee_level_tolerance", "How far a mentee's level may be from the mentor's downlevel.", 2)]
        public static int MENTORSHIP_MENTEE_LEVEL_TOLERANCE;

        [ServerProperty("mentorship", "mentorship_require_activity", "Mentor and mentee must be fighting a blue or higher monster, travelling to new areas or doing quest steps to earn. Off: being grouped, present and synced is enough.", true)]
        public static bool MENTORSHIP_REQUIRE_ACTIVITY;

        [ServerProperty("mentorship", "mentorship_activity_grace_minutes", "Minutes a fight or quest step keeps a player engaged.", 8)]
        public static int MENTORSHIP_ACTIVITY_GRACE_MINUTES;

        [ServerProperty("mentorship", "mentorship_idle_grace_minutes", "Minutes with no input at all before a player counts as away.", 5)]
        public static int MENTORSHIP_IDLE_GRACE_MINUTES;

        [ServerProperty("mentorship", "mentorship_travel_credit_minutes", "Minutes of travel credit for entering an area not visited recently.", 3)]
        public static int MENTORSHIP_TRAVEL_CREDIT_MINUTES;

        [ServerProperty("mentorship", "mentorship_travel_cap_minutes", "Travel alone pays at most this many minutes after the last fight or quest step.", 15)]
        public static int MENTORSHIP_TRAVEL_CAP_MINUTES;

        [ServerProperty("mentorship", "mentorship_area_revisit_minutes", "An area entered again within this many minutes gives no travel credit.", 30)]
        public static int MENTORSHIP_AREA_REVISIT_MINUTES;

        [ServerProperty("mentorship", "mentorship_payout_minutes", "Minutes between mentorship gold payouts.", 5)]
        public static int MENTORSHIP_PAYOUT_MINUTES;

        [ServerProperty("mentorship", "mentorship_pause_notice_minutes", "Bad minutes in a row before the mentor is told mentorship paused.", 2)]
        public static int MENTORSHIP_PAUSE_NOTICE_MINUTES;

        [ServerProperty("mentorship", "mentorship_daily_cap_minutes", "Paid mentorship minutes per account per UTC day. 0 = no cap.", 240)]
        public static int MENTORSHIP_DAILY_CAP_MINUTES;

        [ServerProperty("mentorship", "mentorship_pair_taper_start_minutes", "Minutes in 7 days with the same mentee account before pay tapers.", 600)]
        public static int MENTORSHIP_PAIR_TAPER_START_MINUTES;

        [ServerProperty("mentorship", "mentorship_pair_taper_end_minutes", "Minutes in 7 days with the same mentee account after which that pair earns nothing.", 1200)]
        public static int MENTORSHIP_PAIR_TAPER_END_MINUTES;

        [ServerProperty("mentorship", "mentorship_pair_taper_percent", "Percent of pay while a pair is tapered.", 50.0)]
        public static double MENTORSHIP_PAIR_TAPER_PERCENT;

        [ServerProperty("mentorship", "mentorship_block_shared_ip", "No pay when mentor and mentee connect from the same IP address.", true)]
        public static bool MENTORSHIP_BLOCK_SHARED_IP;

        [ServerProperty("mentorship", "mentorship_block_shared_device", "No pay when mentor and mentee accounts last played from the same launcher device.", true)]
        public static bool MENTORSHIP_BLOCK_SHARED_DEVICE;

        [ServerProperty("mentorship", "mentorship_macro_pause_minutes", "Minutes without mentorship pay after a one-key macro burst is flagged. 0 = off.", 60)]
        public static int MENTORSHIP_MACRO_PAUSE_MINUTES;

        [ServerProperty("mentorship", "mentorship_excluded_regions", "Comma separated region ids where mentorship never pays (frontier zones never pay either).", "238")]
        public static string MENTORSHIP_EXCLUDED_REGIONS;

        [ServerProperty("blackthorn", "xp_charges_enabled", "Enable shared XP charges for healthy static monster camps (currently forced off in XpChargeService).", false)]
        public static bool XP_CHARGES_ENABLED;

        [ServerProperty("blackthorn", "xp_charges_maximum", "Maximum XP charges held by each XP camp.", 5)]
        public static int XP_CHARGES_MAXIMUM;

        [ServerProperty("blackthorn", "xp_charges_camp_radius", "Maximum three-dimensional distance between any two spawns in an XP camp.", 1500)]
        public static int XP_CHARGES_CAMP_RADIUS;

        [ServerProperty("blackthorn", "xp_charges_level_tolerance", "Maximum level difference between any two spawns in an XP camp.", 3)]
        public static int XP_CHARGES_LEVEL_TOLERANCE;

        [ServerProperty("blackthorn", "xp_charges_min_camp_size", "Minimum eligible static spawns required to form an XP camp.", 3)]
        public static int XP_CHARGES_MIN_CAMP_SIZE;

        [ServerProperty("blackthorn", "xp_charges_regen_above_80_seconds", "Seconds needed to regenerate one XP charge while more than 80% of a camp is alive.", 30)]
        public static int XP_CHARGES_REGEN_ABOVE_80_SECONDS;

        [ServerProperty("blackthorn", "xp_charges_regen_above_60_seconds", "Seconds needed to regenerate one XP charge while more than 60% and at most 80% of a camp is alive.", 60)]
        public static int XP_CHARGES_REGEN_ABOVE_60_SECONDS;

        [ServerProperty("blackthorn", "xp_charges_regen_above_40_seconds", "Seconds needed to regenerate one XP charge while more than 40% and at most 60% of a camp is alive.", 120)]
        public static int XP_CHARGES_REGEN_ABOVE_40_SECONDS;

        [ServerProperty("blackthorn", "xp_charges_regen_above_0_seconds", "Seconds needed to regenerate one XP charge while more than 0% and at most 40% of a camp remains alive.", 300)]
        public static int XP_CHARGES_REGEN_ABOVE_0_SECONDS;

        /// <summary>
        /// How many minutes a player's recent group size is remembered after leaving a group.
        /// Cleared immediately on zone change, logout, or death+release.
        /// </summary>
        [ServerProperty("blackthorn", "group_size_cache_duration", "Minutes a player's recent group size is remembered after leaving a group. Cleared instantly on zone change, logout, or release.", 5)]
        public static int GROUP_SIZE_CACHE_DURATION;

        [ServerProperty("blackthorn", "mark_enemy_remark_cooldown_seconds", "Seconds after a realm last marked an enemy group with /mark before another player of that realm may mark it again.", 60)]
        public static int MARK_ENEMY_REMARK_COOLDOWN_SECONDS;

        [ServerProperty("blackthorn", "mark_enemy_duration_minutes", "Minutes a /mark on an enemy group lasts before it expires. Marking the group again refreshes it.", 10)]
        public static int MARK_ENEMY_DURATION_MINUTES;

        // Contender System - Disqualification & Cooldowns
        [ServerProperty("contender", "contender_disqualification_cooldown", "How long in minutes before a disqualified player can rejoin the hunt", 5)]
        public static int CONTENDER_DISQUALIFICATION_COOLDOWN;

        // Contender System - Grace Periods (time before warnings/penalties start)
        [ServerProperty("contender", "contender_grace_keep_camping", "Grace period in seconds before timeout starts for friendly keep proximity", 15)]
        public static int CONTENDER_GRACE_KEEP_CAMPING;

        [ServerProperty("contender", "contender_grace_out_of_rvr", "Grace period in seconds before timeout starts for leaving RvR zones", 45)]
        public static int CONTENDER_GRACE_OUT_OF_RVR;

        // Contender System - Active Timeouts (after grace expires, how long until kicked)
        [ServerProperty("contender", "contender_timeout_keep_camping", "Timeout in seconds after grace expires for keep camping before disqualification", 45)]
        public static int CONTENDER_TIMEOUT_KEEP_CAMPING;

        [ServerProperty("contender", "contender_timeout_out_of_rvr", "Timeout in seconds after grace expires for being out of RvR before disqualification", 120)]
        public static int CONTENDER_TIMEOUT_OUT_OF_RVR;

        // Contender System - Cumulative Anti-Abuse
        [ServerProperty("contender", "contender_max_total_oob_time", "Maximum total out-of-bounds time in seconds across entire hunt session before auto-disqualification", 300)]
        public static int CONTENDER_MAX_TOTAL_OOB_TIME;

        // Contender System - Matchmaking & Rewards
        [ServerProperty("contender", "contender_reset_interval", "How long in minutes between full matchmaking resets", 30)]
        public static int CONTENDER_RESET_INTERVAL;

        [ServerProperty("contender", "contender_match_interval", "How long in seconds between contender matchmaking ticks", 30)]
        public static int CONTENDER_MATCH_INTERVAL;

        [ServerProperty("contender", "contender_base_reward", "How many RPs to award as base value", 600)]
        public static int CONTENDER_BASE_REWARD;

        [ServerProperty("contender", "contender_skill_beta", "OpenSkill beta (per-player performance noise) used for contender unit strength and rating updates", 4.1667)]
        public static double CONTENDER_SKILL_BETA;

        [ServerProperty("contender", "contender_max_unit_size", "Maximum number of players in a single contender hunt unit", 8)]
        public static int CONTENDER_MAX_UNIT_SIZE;

        [ServerProperty("contender", "contender_min_win_chance", "Lowest predicted win chance either side may have for two contender units to be matched (0.25 allows 25%-75%)", 0.25)]
        public static double CONTENDER_MIN_WIN_CHANCE;

        [ServerProperty("contender", "contender_addin_zero_shift", "Win chance gained from outside help at which a side's contender rewards reach zero", 0.25)]
        public static double CONTENDER_ADDIN_ZERO_SHIFT;

        [ServerProperty("contender", "contender_strength_weight", "Score penalty applied to a contender match at maximum predicted imbalance", 500.0)]
        public static double CONTENDER_STRENGTH_WEIGHT;

        [ServerProperty("contender", "contender_engagement_timeout", "Seconds without contact between two contender units before their engagement is discarded", 60)]
        public static int CONTENDER_ENGAGEMENT_TIMEOUT;

        // Keep Siege Pool System
        [ServerProperty("keep_siege", "keep_siege_pool_contribution_percent", "Percentage of base RP per kill that contributes to keep pool", 25)]
        public static int KEEP_SIEGE_POOL_CONTRIBUTION_PERCENT;

        [ServerProperty("keep_siege", "keep_siege_pool_cap_per_participant", "Pool cap per unique participant (attackers + defenders)", 1000)]
        public static int KEEP_SIEGE_POOL_CAP_PER_PARTICIPANT;

        [ServerProperty("keep_siege", "keep_siege_tick_pool_drain_percent", "Percentage of the current pool removed after each defender reward tick", 20)]
        public static int KEEP_SIEGE_TICK_POOL_DRAIN_PERCENT;

        [ServerProperty("keep_siege", "keep_siege_radius", "Radius in units from keep center where kills contribute to pool, player combat can initiate a pool while under siege and siege blueprints receive camp/keep resources", 6000)]
        public static int KEEP_SIEGE_RADIUS;

        [ServerProperty("keep_siege", "keep_siege_defender_tick_interval_minutes", "How often in minutes defenders receive periodic rewards", 5)]
        public static int KEEP_SIEGE_DEFENDER_TICK_INTERVAL_MINUTES;

        [ServerProperty("keep_siege", "keep_siege_defender_base_rp_per_kill", "Base RP value per kill in tick for defender rewards calculation", 250)]
        public static int KEEP_SIEGE_DEFENDER_BASE_RP_PER_KILL;

        [ServerProperty("keep_siege", "keep_siege_duration_multiplier_cap", "Maximum duration multiplier for attacker capture rewards", 1.5)]
        public static double KEEP_SIEGE_DURATION_MULTIPLIER_CAP;

        [ServerProperty("keep_siege", "keep_siege_capture_percent_primary", "Percentage of pool to capturing realm (0-100)", 75)]
        public static int KEEP_SIEGE_CAPTURE_PERCENT_PRIMARY;

        [ServerProperty("keep_siege", "keep_siege_capture_percent_secondary", "Percentage of pool to other attacking realms (0-100)", 25)]
        public static int KEEP_SIEGE_CAPTURE_PERCENT_SECONDARY;

        [ServerProperty("keep_siege", "keep_siege_max_reward_per_player", "Maximum RP reward per player on keep capture, excess redistributed", 2000)]
        public static int KEEP_SIEGE_MAX_REWARD_PER_PLAYER;

        [ServerProperty("keep_siege", "keep_siege_inactivity_grace_minutes", "Minutes after last kill before pool decay begins", 10)]
        public static int KEEP_SIEGE_INACTIVITY_GRACE_MINUTES;

        [ServerProperty("keep_siege", "keep_siege_inactivity_decay_minutes", "Minutes to decay pool to zero after grace period expires", 10)]
        public static int KEEP_SIEGE_INACTIVITY_DECAY_MINUTES;

        [ServerProperty("keep_siege", "keep_siege_rr_scaling_start", "Realm Level where RR scaling begins (RR 5L0 = 40)", 40)]
        public static int KEEP_SIEGE_RR_SCALING_START;

        [ServerProperty("keep_siege", "keep_siege_rr_scaling_end", "Realm Level where RR scaling reaches minimum (RR 7L0 = 60)", 60)]
        public static int KEEP_SIEGE_RR_SCALING_END;

        [ServerProperty("keep_siege", "keep_siege_rr_scaling_min", "Minimum reward scalar for high RR players (0.30 = 30%)", 0.30)]
        public static double KEEP_SIEGE_RR_SCALING_MIN;

        [ServerProperty("blackthorn", "town_supply_merchant_level_range", "Number of levels below the town supply merchant's level to include items from", 16)]
        public static int TOWN_SUPPLY_MERCHANT_LEVEL_RANGE;

        // Server property for bug reports channel ID
        [ServerProperty("blackthorn", "discord_bug_reports_channel_id", "Discord channel ID for bug reports", "")]
        public static string DISCORD_BUG_REPORTS_CHANNEL_ID;

		// Server property for Discord link channel ID
		[ServerProperty("blackthorn", "discord_link_channel_id", "Discord channel ID for account linking", "")]
		public static string DISCORD_LINK_CHANNEL_ID;

        // Server property for Enabling or Disabling the Discord Commands
        [ServerProperty("blackthorn", "discord_commands_enabled", "Enable or Disable the Discord Commands", false)]
        public static bool DISCORD_COMMANDS_ENABLED;

        // Server property for Discord guild ID
        [ServerProperty("blackthorn", "discord_guild_id", "Discord guild (server) ID", "")]
        public static string DISCORD_GUILD_ID;

        [ServerProperty("blackthorn", "discord_support_channel_ids", "Comma-separated Discord channel IDs for automatic install-help replies. Empty means all channels in discord_guild_id.", "")]
        public static string DISCORD_SUPPORT_CHANNEL_IDS;

        [ServerProperty("blackthorn", "discord_group_planner_enabled", "Enable the shared /btgrp Discord group planner in discord_guild_id", false)]
        public static bool DISCORD_GROUP_PLANNER_ENABLED;
        
        // Server property for Discord bot token
        [ServerProperty("blackthorn", "discord_bot_token", "Discord bot token for API access", "")]
        public static string DISCORD_BOT_TOKEN;

        // Server property for the separate Discord notification bot token
        [ServerProperty("blackthorn", "discord_notification_bot_token", "Discord bot token for notification delivery and notification slash commands", "")]
        public static string DISCORD_NOTIFICATION_BOT_TOKEN;

        [ServerProperty("blackthorn", "discord_notification_emoji_albion_id", "Discord application emoji ID for albioncup", "1567830388758286437")]
        public static string DISCORD_NOTIFICATION_EMOJI_ALBION_ID;

        [ServerProperty("blackthorn", "discord_notification_emoji_hibernia_id", "Discord application emoji ID for hiberniatree", "1567830390712832000")]
        public static string DISCORD_NOTIFICATION_EMOJI_HIBERNIA_ID;

        [ServerProperty("blackthorn", "discord_notification_emoji_midgard_id", "Discord application emoji ID for midgardhammer", "1567830392084369599")]
        public static string DISCORD_NOTIFICATION_EMOJI_MIDGARD_ID;

        [ServerProperty("blackthorn", "discord_appeals_channel_id", "Discord channel ID for new in-game appeal notifications", "1400862796597690541")]
        public static string DISCORD_APPEALS_CHANNEL_ID;

        // Server property for Discord patch notes sync
        [ServerProperty("blackthorn", "discord_patch_notes_enabled", "Enable reading /notes text from Discord", true)]
        public static bool DISCORD_PATCH_NOTES_ENABLED;

        [ServerProperty("blackthorn", "discord_patch_notes_channel_id", "Discord channel ID to read patch notes from. If empty, the server will look for discord_patch_notes_channel_name in discord_guild_id.", "")]
        public static string DISCORD_PATCH_NOTES_CHANNEL_ID;

        [ServerProperty("blackthorn", "discord_patch_notes_channel_name", "Discord channel name to read patch notes from when discord_patch_notes_channel_id is empty.", "patch-notes")]
        public static string DISCORD_PATCH_NOTES_CHANNEL_NAME;

        [ServerProperty("blackthorn", "discord_patch_notes_message_limit", "Number of recent Discord patch note messages to read. Discord allows 1 to 100.", 100)]
        public static int DISCORD_PATCH_NOTES_MESSAGE_LIMIT;

        // Server property for Blackthorn Charplaner Link
        [ServerProperty("blackthorn", "blackthorn_charplaner_link", "Blackthorn Charplaner Link for Discord Command", "https://blackthorn-daoc.com/class")]
        public static string BLACKTHORN_CHARPLANER_LINK;

        // Server property for Blackthorn Wiki Link
        [ServerProperty("blackthorn", "blackthorn_wiki_link", "Blackthorn Wiki Link for Discord Command", "https://blackthorn-daoc.com/wiki")]
        public static string BLACKTHORN_WIKI_LINK;

        // Server property for Blackthorn Homepage Link
        [ServerProperty("blackthorn", "blackthorn_homepage_link", "Blackthorn Homepage Link for Discord Command", "https://blackthorn-daoc.com")]
        public static string BLACKTHORN_HOMEPAGE_LINK;

        // Server property for Blackthorn How to Connect Link
        [ServerProperty("blackthorn", "blackthorn_connect_link", "Blackthorn How to Connect Link for Discord Command", "https://bt.camelot.sk/install.html")]
        public static string BLACKTHORN_CONNECT_LINK;

        // Server property for Blackthorn Mega Download Link
        [ServerProperty("blackthorn", "blackthorn_megadownload_link", "Mega Download Link of Game Installation for Discord Command", "https://mega.nz/file/0asAVKqB#v71ocxOcvdtfMMh3On0iR_xWrb0NlyeBkkl6rPZCLvs")]
        public static string BLACKTHORN_MEGADOWNLOAD_LINK;

        // Server property for Blackthorn Mediafire Download Link
        [ServerProperty("blackthorn", "blackthorn_mediadownload_link", "Mediafire Download Link of Game Installation for Discord Command", "https://www.mediafire.com/file/a2pghpjc17az1pf/btdaoc.zip/file")]
        public static string BLACKTHORN_MEDIADOWNLOAD_LINK;

        // Server property for Blackthorn Launcher Download Link
        [ServerProperty("blackthorn", "blackthorn_launcherdownload_link", "Blackthorn Launcher Download Link of Game Installation for Discord Command", "https://blackthorn-daoc.com/launcher")]
        public static string BLACKTHORN_LAUNCHERDOWNLOAD_LINK;

        // Server property for Blackthorn Net 8.0 Download Link for Launcher
        [ServerProperty("blackthorn", "blackthorn_net8.0_link", "Net 8.0 Desktop Runtime Download Link for Launcher Installation for Discord Command", "https://dotnet.microsoft.com/en-us/download/dotnet/thank-you/runtime-desktop-8.0.16-windows-x64-installer")]
        public static string BLACKTHORN_NET8_DOWNLOAD_LINK;

        // Wiki Links for Discord !wiki Command
        [ServerProperty("blackthorn", "blackthorn_ui_wiki_link", "Blackthorn UI & Features Wiki Link for Discord Command", "https://blackthorn-daoc.com/wiki/blackthorn-ui")]
        public static string BLACKTHORN_UI_WIKI_LINK;

        [ServerProperty("blackthorn", "blackthorn_realm_standing_wiki_link", "Realm Standing System Wiki Link for Discord Command", "https://blackthorn-daoc.com/wiki/realm-standing")]
        public static string BLACKTHORN_REALM_STANDING_WIKI_LINK;

        [ServerProperty("blackthorn", "blackthorn_crafting_wiki_link", "Crafting & Enhancing Wiki Link for Discord Command", "https://blackthorn-daoc.com/wiki/crafting-enhancing")]
        public static string BLACKTHORN_CRAFTING_WIKI_LINK;

        [ServerProperty("blackthorn", "blackthorn_rvr_wiki_link", "RvR Systems & Keep Reforging Wiki Link for Discord Command", "https://blackthorn-daoc.com/wiki/keep-reforging-resource-collection")]
        public static string BLACKTHORN_RVR_WIKI_LINK;


        [ServerProperty("blackthorn", "blackthorn_port_loadtest_wizzies", "Should we teleport the load test wizzies around?", false)]
        public static bool BLACKTHORN_PORT_LOADTEST_WIZZIES;

        // Server property for Discord Commands Channel ID - restrict commands to specific channel
        [ServerProperty("blackthorn", "discord_commands_channel_id", "Discord channel ID where commands are allowed (empty = allow in all channels)", "")]
        public static string DISCORD_COMMANDS_CHANNEL_ID;

        [ServerProperty("discord", "DISCORD_APPEAL_SUMMARY_INTERVAL", "Interval in minutes for Discord appeal summaries.", 30)]
        public static int DISCORD_APPEAL_SUMMARY_INTERVAL;

        [ServerProperty("blackthorn", "realm_standing_enabled", "Enable the realm standing system, its rank bonuses and its realm restrictions.", true)]
        public static bool REALM_STANDING_ENABLED;

        [ServerProperty("blackthorn", "realm_standing_staff_only", "Restrict realm standing to accounts of priv level 8 (GM) or higher. Everyone else cannot open the window, use the commands, or earn points.", true)]
        public static bool REALM_STANDING_STAFF_ONLY;

        [ServerProperty("blackthorn", "realm_standing_announce_points", "Send the player a message every time they earn realm standing points.", true)]
        public static bool REALM_STANDING_ANNOUNCE_POINTS;

        [ServerProperty("blackthorn", "realm_standing_daily_cap", "Maximum standing points that can reach the standing score when a day is closed. Anything above it goes to overflow.", 10)]
        public static int REALM_STANDING_DAILY_CAP;

        [ServerProperty("blackthorn", "realm_standing_rollover_hour", "Local hour of day (0-23) at which the standing day closes and points are applied.", 2)]
        public static int REALM_STANDING_ROLLOVER_HOUR;

        [ServerProperty("blackthorn", "realm_standing_rollover_utc_offset_hours", "Fixed UTC offset in hours used to resolve the rollover hour. -5 is US Eastern with no daylight saving.", -5)]
        public static int REALM_STANDING_ROLLOVER_UTC_OFFSET_HOURS;

        [ServerProperty("blackthorn", "realm_standing_qualify_days", "How many earning days in a row for the same realm are needed before points start reaching the standing score.", 3)]
        public static int REALM_STANDING_QUALIFY_DAYS;

        [ServerProperty("blackthorn", "realm_standing_unsworn_max_rank", "Highest standing rank an account can reach in a realm it has not sworn loyalty to.", 4)]
        public static int REALM_STANDING_UNSWORN_MAX_RANK;

        [ServerProperty("blackthorn", "realm_standing_max_rank", "Highest standing rank an account can reach in the realm it is sworn to.", 8)]
        public static int REALM_STANDING_MAX_RANK;

        [ServerProperty("blackthorn", "realm_standing_reswear_cooldown_days", "Days after forsaking an oath before a new oath may be sworn.", 30)]
        public static int REALM_STANDING_RESWEAR_COOLDOWN_DAYS;

        [ServerProperty("blackthorn", "realm_standing_mode_cooldown_days", "Days after moving between neutral and flexible standing, or after forsaking an oath, before the standing may be changed again.", 7)]
        public static int REALM_STANDING_MODE_COOLDOWN_DAYS;

        [ServerProperty("blackthorn", "realm_standing_flexible_rvr_timer_minutes", "Minutes a flexible standing account waits before entering RvR in a realm it was not last playing. Replaces realm_switch_rvr_timer_minutes for those accounts.", 5)]
        public static int REALM_STANDING_FLEXIBLE_RVR_TIMER_MINUTES;

        [ServerProperty("blackthorn", "realm_standing_device_conflict_grace_minutes", "Minutes a machine may play a realm it is not sworn to before the conflicting oaths are forsaken.", 15)]
        public static int REALM_STANDING_DEVICE_CONFLICT_GRACE_MINUTES;

        // BTChat uses launcher/game realtime relay paths that still need targeted load and latency testing.
        // Keep this disabled by default until performance has been validated under realistic player concurrency.
        [ServerProperty("blackthorn", "enable_btchat", "Enable BTChat launcher relay features after performance testing.", false)]
        public static bool ENABLE_BTCHAT;

        [ServerProperty("blackthorn", "launcher_debug_logging", "Enable verbose launcher command and SignalR routing debug logging.", false)]
        public static bool LAUNCHER_DEBUG_LOGGING;

        [ServerProperty("blackthorn", "enable_keep_reforge", "Enable Keep Reforge item stat rewriting, local resource gathering, and keep forge orders.", false)]
        public static bool ENABLE_KEEP_REFORGE;

        [ServerProperty("blackthorn", "keep_reforge_resource_nodes_per_zone", "Target number of keep reforge frontier resource nodes to maintain in each frontier zone.", 4)]
        public static int KEEP_REFORGE_RESOURCE_NODES_PER_ZONE;

        [ServerProperty("blackthorn", "keep_reforge_resource_nodes_per_active_zone", "Target number of keep reforge frontier resource nodes to maintain in active frontier zones.", 12)]
        public static int KEEP_REFORGE_RESOURCE_NODES_PER_ACTIVE_ZONE;

        [ServerProperty("blackthorn", "keep_reforge_resource_node_maintenance_minutes", "How often to reconcile keep reforge frontier resource node counts. 0 disables periodic reconciliation after startup.", 15)]
        public static int KEEP_REFORGE_RESOURCE_NODE_MAINTENANCE_MINUTES;

        // The maximum number of minutes it will take an RA to cooldown, even if the player is offline.
        [ServerProperty("blackthorn", "ra_cooldown_max", "The maximum number of minutes it will take an RA to cooldown, even if the player is offline.", 240)]
        public static int RA_COOLDOWN_MAX;

        // Number of milliseconds between power regen ticks, out of combat, standing
        [ServerProperty("blackthorn", "power_regen_timer", "Number of milliseconds between power regen ticks, out of combat, standing", (ushort)6000)]
        public static ushort POWER_REGEN_TIMER;

        // Number of milliseconds between power regen ticks, in combat
        [ServerProperty("blackthorn", "power_regen_timer_combat", "Number of milliseconds between power regen ticks, in combat, standing", (ushort)10000)]
        public static ushort POWER_REGEN_TIMER_COMBAT;

        [ServerProperty("blackthorn", "feature_echoes", "Enable echo camps and their associated world scans, spawns, and broadcasts.", false)]
        public static bool FEATURE_ECHOES;

        [ServerProperty("blackthorn", "objective_alert_global_cooldown_seconds", "How often should mobs tell the player about quests in the zone.", 30)]
        public static int OBJECTIVE_ALERT_GLOBAL_COOLDOWN_SECONDS;


        #region ENHANCEMENT
        [ServerProperty("enhancement", "util_item_level_factor", "When adding a stat from enhancement, how much util should be considered the max by multiplying this by the item's level.", 0.5)]
        public static double UTIL_ITEM_LEVEL_FACTOR;

        [ServerProperty("enhancement", "max_util_after_enhancement", "The cap util an item that was SCed and then Enhanced can reach.", 55)]
        public static int MAX_UTIL_AFTER_ENHANCEMENT;

        [ServerProperty("enhancement", "min_multiplier_of_remaining_util", "If there is X util open on an item, what is the minimum multiplier of that for the lower range. This is converted into a percent.", 50)]
        public static int MIN_MULTIPLIER_OF_REMAINING_UTIL;

        [ServerProperty("enhancement", "percent_chance_for_regular_stat", "The percentage chance that enhancing will add a regular stat, instead of skills and resists.", 60)]
        public static int PERCENT_CHANCE_FOR_REGULAR_STAT;

        [ServerProperty("enhancement", "enhance_item_level_max", "The highest level an enhanced item can reach. Items at this level cannot be enhanced.", 49)]
        public static int ENHANCE_ITEM_LEVEL_MAX;

        [ServerProperty("enhancement", "enhance_chance_for_mp", "The chance at each quality increase after 99 to actually get to 100%", 2)]
        public static int ENHANCE_CHANCE_FOR_MP;

        [ServerProperty("enhancement", "enhance_max_level_difference", "How much higher an item can be from the player's level and still be enhanced.", 10)]
        public static int ENHANCE_MAX_LEVEL_DIFFERENCE;

        [ServerProperty("enhancement", "enhance_skill_gap", "How close the player's tradeskill must be to the requirement. Is ignored if enhance_no_skill_requirement is true.", 300)]
        public static int ENHANCE_SKILL_GAP;

        [ServerProperty("enhancement", "enhance_no_skill_requirement", "If true, the player does not need any skill requirement to enhance their own items.", false)]
        public static bool ENHANCE_NO_SKILL_REQUIREMENT;

        [ServerProperty("enhancement", "enhance_difference_to_earn_skillups", "Multiply this number by the item level, as long as the enhancer's skill is less than that, they will get a skillup", 24.0)]
        public static double ENHANCE_DIFFERENCE_TO_EARN_SKILLUPS;
        #endregion

        #region RANDOM OBJECT GENERATION

        [ServerProperty("atlas_rog", "rog_toa_item_chance", "chance of generating an object with TOA stats (in %)", 0)]
		public static int ROG_TOA_ITEM_CHANCE;
		
		[ServerProperty("atlas_rog", "rog_armor_weight", "chance of armor being included in the roll (in %)", 50)]
		public static int ROG_ARMOR_WEIGHT;

		[ServerProperty("atlas_rog", "rog_magical_weight", "chance of jewelry/magical being included in the roll (in %)", 40)]
		public static int ROG_MAGICAL_WEIGHT;

		[ServerProperty("atlas_rog", "rog_weapon_weight", "chance of weapons being included in the roll (in %)", 40)]
		public static int ROG_WEAPON_WEIGHT;

		[ServerProperty("atlas_rog", "rog_starting_qual", "base item quality (in %)", 95)]
		public static int ROG_STARTING_QUAL;

		[ServerProperty("atlas_rog", "rog_cap_qual", "max item quality (in %)", 99)]
		public static int ROG_CAP_QUAL;

		//don't put this above 35-45 or you will get way too many
		[ServerProperty("atlas_rog", "rog_toa_stat_weight", "toa specific stat weight (in %)", 0)]
		public static int ROG_TOA_STAT_WEIGHT;

		[ServerProperty("atlas_rog", "rog_item_stat_weight", "stat bonus (str, con, dex, etc) weight (in %)", 45)]
		public static int ROG_ITEM_STAT_WEIGHT;

		[ServerProperty("atlas_rog", "rog_item_resist_weight", "resist bonus (body, matter, etc) weight (in %)", 48)]
		public static int ROG_ITEM_RESIST_WEIGHT;

		[ServerProperty("atlas_rog", "rog_item_skill_weight", "skill bonus (Celtic Spear, Dual Wield, etc) weight (in %)", 25)]
		public static int ROG_ITEM_SKILL_WEIGHT;

		[ServerProperty("atlas_rog", "rog_item_allskill_weight", "all skills bonus weight (in %)", 0)]
		public static int ROG_STAT_ALLSKILL_WEIGHT;

		[ServerProperty("atlas_rog", "rog_magical_item_offset", "base chance to get a magical RoG item (in %) [Level*2 is added to get final value]", 60)]
		public static int ROG_MAGICAL_ITEM_OFFSET;

		[ServerProperty("atlas_rog", "rog_use_weighted_generation", "toggle weighted rolls vs. simple generation", false)]
		public static bool ROG_USE_WEIGHTED_GENERATION;

        [ServerProperty("atlas_rog", "rog_use_player_spec", "whether or not to use player spec in determining item types for orbs", true)]
        public static bool ROG_USE_PLAYER_SPEC;

        [ServerProperty("atlas_rog", "rog_use_player_spec_min", "the minimum spec a player must have to consider an item type", 2)]
        public static int ROG_PLAYER_SPEC_MINIMUM;

        [ServerProperty("atlas_rog", "group_boss_rog_chance", "chance for a group boss to drop an endgame ROG (in %)", 1.0)]
        public static double GROUP_BOSS_ROG_CHANCE;

        [ServerProperty("atlas_rog", "fz50_unnamed_rog_chance", "chance for an unnamed level 50+ frontier mob to drop an endgame ROG (in %)", 1.0)]
        public static double FZ50_UNNAMED_ROG_CHANCE;

        [ServerProperty("atlas_rog", "fz50_named_rog_chance", "chance for a named level 50+ frontier mob to drop an endgame ROG (in %)", 1.0)]
        public static double FZ50_NAMED_ROG_CHANCE;

        [ServerProperty("atlas_rog", "fz_boss_rog_chance", "chance for a frontier epic boss to drop an endgame ROG (in %)", 1.0)]
        public static double FZ_BOSS_ROG_CHANCE;

        [ServerProperty("atlas_rog", "df_prince_rog_chance", "chance for a Darkness Falls prince to drop an endgame ROG (in %)", 1.0)]
        public static double DF_PRINCE_ROG_CHANCE;

        [ServerProperty("atlas_rog", "legion_dragon_rog_chance", "chance for Legion or a dragon to drop an endgame ROG (in %)", 1.0)]
        public static double LEGION_DRAGON_ROG_CHANCE;

        [ServerProperty("atlas_rog", "kings_order_rog_chance", "chance for a King's Order mob to drop an endgame ROG (in %)", 1.0)]
        public static double KINGS_ORDER_ROG_CHANCE;

        #endregion

        #region CONTROLS_AUTOMATION

        [ServerProperty("controls_automation", "auto_select_opening_style", "Automatically perform the opening style of the currently selected style if conditions are not met (recursive).", false)]
		public static bool AUTO_SELECT_OPENING_STYLE;

		[ServerProperty("controls_automation", "allow_auto_backup_styles", "Allow players to set a style to be used automatically with /backupstyle.", false)]
		public static bool ALLOW_AUTO_BACKUP_STYLES;

		[ServerProperty("controls_automation", "allow_non_anytime_backup_styles", "If /backupstyle is enabled, can players set a non-anytime style as their backup?", false)] 
		public static bool ALLOW_NON_ANYTIME_BACKUP_STYLES;

        [ServerProperty("controls_automation", "allow_spell_sequences", "Allow players to chain spells with /doublebind.", false)]
        public static bool ALLOW_SPELL_SEQUENCES;

        [ServerProperty("controls_automation", "clear_spell_sequences_on_respec", "If true, cast sequences will be automatically cleared whenever the player respecs.", false)]
        public static bool CLEAR_SPELL_SEQUENCES_ON_RESPEC;

        #endregion

        #region AUTOMATION
        [ServerProperty("automation", "auto_start_game_path", "Enter the path to your game dll to automatically start the client upon server load.", "")]
        public static string AUTO_START_GAME_PATH;

        [ServerProperty("automation", "auto_start_game_username", "Enter the username to your account to automatically start the client upon server load.", "")]
        public static string AUTO_START_GAME_USERNAME;

        [ServerProperty("automation", "auto_start_game_password", "Enter the password to your account to automatically start the client upon server load.", "")]
        public static string AUTO_START_GAME_PASSWORD;
        #endregion AUTOMATION

        #region EVENTS
        [ServerProperty("events", "i50_event_active", "Enable the i50 event - all players will auto-spawn at i50 GLOCs with i50 mode enabled", false)]
        public static bool I50_EVENT_ACTIVE;
        #endregion EVENTS

        public static IDictionary<string, object> AllCurrentProperties { get; private set; }

		/// <summary>
		/// Get a Dictionary that tracks all Properties by Key String
		/// Returns the ServerPropertyAttribute, the Static Field with current Value, and the according DataObject
		/// Create a default dataObject if value wasn't found in Database
		/// </summary>
		public static IDictionary<string, Tuple<ServerPropertyAttribute, FieldInfo, DbServerProperty>> AllDomainProperties
		{
			get
			{
				var result = new Dictionary<string, Tuple<ServerPropertyAttribute, FieldInfo, DbServerProperty>>();
				var allProperties = GameServer.Database.SelectAllObjects<DbServerProperty>();
				
				foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
				{
					foreach (Type type in asm.GetTypes())
					{
						foreach (FieldInfo fld in type.GetFields())
						{
							// Properties are Static
							if (!fld.IsStatic)
								continue;
							
							// Properties shoud contain a property attribute
							object[] attribs = fld.GetCustomAttributes(typeof(ServerPropertyAttribute), false);
							if (attribs.Length == 0)
								continue;
							
							ServerPropertyAttribute att = (ServerPropertyAttribute)attribs[0];
                            
							DbServerProperty serverProp = allProperties.Where(p => p.Key.Equals(att.Key, StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
							
							if (serverProp == null)
							{
								// Init DB Object
								serverProp = new DbServerProperty();
								serverProp.Category = att.Category;
								serverProp.Key = att.Key;
								serverProp.Description = att.Description;
								serverProp.DefaultValue = FormatServerPropertyValue(att.DefaultValue, att.Separator);
								serverProp.Value = serverProp.DefaultValue;
							}
							
							result[att.Key] = new Tuple<ServerPropertyAttribute, FieldInfo, DbServerProperty>(att, fld, serverProp);
						}
					}
				}

				return result;
			}
		}
		
        /// <summary>
        /// This method loads the property from the database and returns
        /// the value of the property as strongly typed object based on the
        /// type of the default value
        /// </summary>
        /// <param name="attrib">The attribute</param>
        /// <returns>The real property value</returns>
        public static void Load(ServerPropertyAttribute attrib, FieldInfo field, DbServerProperty prop)
		{
			string key = attrib.Key;
			
			// Not Added to database...
			if (!prop.IsPersisted)
			{
				GameServer.Database.AddObject(prop);

				if (log.IsDebugEnabled)
					log.DebugFormat("Cannot find server property {0} creating it", key);
			}
			
			if (log.IsDebugEnabled)
				log.DebugFormat("Loading {0} Value is {1}", key, prop.Value);
			
			try
			{
				if (field.IsInitOnly && log.IsWarnEnabled)
					log.WarnFormat("Property {0} is ReadOnly, Value won't be changed - {1} !", key, field.GetValue(null));

				field.SetValue(null, ConvertPropertyValue(prop.Value, attrib, field));
			}
			catch (Exception e)
			{
				if (log.IsErrorEnabled)
				{
					log.ErrorFormat("Exception in ServerProperties Load: {0}", e);
					log.ErrorFormat("Trying to load {0} value is {1}", key, prop.Value);
				}
			}
		}

		/// <summary>
		/// Refreshes the server properties from the DB
		/// </summary>
		public static void Refresh()
		{
			if (log.IsInfoEnabled)
				log.Info("Refreshing server properties...");

			InitProperties();
		}

		/// <summary>
		/// Updates a single server property in-memory and persists it to the database.
		/// </summary>
		public static bool TrySetPropertyValue(string key, object value)
		{
			if (string.IsNullOrWhiteSpace(key))
			{
				return false;
			}

			if (!AllDomainProperties.TryGetValue(key, out Tuple<ServerPropertyAttribute, FieldInfo, DbServerProperty> tuple))
			{
				return false;
			}

			ServerPropertyAttribute attrib = tuple.Item1;
			FieldInfo field = tuple.Item2;
			DbServerProperty prop = tuple.Item3;

			try
			{
				object convertedValue = ConvertPropertyValue(value, attrib, field);
				prop.Value = FormatServerPropertyValue(convertedValue, attrib.Separator);

				if (!prop.IsPersisted)
					GameServer.Database.AddObject(prop);
				else
					GameServer.Database.SaveObject(prop);

				field.SetValue(null, convertedValue);

				if (AllCurrentProperties != null)
				{
					AllCurrentProperties[key] = field.GetValue(null);
				}

				return true;
			}
			catch (Exception ex)
			{
				if (log.IsErrorEnabled)
					log.Error($"Failed to update server property {key}", ex);

				return false;
			}
		}

		/// <summary>
		/// Culture used for every property conversion, so that "1.0" is always a
		/// double regardless of the culture the server happens to run under.
		/// </summary>
		private static readonly IFormatProvider PROPERTY_PROVIDER = new CultureInfo("en-US", false).NumberFormat;

		/// <summary>
		/// Converts a raw (database) property value to the type of the backing field.
		/// Array fields are supported natively: the stored string is split on the
		/// attribute separator (a comma unless overriden) and each element is
		/// converted to the array's element type.
		/// </summary>
		private static object ConvertPropertyValue(object value, ServerPropertyAttribute attrib, FieldInfo field)
		{
			Type targetType = field.FieldType;

			try
			{
				return ConvertToType(value, targetType, attrib.Separator);
			}
			catch (Exception)
			{
				// Fall back to the legacy behaviour (convert to the default value's type
				// and let reflection widen it) so that a field/default type mismatch keeps
				// loading the way it used to.
				Type defaultType = attrib.DefaultValue?.GetType();

				if (defaultType == null || defaultType == targetType)
					throw;

				return Convert.ChangeType(value, defaultType, PROPERTY_PROVIDER);
			}
		}

		private static object ConvertToType(object value, Type targetType, string separator)
		{
			if (targetType.IsInstanceOfType(value))
				return value;

			if (targetType.IsArray)
			{
				Type elementType = targetType.GetElementType();
				string raw = value == null ? string.Empty : FormatServerPropertyValue(value);

				if (string.IsNullOrWhiteSpace(raw))
					return Array.CreateInstance(elementType, 0);

				string[] parts = raw.Split([string.IsNullOrEmpty(separator) ? "," : separator], StringSplitOptions.None);
				Array result = Array.CreateInstance(elementType, parts.Length);

				for (int i = 0; i < parts.Length; i++)
					result.SetValue(ConvertToType(parts[i].Trim(), elementType, separator), i);

				return result;
			}

			if (targetType == typeof(string))
				return value == null ? string.Empty : FormatServerPropertyValue(value);

			return Convert.ChangeType(value, targetType, PROPERTY_PROVIDER);
		}

		private static string FormatServerPropertyValue(object value)
		{
			return FormatServerPropertyValue(value, ",");
		}

		private static string FormatServerPropertyValue(object value, string separator)
		{
			if (value == null)
			{
				return string.Empty;
			}

			if (value is double d)
			{
				return d.ToString(PROPERTY_PROVIDER);
			}

			if (value is float f)
			{
				return f.ToString(PROPERTY_PROVIDER);
			}

			if (value is string s)
			{
				return s;
			}

			if (value is Array array)
			{
				string[] parts = new string[array.Length];

				for (int i = 0; i < array.Length; i++)
					parts[i] = FormatServerPropertyValue(array.GetValue(i), separator);

				return string.Join(string.IsNullOrEmpty(separator) ? "," : separator, parts);
			}

			return value.ToString();
		}

		/// <summary>
		/// Irreversibly removes rogue properties from the Database.
		/// </summary>
		public static void CleanUpDatabase()
		{
			IList<DbServerProperty> dbProperties = GameServer.Database.SelectAllObjects<DbServerProperty>();
			List<string> properties = [];

			foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
			{
				foreach (Type type in assembly.GetTypes())
				{
					foreach (FieldInfo field in type.GetFields())
					{
						// Properties are static.
						if (!field.IsStatic)
							continue;

						// Properties should contain a property attribute.
						object[] attributes = field.GetCustomAttributes(typeof(ServerPropertyAttribute), false);

						if (attributes.Length == 0)
							continue;

						properties.Add(((ServerPropertyAttribute) attributes[0]).Key);
					}
				}
			}

			foreach (DbServerProperty dbProperty in dbProperties)
			{
				if (properties.Contains(dbProperty.Key))
					continue;

				try
				{
					GameServer.Database.DeleteObject(dbProperty);

					if (log.IsInfoEnabled)
						log.Info($"Removed rogue property: {dbProperty.Key} ({dbProperty.Value}).");
				}
				catch
				{
					if (log.IsErrorEnabled)
						log.Error($"Couldn't remove rogue property: {dbProperty.Key} ({dbProperty.Value}).");
				}
			}
		}
	}
}

