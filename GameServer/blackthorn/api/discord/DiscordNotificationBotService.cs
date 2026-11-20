using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;
using DOL.GS.Scripts;
using DOL.GS.Services;

namespace DOL.GS
{
    /// <summary>
    /// Dedicated Discord bot for notification routing and its administrative slash commands.
    /// This client subscribes to messages only for official-server install-help replies.
    /// </summary>
    public static class DiscordNotificationBotService
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(
            typeof(DiscordNotificationBotService));
        private static readonly SemaphoreSlim LifecycleGate = new(1, 1);
        private static readonly HttpClient DiscordRestClient = new();
        private const int MaxPendingNotificationMessages = 256;
        private const int MaxProcessedSupportMessages = 1024;
        private const int KeepCaptureMessageFlags = (1 << 15) | (1 << 2);
        private const string DiscordApiBaseUrl = "https://discord.com/api/v10";
        private const string KeepHeraldUrl = "https://herald.blackthorn-daoc.com/keeps";
        private const string PvEHeraldUrl = "https://herald.blackthorn-daoc.com/pve";
        private const string PlayerHeraldUrl = "https://herald.blackthorn-daoc.com/stats/player/";
        private const string ServerNotificationThumbnailUrl = "https://blackthorn-daoc.com/logobt.png";
        private const string DarknessFallsThumbnailUrl = "https://blackthorn-daoc.com/darknessfalls.webp?v=1";
        private const string HouseRentThumbnailUrl = "https://blackthorn-daoc.com/houserent.webp";
        private const string OfflineMessageThumbnailUrl = "https://blackthorn-daoc.com/notification.webp";
        private static readonly Color ServerNotificationColor = new(255, 193, 7);
        private static readonly Color SupportEmbedColor = new(54, 125, 196);
        private const string SupportLauncherButtonId = "blackthorn_support:launcher";
        private const string SupportAccountButtonId = "blackthorn_support:account";
        private const string SupportIngameButtonId = "blackthorn_support:ingame";

        private static DiscordSocketClient _client;
        private static int _isInitialized;
        private static CancellationTokenSource _cancellationTokenSource;
        private static Channel<NotificationWorkItem> _notificationQueue;
        private static Task _notificationWorker;
        private static long _droppedNotificationMessages;
        private static long _lastWarningTick;
        private static int _startupNotificationSent;
        private static readonly Dictionary<string, long> ProcessedEpicBossKills = new(StringComparer.Ordinal);
        private static readonly object EpicBossKillLock = new();
        private static readonly Dictionary<ushort, long> ProcessedKeepCaptures = new();
        private static readonly object KeepCaptureLock = new();
        private static readonly HashSet<ulong> ProcessedSupportMessages = new();
        private static readonly object SupportMessageLock = new();
        private const long EpicBossDuplicateWindowMilliseconds = 10000;
        private const long KeepCaptureDuplicateWindowMilliseconds = 10000;
        private static ulong _supportGuildId;
        private static HashSet<ulong> _supportChannelIds;

        private static readonly string[] SupportProblemTerms =
        {
            "error", "fehler", "failed", "failure", "problem", "issue", "crash", "crashed", "crashes",
            "exception", "cannot", "can't", "cant", "couldn't", "couldnt", "won't", "wont",
            "forgot", "lost", "invalid", "wrong", "unable", "not received",
            "doesn't", "doesnt", "missing", "stuck", "not working", "not start", "not launch", "not open",
            "black screen", "blackscreen", "startet nicht", "öffnet nicht", "oeffnet nicht", "kann nicht",
            "installationsfehler", "installationsproblem"
        };

        private static readonly string[] SupportInstallTerms =
        {
            "install", "installation", "installer", "download", "patch", "patcher", "update",
            "unzip", "extract", "installieren"
        };

        private static readonly string[] SupportStartupTerms =
        {
            "start", "startup", "launch", "launcher", "open", "connect", "client", "starten",
            "startet", "öffnet", "oeffnet"
        };

        private static readonly string[] SupportAccountTerms =
        {
            "account", "account name", "username", "password", "login", "log in", "sign in",
            "recovery", "recover", "reset", "email", "verification", "verified email", "recovery email"
        };

        private static readonly string[] SupportExplicitTerms =
        {
            "install problem", "installation problem", "install error", "installation error", "installer error",
            "launcher problem", "launcher error", "can't install", "cannot install", "couldn't install",
            "could not install", "install failed", "game won't start", "game wont start", "game can't start",
            "game cant start", "game cannot start", "game doesn't start", "game doesnt start",
            "game does not start", "game won't launch", "game wont launch", "game can't launch",
            "game cant launch", "game cannot launch", "game doesn't launch", "game doesnt launch",
            "game does not launch", "game not starting", "game not working", "game doesn't work",
            "game doesnt work", "game does not work", "not launching", "not starting", "startet nicht",
            "kann nicht starten", "kann nicht öffnen", "kann nicht oeffnen", "spiel startet nicht",
            "forgot password", "forgot my password", "forgotten password", "password reset", "reset password",
            "account recovery", "recover my account", "recover account", "lost account", "account not found",
            "account doesn't exist", "account doesnt exist", "can't log in", "cannot log in", "can't login",
            "cannot login", "can't sign in", "cannot sign in", "wrong password", "invalid password",
            "reset code", "verification code", "recovery email", "no access to my account", "no access to the email",
            "help with my account", "account help"
        };

        private sealed class NotificationWorkItem
        {
            public NotificationWorkItem(
                IReadOnlyList<string> channelIds,
                Func<SocketTextChannel, Discord.Embed> embedFactory,
                Discord.Embed embed,
                string componentsV2Payload,
                string notificationGroup)
            {
                ChannelIds = channelIds;
                EmbedFactory = embedFactory;
                Embed = embed;
                ComponentsV2Payload = componentsV2Payload;
                NotificationGroup = notificationGroup;
            }

            private NotificationWorkItem(string discordUserId, Discord.Embed embed)
            {
                DirectMessageUserId = discordUserId;
                Embed = embed;
            }

            public static NotificationWorkItem ForDirectEmbed(string discordUserId, Discord.Embed embed) =>
                new(discordUserId, embed);

            public IReadOnlyList<string> ChannelIds { get; }
            public Func<SocketTextChannel, Discord.Embed> EmbedFactory { get; }
            public Discord.Embed Embed { get; }
            public string ComponentsV2Payload { get; }
            public string NotificationGroup { get; }
            public string DirectMessageUserId { get; }
        }

        private sealed class DiscordChannelNotFoundException : Exception
        {
            public DiscordChannelNotFoundException(string channelId)
                : base($"Discord channel was not found: {channelId}")
            {
                ChannelId = channelId;
            }

            public string ChannelId { get; }
        }

        public static bool IsInitialized => Volatile.Read(ref _isInitialized) != 0;

        public static async Task Initialize()
        {
            await LifecycleGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (IsInitialized)
                    return;

                if (!DiscordRuntimeSettings.NotificationsEnabled)
                    return;

                if (string.IsNullOrEmpty(Properties.DISCORD_NOTIFICATION_BOT_TOKEN))
                {
                    Log.Warn("Discord notification bot token not configured; notification bot is disabled.");
                    return;
                }

                DiscordNotificationRoutingService.Load();
                ConfigureSupportMessageScope();
                _cancellationTokenSource = new CancellationTokenSource();

                GatewayIntents gatewayIntents = GatewayIntents.Guilds;
                if (_supportGuildId != 0)
                    gatewayIntents |= GatewayIntents.GuildMessages | GatewayIntents.MessageContent;

                var config = new DiscordSocketConfig
                {
                    GatewayIntents = gatewayIntents,
                    AlwaysDownloadUsers = false
                };

                DiscordSocketClient client = new(config);
                Volatile.Write(ref _client, client);
                client.Log += LogAsync;
                client.Ready += ReadyAsync;
                client.InteractionCreated += InteractionCreatedAsync;
                if (_supportGuildId != 0)
                    client.MessageReceived += SupportMessageReceivedAsync;

                await client.LoginAsync(TokenType.Bot, Properties.DISCORD_NOTIFICATION_BOT_TOKEN)
                    .ConfigureAwait(false);

                Channel<NotificationWorkItem> notificationQueue = CreateNotificationQueue();
                Volatile.Write(ref _notificationQueue, notificationQueue);
                CancellationToken cancellationToken = _cancellationTokenSource.Token;
                _notificationWorker = Task.Run(() => ProcessNotificationQueueAsync(
                    notificationQueue,
                    client,
                    cancellationToken));

                Volatile.Write(ref _isInitialized, 1);
                await client.StartAsync().ConfigureAwait(false);

                GameEventMgr.AddHandler(KeepEvent.KeepTaken, new DOLEventHandler(OnCapturedKeepsChanged));

                Log.Info("Discord notification bot initialized successfully.");
            }
            catch (Exception exception)
            {
                Volatile.Write(ref _isInitialized, 0);
                Interlocked.Exchange(ref _startupNotificationSent, 0);
                GameEventMgr.RemoveHandler(KeepEvent.KeepTaken, new DOLEventHandler(OnCapturedKeepsChanged));
                await StopNotificationDeliveryAsync().ConfigureAwait(false);

                DiscordSocketClient failedClient = Interlocked.Exchange(ref _client, null);
                if (failedClient != null)
                {
                    try
                    {
                        await failedClient.StopAsync().ConfigureAwait(false);
                    }
                    catch (Exception stopException)
                    {
                        Log.Warn($"Error stopping failed Discord notification bot: {stopException.Message}");
                    }

                    failedClient.Dispose();
                }

                Log.Error($"Error initializing Discord notification bot: {exception.Message}", exception);
            }
            finally
            {
                LifecycleGate.Release();
            }
        }

        public static bool TrySendNotificationMessage(
            string notificationGroup,
            string text,
            eRealm realm,
            string subject,
            string thumbnailUrl = null,
            Color? colorOverride = null)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled || !IsInitialized)
                return false;

            IReadOnlyList<string> channelIds = DiscordNotificationRoutingService.GetChannelIds(
                notificationGroup,
                realm);
            if (channelIds.Count == 0)
                return false;

            bool isServerNotification = string.Equals(
                notificationGroup,
                DiscordNotificationRoutingService.ServerGroup,
                StringComparison.OrdinalIgnoreCase);
            if (isServerNotification)
            {
                // Server messages always use the same visual identity regardless of
                // which caller produced them.
                thumbnailUrl = ServerNotificationThumbnailUrl;
                colorOverride = ServerNotificationColor;
            }

            var (_, realmColor) = GetRealmNameAndColor((int)realm);
            EmbedBuilder embedBuilder = new EmbedBuilder()
                .WithAuthor(subject ?? "RvR")
                .WithColor(colorOverride ?? realmColor)
                .WithDescription(text);

            if (!string.IsNullOrWhiteSpace(thumbnailUrl))
                embedBuilder.WithThumbnailUrl(thumbnailUrl);

            return TryQueueEmbed(channelIds, embedBuilder.Build(), notificationGroup);
        }

        /// <summary>
        /// Queues a silent house-rent direct message through the dedicated
        /// notification bot. The caller decides who is eligible to receive it.
        /// </summary>
        public static bool TrySendHouseRentReminder(
            string discordUserId,
            bool guildHouse,
            int houseNumber,
            eRealm realm,
            string areaName,
            TimeSpan timeRemaining)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled ||
                !IsInitialized ||
                Volatile.Read(ref _client) == null ||
                string.IsNullOrWhiteSpace(discordUserId) ||
                !ulong.TryParse(discordUserId, out _))
                return false;

            string realmName = GetRealmNameAndColor((int)realm).Name;
            Color realmColor = GetKeepCaptureRealmColor(realm);
            string safeAreaName = EscapeDiscordMarkdown(
                string.IsNullOrWhiteSpace(areaName) ? "Unknown area" : areaName);
            string safeRealmName = EscapeDiscordMarkdown(realmName);
            string houseType = guildHouse ? "Guild House" : "Personal House";
            (long days, long hours, long minutes) = FormatRentTimeRemaining(timeRemaining);
            long repossessionAt = DateTimeOffset.UtcNow.Add(timeRemaining).ToUnixTimeSeconds();
            string description =
                $"The {(guildHouse ? "guild " : string.Empty)}house **{houseNumber}** " +
                $"in **{safeRealmName}**/{safeAreaName} has **{days}** days " +
                $"**{hours}** hours **{minutes}** minutes left before you have to pay or lose your house. " +
                "Your house will be repossessed if the rent is not paid.";

            Discord.Embed embed = new EmbedBuilder()
                .WithTitle($"{houseType} rent is due!")
                .WithDescription(description)
                .WithColor(realmColor)
                .WithThumbnailUrl(HouseRentThumbnailUrl)
                .AddField("When", $"<t:{repossessionAt}:F>", false)
                .Build();

            return TryQueueDirectEmbed(discordUserId, embed);
        }

        /// <summary>
        /// Queues a silent direct message for an offline in-game private message.
        /// The in-game pending message remains the delivery source of truth if
        /// the Discord notification cannot be delivered.
        /// </summary>
        public static bool TrySendOfflinePrivateMessageNotification(
            string discordUserId,
            eRealm realm,
            string senderName,
            string message)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled ||
                !IsInitialized ||
                Volatile.Read(ref _client) == null ||
                string.IsNullOrWhiteSpace(discordUserId) ||
                !ulong.TryParse(discordUserId, out _) ||
                string.IsNullOrWhiteSpace(senderName) ||
                string.IsNullOrWhiteSpace(message))
                return false;

            string safeSenderName = EscapeDiscordMarkdown(senderName);
            string safeMessage = FormatOfflineMessageQuote(message);
            long sentAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Discord.Embed embed = new EmbedBuilder()
                .WithTitle("New in-game message")
                .WithDescription(
                    $"You received a private message from **{safeSenderName}** while you were offline.")
                .WithColor(GetKeepCaptureRealmColor(realm))
                .WithThumbnailUrl(OfflineMessageThumbnailUrl)
                .AddField("Message", safeMessage, false)
                .AddField("When", $"<t:{sentAt}:R>", false)
                .Build();

            return TryQueueDirectEmbed(discordUserId, embed);
        }

        /// <summary>
        /// Queues a silent craft-order direct message through the dedicated notification bot.
        /// The caller is responsible for resolving the linked game account.
        /// </summary>
        public static bool TrySendCraftOrderNotification(
            string discordUserId,
            eRealm realm,
            string message)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled ||
                !IsInitialized ||
                Volatile.Read(ref _client) == null ||
                string.IsNullOrWhiteSpace(discordUserId) ||
                !ulong.TryParse(discordUserId, out _) ||
                string.IsNullOrWhiteSpace(message))
                return false;

            const string craftOrderPrefix = "[Craft Orders]";
            if (message.StartsWith(craftOrderPrefix, StringComparison.OrdinalIgnoreCase))
                message = message[craftOrderPrefix.Length..].TrimStart();

            string safeMessage = EscapeDiscordMarkdown(message)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');
            if (safeMessage.Length > 4096)
                safeMessage = safeMessage[..4093] + "...";

            Discord.Embed embed = new EmbedBuilder()
                .WithTitle("Craft order update")
                .WithDescription(safeMessage)
                .WithColor(GetKeepCaptureRealmColor(realm))
                .Build();

            return TryQueueDirectEmbed(discordUserId, embed);
        }

        public static bool TrySendRelicGateNotification(
            eRealm templeRealm,
            eRelicType relicType,
            bool opened,
            string message)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled || !IsInitialized)
                return false;

            IReadOnlyList<string> channelIds = DiscordNotificationRoutingService.GetChannelIds(
                DiscordNotificationRoutingService.RvrGroup,
                eRealm.None);
            if (channelIds.Count == 0)
                return false;

            string templeName = GetRelicTempleName(templeRealm, relicType);
            string content =
                $"**[{EscapeDiscordMarkdown(templeName)}]({KeepHeraldUrl})**\n" +
                AddRealmEmojiToRelicGateMessage(message, templeRealm);

            string payload = BuildComponentsV2Payload(
                content,
                GetKeepCaptureRealmColor(templeRealm),
                GetRelicTempleThumbnailUrl(templeRealm),
                templeName);

            return TryQueueComponentsV2(
                channelIds,
                payload,
                DiscordNotificationRoutingService.RvrGroup);
        }

        public static bool TrySendDarknessFallsNotification(
            eRealm previousOwner,
            eRealm newOwner)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled || !IsInitialized)
                return false;

            IReadOnlyList<string> channelIds = DiscordNotificationRoutingService.GetChannelIds(
                DiscordNotificationRoutingService.PveGroup,
                eRealm.None);
            if (channelIds.Count == 0)
                return false;

            string newOwnerName = GetRealmNameAndColor((int)newOwner).Name;
            StringBuilder description = new();
            description.Append($"The forces of {newOwnerName} have gained access to Darkness Falls!");

            if (previousOwner != eRealm.None)
            {
                string previousOwnerName = GetRealmNameAndColor((int)previousOwner).Name;
                description.AppendLine();
                description.Append($"{previousOwnerName} will lose access to Darkness Falls in 15 minutes!");
            }

            EmbedBuilder embedBuilder = new EmbedBuilder()
                .WithAuthor("Darkness Falls")
                .WithColor(GetKeepCaptureRealmColor(newOwner))
                .WithDescription(description.ToString())
                .WithThumbnailUrl(DarknessFallsThumbnailUrl)
                .AddField("When", $"<t:{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}:R>", false);

            return TryQueueEmbed(
                channelIds,
                embedBuilder.Build(),
                DiscordNotificationRoutingService.PveGroup);
        }

        public static Task NotifyDragonKill(GameEpicBoss dragon, GamePlayer killer) =>
            NotifyEpicBossKill(dragon, killer);

        public static Task NotifyEpicBossKill(GameEpicBoss boss, GameObject killer)
        {
            GamePlayer killerPlayer = killer as GamePlayer;
            if (killer is GameNPC pet && pet.Brain is DOL.AI.Brain.IControlledBrain controlledBrain)
                killerPlayer = controlledBrain.GetPlayerOwner();

            return NotifyEpicBossKill(boss, killerPlayer);
        }

        public static Task NotifyEpicBossKill(GameEpicBoss boss, GamePlayer killer)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled ||
                !IsInitialized ||
                boss == null ||
                killer == null ||
                !IsSupportedEpicBoss(boss))
                return Task.CompletedTask;

            if (!TryMarkEpicBossKill(boss))
                return Task.CompletedTask;

            IReadOnlyList<string> channelIds = DiscordNotificationRoutingService.GetChannelIds(
                DiscordNotificationRoutingService.PveGroup,
                killer.Realm);
            if (channelIds.Count == 0)
            {
                LogDiscordWarning($"No Discord PvE notification channels are configured for {killer.Realm}.");
                return Task.CompletedTask;
            }

            List<GamePlayer> participants = GetEpicBossParticipants(boss, killer);
            GamePlayer leaderPlayer = ResolveKeepCaptureLeaderPlayer(killer, participants);
            string leaderName = leaderPlayer?.Name ?? "Unknown";
            bool hasLeaderLink = leaderPlayer != null && !string.IsNullOrWhiteSpace(leaderPlayer.Name);
            string location = boss.CurrentZone?.Description ?? boss.CurrentRegion?.Description ?? "Unknown location";
            long killedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long durationSeconds = GetEpicBossDurationSeconds(boss);
            string realmName = GetRealmNameAndColor((int)killer.Realm).Name;

            TryQueueEmbed(
                channelIds,
                BuildEpicBossKillEmbed(
                    boss.Name,
                    location,
                    leaderName,
                    hasLeaderLink,
                    participants.Count,
                    killer.Realm,
                    realmName,
                    GetKeepCaptureRealmColor(killer.Realm),
                    GetEpicBossThumbnailUrl(boss),
                    killedAt,
                    durationSeconds),
                DiscordNotificationRoutingService.PveGroup);
            return Task.CompletedTask;
        }

        public static Task NotifyCapturedKeep(KeepEventArgs e, GamePlayer player = null)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled ||
                !IsInitialized ||
                e?.Keep == null)
                return Task.CompletedTask;

            IReadOnlyList<string> channelIds = DiscordNotificationRoutingService.GetChannelIds(
                DiscordNotificationRoutingService.RvrGroup);
            if (channelIds.Count == 0)
                return Task.CompletedTask;

            var keep = e.Keep;
            string keepName = keep?.Name ?? "unknown keep";
            GuardLord lord = null;
            if (keep != null)
            {
                foreach (GameKeepGuard guard in keep.Guards.Values)
                {
                    if (guard is GuardLord guardLord)
                    {
                        lord = guardLord;
                        break;
                    }
                }
            }

            int playerCount = 0;
            List<GamePlayer> players = new();
            if (lord != null)
            {
                lock (lord.XpGainersLock)
                {
                    players = new List<GamePlayer>(lord.XPGainers.Count);
                    foreach (var pair in lord.XPGainers)
                    {
                        if (pair.Key is GamePlayer gamePlayer)
                            players.Add(gamePlayer);
                    }

                    playerCount = players.Count;
                }
            }

            GamePlayer leaderPlayer = ResolveKeepCaptureLeaderPlayer(player, players);
            string displayName = leaderPlayer?.Name ?? "Unknown";
            bool hasLeaderLink = leaderPlayer != null && !string.IsNullOrWhiteSpace(leaderPlayer.Name);
            eRealm keepRealm = keep?.Realm ?? eRealm.None;
            string realmName = GetRealmNameAndColor((int)keepRealm).Name;
            Color realmColor = GetKeepCaptureRealmColor(keepRealm);
            string thumbnailUrl = GetKeepCaptureThumbnailUrl(keepRealm);
            long capturedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            TryQueueEmbed(
                channelIds,
                BuildKeepCaptureEmbed(
                    keepName,
                    displayName,
                    hasLeaderLink,
                    keepRealm,
                    realmName,
                    realmColor,
                    thumbnailUrl,
                    capturedAt),
                DiscordNotificationRoutingService.RvrGroup);
            return Task.CompletedTask;
        }

        private static void OnCapturedKeepsChanged(DOLEvent e, object sender, EventArgs args)
        {
            try
            {
                if (args is not KeepEventArgs capturedArgs || capturedArgs.Keep == null)
                    return;

                // AbstractGameKeep.Reset raises a senderless KeepTaken event while the keep
                // is being reset. GuardLord raises the authoritative event immediately after
                // that with the resolved player killer; only handle the latter so the
                // duplicate guard cannot consume the event that contains the leader.
                if (sender is not GamePlayer player)
                    return;

                if (!TryMarkKeepCapture(capturedArgs.Keep.KeepID))
                    return;

                NotifyCapturedKeep(capturedArgs, player);
            }
            catch (Exception exception)
            {
                Log.Error($"Error in notification bot keep-capture handler: {exception.Message}", exception);
            }
        }

        private static bool TryMarkKeepCapture(ushort keepId)
        {
            long now = Environment.TickCount64;
            lock (KeepCaptureLock)
            {
                foreach (KeyValuePair<ushort, long> entry in ProcessedKeepCaptures)
                {
                    if (now - entry.Value >= KeepCaptureDuplicateWindowMilliseconds)
                        ProcessedKeepCaptures.Remove(entry.Key);
                }

                if (ProcessedKeepCaptures.TryGetValue(keepId, out long previousCapture) &&
                    now - previousCapture < KeepCaptureDuplicateWindowMilliseconds)
                    return false;

                ProcessedKeepCaptures[keepId] = now;
                return true;
            }
        }

        private static bool TryMarkEpicBossKill(GameEpicBoss boss)
        {
            if (string.IsNullOrWhiteSpace(boss?.InternalID))
                return true;

            long now = Environment.TickCount64;
            lock (EpicBossKillLock)
            {
                foreach (KeyValuePair<string, long> entry in ProcessedEpicBossKills)
                {
                    if (now - entry.Value >= EpicBossDuplicateWindowMilliseconds)
                        ProcessedEpicBossKills.Remove(entry.Key);
                }

                if (ProcessedEpicBossKills.TryGetValue(boss.InternalID, out long previousKill) &&
                    now - previousKill < EpicBossDuplicateWindowMilliseconds)
                    return false;

                ProcessedEpicBossKills[boss.InternalID] = now;
                return true;
            }
        }

        private static async Task ReadyAsync()
        {
            DiscordSocketClient client = Volatile.Read(ref _client);
            if (client == null)
                return;

            Log.Info($"Discord notification bot connected as {client.CurrentUser.Username}#{client.CurrentUser.Discriminator}");
            await DiscordNotificationCommands.RegisterAsync(client).ConfigureAwait(false);

            if (Interlocked.CompareExchange(ref _startupNotificationSent, 1, 0) == 0)
            {
                bool queued = TrySendNotificationMessage(
                    DiscordNotificationRoutingService.ServerGroup,
                    "Server open for connections!",
                    eRealm.None,
                    "Server");
                if (!queued)
                    Interlocked.Exchange(ref _startupNotificationSent, 0);
            }
        }

        private static async Task InteractionCreatedAsync(SocketInteraction interaction)
        {
            if (interaction is SocketMessageComponent component)
            {
                await SupportComponentClickedAsync(component).ConfigureAwait(false);
                return;
            }

            if (interaction is not SocketSlashCommand command)
                return;

            Log.Info($"Discord notification slash command received: /{command.Data.Name} guild={command.GuildId} channel={command.Channel?.Id}");
            await DiscordNotificationCommands.HandleSlashAsync(command).ConfigureAwait(false);
        }

        private static void ConfigureSupportMessageScope()
        {
            _supportGuildId = 0;
            _supportChannelIds = null;

            string configuredGuildId = Properties.DISCORD_GUILD_ID?.Trim();
            if (!ulong.TryParse(configuredGuildId, out ulong guildId) || guildId == 0)
            {
                Log.Warn("Discord install-help replies are disabled because discord_guild_id is not a valid guild ID.");
                return;
            }

            _supportGuildId = guildId;
            string configuredChannelIds = Properties.DISCORD_SUPPORT_CHANNEL_IDS;
            if (string.IsNullOrWhiteSpace(configuredChannelIds))
            {
                Log.Info($"Discord install-help replies enabled for guild {guildId} in all channels.");
                return;
            }

            var channelIds = new HashSet<ulong>();
            foreach (string configuredChannelId in configuredChannelIds.Split(
                         ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (ulong.TryParse(configuredChannelId, out ulong channelId) && channelId != 0)
                {
                    channelIds.Add(channelId);
                    continue;
                }

                Log.Warn($"Ignoring invalid Discord support channel ID '{configuredChannelId}'.");
            }

            _supportChannelIds = channelIds;
            if (channelIds.Count == 0)
            {
                Log.Warn("Discord install-help replies are disabled because discord_support_channel_ids contains no valid IDs.");
                return;
            }

            Log.Info($"Discord install-help replies enabled for guild {guildId} in {channelIds.Count} configured channel(s).");
        }

        private static async Task SupportMessageReceivedAsync(SocketMessage message)
        {
            if (!IsSupportMessage(message) || !TryClaimSupportMessage(message.Id))
                return;

            try
            {
                await message.Channel.SendMessageAsync(
                    embed: BuildInstallSupportEmbed(),
                    components: BuildInstallSupportComponents(),
                    allowedMentions: AllowedMentions.None,
                    messageReference: new MessageReference(message.Id)).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                lock (SupportMessageLock)
                    ProcessedSupportMessages.Remove(message.Id);

                Log.Warn($"Failed to send Discord install-help reply for message {message.Id}: {exception.Message}");
            }
        }

        private static async Task SupportComponentClickedAsync(SocketMessageComponent component)
        {
            if (!IsSupportComponent(component))
                return;

            string response = component.Data.CustomId switch
            {
                SupportLauncherButtonId => BuildLauncherSupportResponse(),
                SupportAccountButtonId => BuildAccountSupportResponse(),
                SupportIngameButtonId => BuildIngameSupportResponse(),
                _ => null
            };
            if (response == null)
                return;

            try
            {
                await component.RespondAsync(
                    text: response,
                    ephemeral: true,
                    allowedMentions: AllowedMentions.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                Log.Warn($"Failed to respond to Discord install-help button '{component.Data.CustomId}': {exception.Message}");
            }
        }

        private static bool IsSupportMessage(SocketMessage message)
        {
            if (!IsInitialized || message == null || message.Author == null || message.Author.IsBot)
                return false;

            if (message.Channel is not SocketGuildChannel guildChannel || guildChannel.Guild.Id != _supportGuildId)
                return false;

            HashSet<ulong> channelIds = _supportChannelIds;
            if (channelIds != null && !IsConfiguredSupportChannel(guildChannel, channelIds))
                return false;

            return IsInstallSupportRequest(message.Content);
        }

        private static bool IsConfiguredSupportChannel(SocketGuildChannel channel, HashSet<ulong> channelIds)
        {
            if (channelIds.Contains(channel.Id))
                return true;

            return channel is SocketThreadChannel threadChannel &&
                   threadChannel.ParentChannel != null &&
                   channelIds.Contains(threadChannel.ParentChannel.Id);
        }

        private static bool IsSupportComponent(SocketMessageComponent component)
        {
            if (!IsInitialized || !IsSupportButton(component.Data.CustomId) || component.GuildId != _supportGuildId)
                return false;

            if (component.Channel is not SocketGuildChannel guildChannel || guildChannel.Guild.Id != _supportGuildId)
                return false;

            HashSet<ulong> channelIds = _supportChannelIds;
            return channelIds == null || IsConfiguredSupportChannel(guildChannel, channelIds);
        }

        private static bool IsSupportButton(string customId)
        {
            return string.Equals(customId, SupportLauncherButtonId, StringComparison.Ordinal) ||
                   string.Equals(customId, SupportAccountButtonId, StringComparison.Ordinal) ||
                   string.Equals(customId, SupportIngameButtonId, StringComparison.Ordinal);
        }

        internal static bool IsInstallSupportRequest(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
                return false;

            if (ContainsAny(content, SupportExplicitTerms))
                return true;

            return ContainsAny(content, SupportProblemTerms) &&
                   (ContainsAny(content, SupportInstallTerms) ||
                    ContainsAny(content, SupportStartupTerms) ||
                    ContainsAny(content, SupportAccountTerms));
        }

        private static bool ContainsAny(string value, string[] terms)
        {
            for (int i = 0; i < terms.Length; i++)
            {
                if (value.IndexOf(terms[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        private static bool TryClaimSupportMessage(ulong messageId)
        {
            lock (SupportMessageLock)
            {
                if (ProcessedSupportMessages.Count >= MaxProcessedSupportMessages)
                    ProcessedSupportMessages.Clear();

                return ProcessedSupportMessages.Add(messageId);
            }
        }

        private static Discord.Embed BuildInstallSupportEmbed()
        {
            return new EmbedBuilder()
                .WithTitle("It looks like you are having trouble running Blackthorn")
                .WithDescription("Choose the category below that best matches your problem. I will show the relevant next steps.")
                .WithColor(SupportEmbedColor)
                .Build();
        }

        private static MessageComponent BuildInstallSupportComponents()
        {
            return new ComponentBuilder()
                .WithButton("Launcher", SupportLauncherButtonId, ButtonStyle.Primary)
                .WithButton("Account", SupportAccountButtonId, ButtonStyle.Primary)
                .WithButton("Ingame Problem", SupportIngameButtonId, ButtonStyle.Secondary)
                .Build();
        }

        private static string BuildLauncherSupportResponse()
        {
            return "**Launcher help**\n" +
                   "1. Launcher installation\n" +
                   "Do not install the launcher or game in `C:\\Program Files`, `C:\\Program Files (x86)`, `C:\\Windows`, " +
                   "or another Windows protected folder. Use a writable folder such as `C:\\Blackthorn`.\n\n" +
                   "2. Smart App Control (SAC)\n" +
                   "Windows Smart App Control can block the launcher because it is not a verified program. " +
                   "If SAC is the message you see, open Windows Security → App & browser control → Smart App Control settings " +
                   "and turn it off. Only do this for the official Blackthorn launcher; turning SAC off reduces Windows protection.\n\n" +
                   "3. Installation does not work\n" +
                   "If installation, file verification, or repair fails, Windows Security or your antivirus may be blocking a file. " +
                   "Check its quarantine or protection history, then add the launcher folder to its exclusions. " +
                   "If the problem continues, try Companion display instead of Inside DAoC: " +
                   "`Settings → Display → BTUI location`.";
        }

        private static string BuildAccountSupportResponse()
        {
            return "**Account help**\n" +
                   "1. Forgot your password\n" +
                   "Open the [Blackthorn account recovery page](https://blackthorn-daoc.com/account/forgotten-password). Enter your account name or verified email, " +
                   "click Send Code, check your inbox and spam folder, then enter the six-digit code and a new password. " +
                   "Click Confirm Reset. The code expires after 15 minutes.\n\n" +
                   "2. Add or verify a recovery email\n" +
                   "If you can still log in, complete the recovery-email verification shown by the launcher. " +
                   "Enter your email, click Send Code, and then enter the code and click Verify. A verified email is required for automatic password recovery.\n\n" +
                   "3. You no longer have access to the email\n" +
                   "Automatic recovery cannot be completed without access to the verified recovery email. Contact support for help. " +
                   "Never post your password or a recovery code in Discord.";
        }

        private static string BuildIngameSupportResponse()
        {
            return "**In-game problem**\n" +
                   "Please create a [bug report in the Blackthorn forum](https://blackthorn-daoc.com/forum?forum=102). " +
                   "Include a clear description of the problem and any relevant error messages or screenshots so our team can investigate it.";
        }

        private static Channel<NotificationWorkItem> CreateNotificationQueue()
        {
            return Channel.CreateBounded<NotificationWorkItem>(
                new BoundedChannelOptions(MaxPendingNotificationMessages)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.Wait,
                    AllowSynchronousContinuations = false
                });
        }

        private static bool TryQueueEmbed(
            IReadOnlyList<string> channelIds,
            Discord.Embed embed,
            string notificationGroup)
        {
            return TryQueueEmbed(channelIds, null, embed, null, notificationGroup);
        }

        private static bool TryQueueEmbed(
            IReadOnlyList<string> channelIds,
            Func<SocketTextChannel, Discord.Embed> embedFactory,
            Discord.Embed embed,
            string componentsV2Payload,
            string notificationGroup)
        {
            if (embedFactory == null && embed == null && string.IsNullOrWhiteSpace(componentsV2Payload))
                return false;

            Channel<NotificationWorkItem> queue = Volatile.Read(ref _notificationQueue);
            if (queue != null && queue.Writer.TryWrite(new NotificationWorkItem(
                    channelIds,
                    embedFactory,
                    embed,
                    componentsV2Payload,
                    notificationGroup)))
                return true;

            long dropped = Interlocked.Increment(ref _droppedNotificationMessages);
            if (dropped == 1 || dropped % 100 == 0)
                Log.Warn($"Dropped {dropped} Discord notification messages because the notification queue is full.");
            return false;
        }

        private static bool TryQueueDirectEmbed(string discordUserId, Discord.Embed embed)
        {
            if (string.IsNullOrWhiteSpace(discordUserId) || embed == null)
                return false;

            Channel<NotificationWorkItem> queue = Volatile.Read(ref _notificationQueue);
            if (queue != null && queue.Writer.TryWrite(
                    NotificationWorkItem.ForDirectEmbed(discordUserId, embed)))
                return true;

            long dropped = Interlocked.Increment(ref _droppedNotificationMessages);
            if (dropped == 1 || dropped % 100 == 0)
                Log.Warn($"Dropped {dropped} Discord notification messages because the notification queue is full.");
            return false;
        }

        private static bool TryQueueComponentsV2(
            IReadOnlyList<string> channelIds,
            string payload,
            string notificationGroup)
        {
            return TryQueueEmbed(channelIds, null, null, payload, notificationGroup);
        }

        private static async Task ProcessNotificationQueueAsync(
            Channel<NotificationWorkItem> queue,
            DiscordSocketClient client,
            CancellationToken cancellationToken)
        {
            ChannelReader<NotificationWorkItem> reader = queue.Reader;
            try
            {
                await foreach (NotificationWorkItem workItem in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                {
                    if (!string.IsNullOrWhiteSpace(workItem.DirectMessageUserId))
                        await SendDirectEmbedAsync(client, workItem, cancellationToken).ConfigureAwait(false);
                    else
                        await SendNotificationToChannelsAsync(client, workItem, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Log.Error("Discord notification delivery worker stopped unexpectedly.", exception);
            }
            finally
            {
                // Do not leave a completed worker behind a writable queue.
                Interlocked.CompareExchange(ref _notificationQueue, null, queue);
                queue.Writer.TryComplete();
                while (reader.TryRead(out _))
                {
                }
            }
        }

        private static async Task SendDirectEmbedAsync(
            DiscordSocketClient client,
            NotificationWorkItem workItem,
            CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
                return;

            try
            {
                if (!ulong.TryParse(workItem.DirectMessageUserId, out ulong userId))
                {
                    LogDiscordWarning($"Discord notification user ID is invalid: {workItem.DirectMessageUserId}");
                    return;
                }

                IUser user = await client.GetUserAsync(
                    userId,
                    new RequestOptions { CancelToken = cancellationToken })
                    .ConfigureAwait(false);
                if (user == null)
                {
                    LogDiscordWarning($"Discord notification bot could not find user {workItem.DirectMessageUserId}");
                    return;
                }

                IMessageChannel directMessageChannel = await user.CreateDMChannelAsync(
                    new RequestOptions { CancelToken = cancellationToken })
                    .ConfigureAwait(false);
                await directMessageChannel.SendMessageAsync(
                    embed: workItem.Embed,
                    flags: MessageFlags.SuppressNotification,
                    options: new RequestOptions { CancelToken = cancellationToken })
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                LogDiscordWarning($"Discord notification direct message failed for user {workItem.DirectMessageUserId}: {exception.Message}");
            }
        }

        private static async Task SendNotificationToChannelsAsync(
            DiscordSocketClient client,
            NotificationWorkItem workItem,
            CancellationToken cancellationToken)
        {
            for (int i = 0; i < workItem.ChannelIds.Count; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                string channelId = workItem.ChannelIds[i];
                try
                {
                    if (!ulong.TryParse(channelId, out ulong channelIdUlong))
                    {
                        RemoveDeletedChannelRoutes(channelId);
                        LogDiscordWarning($"Discord {workItem.NotificationGroup} channel ID is invalid: {channelId}");
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(workItem.ComponentsV2Payload))
                    {
                        await SendComponentsV2MessageAsync(
                            channelId,
                            workItem.ComponentsV2Payload,
                            cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    if (client.GetChannel(channelIdUlong) is not SocketTextChannel channel)
                    {
                        if (await IsDeletedChannelAsync(channelId, cancellationToken).ConfigureAwait(false))
                            RemoveDeletedChannelRoutes(channelId);
                        else
                            LogDiscordWarning($"Discord {workItem.NotificationGroup} channel not found: {channelId}");
                        continue;
                    }

                    Discord.Embed embed = workItem.Embed ?? workItem.EmbedFactory?.Invoke(channel);
                    if (embed == null)
                    {
                        LogDiscordWarning($"Discord {workItem.NotificationGroup} message had no embed for channel {channelId}");
                        continue;
                    }

                    await channel.SendMessageAsync(
                        embed: embed,
                        options: new RequestOptions { CancelToken = cancellationToken })
                        .ConfigureAwait(false);
                }
                catch (DiscordChannelNotFoundException exception)
                {
                    RemoveDeletedChannelRoutes(exception.ChannelId);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    LogDiscordWarning($"Discord {workItem.NotificationGroup} message failed for channel {channelId}: {exception.Message}");
                }
            }
        }

        private static async Task<bool> IsDeletedChannelAsync(
            string channelId,
            CancellationToken cancellationToken)
        {
            using HttpRequestMessage request = new(
                HttpMethod.Get,
                $"{DiscordApiBaseUrl}/channels/{channelId}");
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bot",
                Properties.DISCORD_NOTIFICATION_BOT_TOKEN);

            using HttpResponseMessage response = await DiscordRestClient.SendAsync(
                request,
                cancellationToken).ConfigureAwait(false);
            return response.StatusCode == System.Net.HttpStatusCode.NotFound;
        }

        private static void RemoveDeletedChannelRoutes(string channelId)
        {
            if (DiscordNotificationRoutingService.RemoveChannelRoutes(channelId))
                Log.Warn($"Removed Discord notification routes for deleted channel {channelId}.");
        }

        private static async Task SendComponentsV2MessageAsync(
            string channelId,
            string payload,
            CancellationToken cancellationToken)
        {
            // Relic-gate notifications use the REST endpoint so the payload stays
            // identical for both Discord clients.
            using HttpRequestMessage request = new(
                HttpMethod.Post,
                $"{DiscordApiBaseUrl}/channels/{channelId}/messages");
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bot",
                Properties.DISCORD_NOTIFICATION_BOT_TOKEN);
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await DiscordRestClient.SendAsync(
                request,
                cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new DiscordChannelNotFoundException(channelId);

            if (response.IsSuccessStatusCode)
                return;

            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);
            if (responseBody.Length > 1000)
                responseBody = responseBody.Substring(0, 1000);

            throw new InvalidOperationException(
                $"Discord Components V2 request returned {(int)response.StatusCode} " +
                $"({response.ReasonPhrase}): {responseBody}");
        }

        private static async Task StopNotificationDeliveryAsync()
        {
            Channel<NotificationWorkItem> queue = Interlocked.Exchange(ref _notificationQueue, null);
            CancellationTokenSource cancellation = Interlocked.Exchange(ref _cancellationTokenSource, null);
            Task worker = Interlocked.Exchange(ref _notificationWorker, null);

            queue?.Writer.TryComplete();
            cancellation?.Cancel();

            if (worker != null)
            {
                try
                {
                    await worker.ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    Log.Warn($"Discord notification delivery worker stopped with an error: {exception.Message}");
                }
            }

            cancellation?.Dispose();
        }

        public static async Task Shutdown()
        {
            await LifecycleGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!IsInitialized && Volatile.Read(ref _client) == null)
                    return;

                Volatile.Write(ref _isInitialized, 0);
                GameEventMgr.RemoveHandler(KeepEvent.KeepTaken, new DOLEventHandler(OnCapturedKeepsChanged));
                await StopNotificationDeliveryAsync().ConfigureAwait(false);

                DiscordSocketClient client = Interlocked.Exchange(ref _client, null);
                if (client != null)
                {
                    try
                    {
                        await client.StopAsync().ConfigureAwait(false);
                        await client.LogoutAsync().ConfigureAwait(false);
                    }
                    catch (Exception exception)
                    {
                        Log.Warn($"Error stopping Discord notification bot: {exception.Message}");
                    }
                    finally
                    {
                        client.Dispose();
                    }
                }

                Interlocked.Exchange(ref _startupNotificationSent, 0);
                Log.Info("Discord notification bot shut down successfully.");
            }
            catch (Exception exception)
            {
                Log.Error("Error shutting down Discord notification bot.", exception);
            }
            finally
            {
                LifecycleGate.Release();
            }
        }

        private static Task LogAsync(LogMessage message)
        {
            switch (message.Severity)
            {
                case LogSeverity.Critical:
                case LogSeverity.Error:
                    Log.Error($"Discord notification bot error: {message.Message}", message.Exception);
                    break;
                case LogSeverity.Warning:
                    Log.Warn($"Discord notification bot warning: {message.Message}");
                    break;
                case LogSeverity.Info:
                    Log.Info($"Discord notification bot info: {message.Message}");
                    break;
                default:
                    Log.Debug($"Discord notification bot: {message.Message}");
                    break;
            }

            return Task.CompletedTask;
        }

        private static (string Name, Color Color) GetRealmNameAndColor(int realm)
        {
            return realm switch
            {
                1 => ("Albion", Color.Red),
                2 => ("Midgard", Color.Blue),
                3 => ("Hibernia", Color.Green),
                _ => ("Unknown", Color.LightGrey)
            };
        }

        private static (long Days, long Hours, long Minutes) FormatRentTimeRemaining(TimeSpan timeRemaining)
        {
            long totalMinutes = Math.Max(0, timeRemaining.Ticks / TimeSpan.TicksPerMinute);
            long days = totalMinutes / (24 * 60);
            long hours = totalMinutes / 60 % 24;
            long minutes = totalMinutes % 60;
            return (days, hours, minutes);
        }

        private static Color GetKeepCaptureRealmColor(eRealm realm) => realm switch
        {
            eRealm.Albion => new Color(134, 0, 4),
            eRealm.Hibernia => new Color(40, 125, 35),
            eRealm.Midgard => new Color(21, 75, 118),
            _ => Color.LightGrey
        };

        private static bool IsSupportedEpicBoss(GameEpicBoss boss)
        {
            return boss is AlbGolestandt or HibCuuldurach or MidGjalpinulva or
                Legion or HighLordBaelerdoth or HighLordBaln or HighLordOro or HighLordSaeor or
                Beliathan or Behemoth or PrinceAbdin or PrinceAsmoien or PrinceBaalorien or
                PrincessNahemah or AidonTheArchwizard or CaptainAtwell or CaptainBardalph or
                CaptainHeathyr or LadyDarra or LordGildas or AncientBlackOak or Avartack or
                BlackLady or BlueLady or ChieftainCaimheul or RedLady or ArosTheSpiritmaster or
                Gudlaugr or Hamar or JarlOrmarr or MistressOfRunes or ThaneDyggve or
                GrandSummonerGovannon or SummonerCunovinda or SummonerLossren or SummonerRoesia;
        }

        private static List<GamePlayer> GetEpicBossParticipants(GameEpicBoss boss, GamePlayer killer)
        {
            List<GamePlayer> participants = new();
            RaidEncounter encounter = (boss.Brain as StandardMobBrain)?.RaidEncounter;

            // Dragons and other raid-scaled bosses grant kill credit from the encounter
            // activity roster, not from XPGainers. Read that same roster for the Discord
            // count so the notification matches the players who actually received credit.
            if (encounter is { Active: true })
            {
                foreach (GamePlayer player in encounter.GetParticipants())
                {
                    if (player.Realm != killer.Realm)
                        continue;

                    participants.Add(player);
                }
            }
            else
            {
                lock (boss.XpGainersLock)
                {
                    participants = new List<GamePlayer>(boss.XPGainers.Count);
                    foreach (GameLiving xpGainer in boss.XPGainers.Keys)
                    {
                        if (xpGainer is not GamePlayer player ||
                            player.Realm != killer.Realm)
                            continue;

                        participants.Add(player);
                    }
                }
            }

            bool killerAlreadyAdded = false;
            for (int i = 0; i < participants.Count; i++)
            {
                if (ReferenceEquals(participants[i], killer))
                {
                    killerAlreadyAdded = true;
                    break;
                }
            }

            if (!killerAlreadyAdded)
                participants.Add(killer);

            return participants;
        }

        private static long GetEpicBossDurationSeconds(GameEpicBoss boss)
        {
            long combatStart = boss.CombatStartTickPvE;
            if (combatStart <= 0)
                return 0;

            return Math.Max(0, (GameLoop.GameLoopTime - combatStart) / 1000);
        }

        private static string GetEpicBossThumbnailUrl(GameEpicBoss boss) => boss switch
        {
            AlbGolestandt => "https://blackthorn-daoc.com/Golestandt.webp",
            HibCuuldurach => "https://blackthorn-daoc.com/CuuldurachTheGlimmerKing.webp",
            MidGjalpinulva => "https://blackthorn-daoc.com/Gjalpinulva.webp",
            Legion => "https://blackthorn-daoc.com/Legion.webp",
            HighLordBaelerdoth => "https://blackthorn-daoc.com/HighLordBaelerdoth.webp",
            HighLordBaln => "https://blackthorn-daoc.com/HighLordBaln.webp",
            HighLordOro => "https://blackthorn-daoc.com/HighLordOro.webp",
            HighLordSaeor => "https://blackthorn-daoc.com/HighLordSaeor.webp",
            Beliathan => "https://blackthorn-daoc.com/Beliathan.webp",
            Behemoth => "https://blackthorn-daoc.com/Behemoth.webp",
            PrinceAbdin => "https://blackthorn-daoc.com/PrinceAbdin.webp",
            PrinceAsmoien => "https://blackthorn-daoc.com/PrinceAsmoien.webp",
            PrinceBaalorien => "https://blackthorn-daoc.com/PrinceBaalorien.webp",
            PrincessNahemah => "https://blackthorn-daoc.com/PrincessNahemah.webp",
            AidonTheArchwizard => "https://blackthorn-daoc.com/AidonTheArchwizard.webp",
            CaptainAtwell => "https://blackthorn-daoc.com/CaptainAtwell.webp",
            CaptainBardalph => "https://blackthorn-daoc.com/CaptainBardalph.webp",
            CaptainHeathyr => "https://blackthorn-daoc.com/CaptainHeathyr.webp",
            LadyDarra => "https://blackthorn-daoc.com/LadyDarra.webp",
            LordGildas => "https://blackthorn-daoc.com/LordGildas.webp",
            AncientBlackOak => "https://blackthorn-daoc.com/AncientBlackOak.webp",
            Avartack => "https://blackthorn-daoc.com/Avartack.webp",
            BlackLady => "https://blackthorn-daoc.com/BlackLady.webp",
            BlueLady => "https://blackthorn-daoc.com/BlueLady.webp",
            ChieftainCaimheul => "https://blackthorn-daoc.com/ChieftainCaimheul.webp",
            RedLady => "https://blackthorn-daoc.com/RedLady.webp",
            ArosTheSpiritmaster => "https://blackthorn-daoc.com/ArosTheSpiritmaster.webp",
            Gudlaugr => "https://blackthorn-daoc.com/Gudlaugr.webp",
            Hamar => "https://blackthorn-daoc.com/Hamar.webp",
            JarlOrmarr => "https://blackthorn-daoc.com/JarlOrmarr.webp",
            MistressOfRunes => "https://blackthorn-daoc.com/MistressOfRunes.webp",
            ThaneDyggve => "https://blackthorn-daoc.com/ThaneDyggve.webp",
            GrandSummonerGovannon => "https://blackthorn-daoc.com/GrandSummonerGovannon.webp",
            SummonerCunovinda => "https://blackthorn-daoc.com/SummonerCunovinda.webp",
            SummonerLossren => "https://blackthorn-daoc.com/SummonerLossren.webp",
            SummonerRoesia => "https://blackthorn-daoc.com/SummonerRoesia.webp",
            _ => null
        };

        private static Discord.Embed BuildEpicBossKillEmbed(
            string bossName,
            string location,
            string leaderName,
            bool hasLeaderLink,
            int playerCount,
            eRealm killerRealm,
            string realmName,
            Color realmColor,
            string thumbnailUrl,
            long killedAt,
            long durationSeconds)
        {
            string realmEmoji = GetRealmEmoji(killerRealm);
            string realmText = string.IsNullOrEmpty(realmEmoji)
                ? EscapeDiscordMarkdown(realmName)
                : $"{realmEmoji} {EscapeDiscordMarkdown(realmName)}";
            string safeLeaderName = EscapeDiscordMarkdown(leaderName);
            string leaderUrl = PlayerHeraldUrl + Uri.EscapeDataString(leaderName ?? string.Empty);
            string leaderValue = hasLeaderLink
                ? $"[{safeLeaderName}]({leaderUrl})"
                : safeLeaderName;

            EmbedBuilder embedBuilder = new EmbedBuilder()
                .WithTitle($"{bossName}  »  {location}")
                .WithUrl(PvEHeraldUrl)
                .WithDescription($"killed by {Math.Max(1, playerCount)} members of {realmText}")
                .WithColor(realmColor)
                .AddField("Leader", leaderValue, true)
                .AddField("When", $"<t:{killedAt}:R>", true)
                .AddField("Duration", $"{durationSeconds}s", true);

            if (!string.IsNullOrWhiteSpace(thumbnailUrl))
                embedBuilder.WithThumbnailUrl(thumbnailUrl);

            return embedBuilder.Build();
        }

        private static Discord.Embed BuildKeepCaptureEmbed(
            string keepName,
            string leaderName,
            bool hasLeaderLink,
            eRealm keepRealm,
            string realmName,
            Color realmColor,
            string thumbnailUrl,
            long capturedAt)
        {
            string realmEmoji = GetRealmEmoji(keepRealm);
            string realmText = string.IsNullOrEmpty(realmEmoji)
                ? EscapeDiscordMarkdown(realmName)
                : $"{realmEmoji} {EscapeDiscordMarkdown(realmName)}";
            string safeLeaderName = EscapeDiscordMarkdown(leaderName);
            string leaderUrl = PlayerHeraldUrl + Uri.EscapeDataString(leaderName ?? string.Empty);
            string leaderValue = hasLeaderLink
                ? $"[{safeLeaderName}]({leaderUrl})"
                : safeLeaderName;

            EmbedBuilder embedBuilder = new EmbedBuilder()
                .WithTitle(keepName)
                .WithUrl(KeepHeraldUrl)
                .WithDescription($"Captured by the forces of {realmText}")
                .WithColor(realmColor)
                .AddField("Leader", leaderValue, true)
                .AddField("When", $"<t:{capturedAt}:R>", true);

            if (!string.IsNullOrWhiteSpace(thumbnailUrl))
                embedBuilder.WithThumbnailUrl(thumbnailUrl);

            return embedBuilder.Build();
        }

        private static string BuildComponentsV2Payload(
            string content,
            Color accentColor,
            string thumbnailUrl,
            string thumbnailDescription)
        {
            if (string.IsNullOrWhiteSpace(thumbnailUrl))
                thumbnailUrl = "https://blackthorn-daoc.com/logobt.png";

            var payload = new
            {
                flags = KeepCaptureMessageFlags,
                allowed_mentions = new
                {
                    parse = Array.Empty<string>()
                },
                components = new[]
                {
                    new
                    {
                        type = 17,
                        accent_color = accentColor.RawValue,
                        components = new[]
                        {
                            new
                            {
                                type = 9,
                                components = new[]
                                {
                                    new
                                    {
                                        type = 10,
                                        content
                                    }
                                },
                                accessory = new
                                {
                                    type = 11,
                                    media = new
                                    {
                                        url = thumbnailUrl
                                    },
                                    description = thumbnailDescription
                                }
                            }
                        }
                    }
                }
            };

            return JsonSerializer.Serialize(payload);
        }

        private static string GetRelicTempleName(eRealm realm, eRelicType relicType)
        {
            return (realm, relicType) switch
            {
                (eRealm.Hibernia, eRelicType.Strength) => "Dun Lamfhota",
                (eRealm.Hibernia, eRelicType.Magic) => "Dun Dagda",
                (eRealm.Albion, eRelicType.Strength) => "Castle Excalibur",
                (eRealm.Albion, eRelicType.Magic) => "Castle Myrddin",
                (eRealm.Midgard, eRelicType.Strength) => "Mjollner Faste",
                (eRealm.Midgard, eRelicType.Magic) => "Grallarhorn Faste",
                _ => "Relic Temple"
            };
        }

        private static string GetRelicTempleThumbnailUrl(eRealm realm) => realm switch
        {
            eRealm.Albion => "https://blackthorn-daoc.com/albion_relic_temple.webp",
            eRealm.Midgard => "https://blackthorn-daoc.com/midgard_relic_temple.webp",
            eRealm.Hibernia => "https://blackthorn-daoc.com/hibernia_relic_temple.webp",
            _ => null
        };

        private static string AddRealmEmojiToRelicGateMessage(string message, eRealm realm)
        {
            string safeMessage = EscapeDiscordMarkdown(message);
            string realmEmoji = GetRealmEmoji(realm);
            if (string.IsNullOrEmpty(realmEmoji))
                return safeMessage;

            string realmName = GetRealmNameAndColor((int)realm).Name;
            string marker = $"{EscapeDiscordMarkdown(realmName)}'s";
            int markerIndex = safeMessage.IndexOf(marker, StringComparison.Ordinal);
            if (markerIndex < 0)
                return safeMessage;

            return safeMessage.Insert(markerIndex, $"{realmEmoji} ");
        }

        private static GamePlayer ResolveKeepCaptureLeaderPlayer(
            GamePlayer capturePlayer,
            IReadOnlyList<GamePlayer> participants)
        {
            if (capturePlayer != null)
            {
                BattleGroup captureBattleGroup = capturePlayer.TempProperties
                    .GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                if (captureBattleGroup?.Leader is GamePlayer captureBattleGroupLeader &&
                    !string.IsNullOrWhiteSpace(captureBattleGroupLeader.Name))
                {
                    return captureBattleGroupLeader;
                }
            }

            if (participants != null)
            {
                foreach (GamePlayer participant in participants)
                {
                    BattleGroup battleGroup = participant.TempProperties
                        .GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                    if (battleGroup?.Leader is GamePlayer leader &&
                        !string.IsNullOrWhiteSpace(leader.Name))
                    {
                        return leader;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(capturePlayer?.Name))
                return capturePlayer;

            if (participants != null)
            {
                for (int i = participants.Count - 1; i >= 0; i--)
                {
                    if (!string.IsNullOrWhiteSpace(participants[i]?.Name))
                        return participants[i];
                }
            }

            return null;
        }

        private static string EscapeDiscordMarkdown(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "Unknown";

            StringBuilder builder = new(value.Length + 8);
            foreach (char character in value)
            {
                if (character is '\\' or '*' or '_' or '~' or '`' or '|' or '>' or '[' or ']' or '(' or ')')
                    builder.Append('\\');

                builder.Append(character);
            }

            return builder.ToString();
        }

        private static string FormatOfflineMessageQuote(string message)
        {
            string safeMessage = EscapeDiscordMarkdown(message)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');

            const int maxFieldCharacters = 1024;
            const string truncation = "...";
            int maxMessageCharacters = maxFieldCharacters - 4 - truncation.Length;
            if (safeMessage.Length > maxMessageCharacters)
                safeMessage = safeMessage[..maxMessageCharacters] + truncation;

            return safeMessage.IndexOf('\n') >= 0
                ? $">>> {safeMessage}"
                : $"> {safeMessage}";
        }

        private static string GetRealmEmoji(eRealm realm)
        {
            (string emojiName, string emojiId) = realm switch
            {
                eRealm.Albion => ("albioncup", Properties.DISCORD_NOTIFICATION_EMOJI_ALBION_ID),
                eRealm.Hibernia => ("hiberniatree", Properties.DISCORD_NOTIFICATION_EMOJI_HIBERNIA_ID),
                eRealm.Midgard => ("midgardhammer", Properties.DISCORD_NOTIFICATION_EMOJI_MIDGARD_ID),
                _ => (null, null)
            };

            if (string.IsNullOrEmpty(emojiName) || string.IsNullOrWhiteSpace(emojiId))
                return string.Empty;

            if (ulong.TryParse(emojiId, out ulong parsedEmojiId))
                return $"<:{emojiName}:{parsedEmojiId}>";

            LogDiscordWarning($"Discord application emoji ID for '{emojiName}' is invalid: '{emojiId}'.");
            return string.Empty;
        }

        private static string GetKeepCaptureThumbnailUrl(eRealm realm) => realm switch
        {
            eRealm.Albion => "https://blackthorn-daoc.com/keep_alb.webp?v=5",
            eRealm.Hibernia => "https://blackthorn-daoc.com/keep_hib.webp?v=5",
            eRealm.Midgard => "https://blackthorn-daoc.com/keep_mid.webp?v=5",
            _ => null
        };

        private static void LogDiscordWarning(string message)
        {
            long now = Environment.TickCount64;
            long last = Interlocked.Read(ref _lastWarningTick);
            if (last != 0 && now - last < TimeSpan.TicksPerMinute / TimeSpan.TicksPerMillisecond)
                return;

            if (Interlocked.CompareExchange(ref _lastWarningTick, now, last) == last)
                Log.Warn(message);
        }
    }
}
