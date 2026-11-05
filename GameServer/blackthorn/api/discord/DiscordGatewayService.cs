using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using DOL.Database;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.GS.Bots;

namespace DOL.GS
{
    /// <summary>
    /// Handles Discord Gateway events for thread messages
    /// </summary>
    public class DiscordGatewayService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        private static DiscordSocketClient _client;
        private static int _isInitialized;
        private static CancellationTokenSource _cancellationTokenSource;
        private static Channel<DiscordNotificationWorkItem> _notificationQueue;
        private static Task _notificationWorker;
        private static readonly SemaphoreSlim LifecycleGate = new(1, 1);
        private const int MaxPendingNotificationMessages = 256;
        private static long _droppedNotificationMessages;
        private static long _lastDiscordWarningTick;
        private static int _startupNotificationSent;
        private static readonly HashSet<string> _processedDragonKills = new HashSet<string>();
        private static long _lastDragonKillTime;
        private static readonly object _lockObject = new object();

        private sealed class DiscordNotificationWorkItem
        {
            private DiscordNotificationWorkItem(
                IReadOnlyList<string> channelIds,
                Discord.Embed embed,
                string notificationGroup,
                string discordUserId,
                string directMessage,
                TaskCompletionSource<bool> completion)
            {
                ChannelIds = channelIds;
                Embed = embed;
                NotificationGroup = notificationGroup;
                DiscordUserId = discordUserId;
                DirectMessage = directMessage;
                Completion = completion;
            }

            public static DiscordNotificationWorkItem ForEmbed(
                IReadOnlyList<string> channelIds,
                Discord.Embed embed,
                string notificationGroup) =>
                new(channelIds, embed, notificationGroup, null, null, null);

            public static DiscordNotificationWorkItem ForDirectMessage(
                string discordUserId,
                string message,
                TaskCompletionSource<bool> completion) =>
                new(null, null, "direct", discordUserId, message, completion);

            public IReadOnlyList<string> ChannelIds { get; }
            public Discord.Embed Embed { get; }
            public string NotificationGroup { get; }
            public string DiscordUserId { get; }
            public string DirectMessage { get; }
            public TaskCompletionSource<bool> Completion { get; }
            public bool IsDirectMessage => Completion != null;
        }

        public Dictionary<string, GameKeepGuard> Guards { get; }

        private static bool HasDiscordCommandBypass(SocketMessage message)
        {
            if (message == null)
                return false;

            if (message.Author.IsBot)
                return false;

            if (message.Channel is not SocketGuildChannel guildChannel)
                return false;

            var guildUser = guildChannel.Guild.GetUser(message.Author.Id);
            if (guildUser == null)
                return false;

            var perms = guildUser.GuildPermissions;
            return perms.Administrator || perms.ManageGuild || perms.ManageChannels;
        }

        /// <summary>
        /// Initializes the Discord Gateway service
        /// </summary>
        public static async Task Initialize()
        {
            await LifecycleGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _isInitialized) != 0)
                    return;

                if (!DiscordRuntimeSettings.NotificationsEnabled)
                    return;

                if (string.IsNullOrEmpty(Properties.DISCORD_BOT_TOKEN))
                {
                    log.Error("Discord bot token not configured");
                    return;
                }

                DiscordNotificationRoutingService.Load();

                _cancellationTokenSource = new CancellationTokenSource();

                // Configure the client
                var config = new DiscordSocketConfig
                {
                    GatewayIntents = GatewayIntents.Guilds | GatewayIntents.MessageContent | GatewayIntents.GuildMessages,
                    AlwaysDownloadUsers = true
                };

                Volatile.Write(ref _client, new DiscordSocketClient(config));

                // Set up event handlers
                _client.Log += LogAsync;
                _client.Ready += ReadyAsync;
                _client.MessageReceived += MessageReceivedAsync;
                _client.InteractionCreated += InteractionCreatedAsync;
                _client.JoinedGuild += DiscordNotificationCommands.RegisterGuildAsync;
                _client.ButtonExecuted += DiscordGroupPlanner.HandleComponentAsync;
                _client.SelectMenuExecuted += DiscordGroupPlanner.HandleComponentAsync;

                // Start the client
                await _client.LoginAsync(TokenType.Bot, Properties.DISCORD_BOT_TOKEN);
                await _client.StartAsync();

                Channel<DiscordNotificationWorkItem> notificationQueue = CreateNotificationQueue();
                CancellationTokenSource notificationCancellation = _cancellationTokenSource;
                Volatile.Write(ref _notificationQueue, notificationQueue);
                _notificationWorker = Task.Run(() => ProcessNotificationQueueAsync(
                    notificationQueue.Reader,
                    _client,
                    notificationCancellation.Token));

                Volatile.Write(ref _isInitialized, 1);
                if (Interlocked.Exchange(ref _startupNotificationSent, 1) == 0)
                {
                    TrySendNotificationMessage(
                        DiscordNotificationRoutingService.ServerGroup,
                        "Server open for connections!",
                        eRealm.None,
                        "Server");
                }
                log.Info("Discord Gateway service initialized successfully");

                GameEventMgr.AddHandler(KeepEvent.KeepTaken, new DOLEventHandler(OnCapturedKeepsChanged));
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _isInitialized, 0);
                Interlocked.Exchange(ref _startupNotificationSent, 0);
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
                        log.Warn($"Error stopping failed Discord Gateway client: {stopException.Message}");
                    }

                    failedClient.Dispose();
                }

                log.Error($"Error initializing Discord Gateway service: {ex.Message}", ex);
            }
            finally
            {
                LifecycleGate.Release();
            }
        }

       
        /// <summary>
        /// Sends a notification to every channel configured for a notification group.
        /// </summary>
        public static bool TrySendNotificationMessage(
            string notificationGroup,
            string text,
            eRealm realm,
            string subject,
            string thumbnailUrl = null)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled ||
                Volatile.Read(ref _isInitialized) == 0 ||
                Volatile.Read(ref _client) == null)
                return false;

            IReadOnlyList<string> channelIds = DiscordNotificationRoutingService.GetChannelIds(
                notificationGroup,
                realm);
            if (channelIds.Count == 0)
                return false;

            var (_, realmColor) = GetRealmNameAndColor((int)realm);
            EmbedBuilder embedBuilder = new EmbedBuilder()
                .WithAuthor(subject ?? "RvR")
                .WithColor(realmColor)
                .WithDescription(text);

            if (!string.IsNullOrWhiteSpace(thumbnailUrl))
                embedBuilder.WithThumbnailUrl(thumbnailUrl);

            return TryQueueEmbed(channelIds, embedBuilder.Build(), notificationGroup);
        }

        private static bool TryQueueEmbed(
            IReadOnlyList<string> channelIds,
            Discord.Embed embed,
            string notificationGroup)
        {
            Channel<DiscordNotificationWorkItem> notificationQueue = Volatile.Read(ref _notificationQueue);
            if (notificationQueue != null && notificationQueue.Writer.TryWrite(
                    DiscordNotificationWorkItem.ForEmbed(channelIds, embed, notificationGroup)))
                return true;

            long dropped = Interlocked.Increment(ref _droppedNotificationMessages);
            if (dropped == 1 || dropped % 100 == 0)
                log.Warn($"Dropped {dropped} Discord notification messages because the delivery queue is full.");

            return false;
        }

        private static Task<bool> TryQueueDirectMessage(string discordUserId, string message)
        {
            TaskCompletionSource<bool> completion = new(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Channel<DiscordNotificationWorkItem> notificationQueue = Volatile.Read(ref _notificationQueue);
            if (notificationQueue != null && notificationQueue.Writer.TryWrite(
                    DiscordNotificationWorkItem.ForDirectMessage(discordUserId, message, completion)))
                return completion.Task;

            long dropped = Interlocked.Increment(ref _droppedNotificationMessages);
            if (dropped == 1 || dropped % 100 == 0)
                log.Warn($"Dropped {dropped} Discord messages because the delivery queue is full.");

            completion.TrySetResult(false);
            return completion.Task;
        }

        private static Channel<DiscordNotificationWorkItem> CreateNotificationQueue()
        {
            return Channel.CreateBounded<DiscordNotificationWorkItem>(
                new BoundedChannelOptions(MaxPendingNotificationMessages)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.Wait,
                    AllowSynchronousContinuations = false
                });
        }

        private static async Task ProcessNotificationQueueAsync(
            ChannelReader<DiscordNotificationWorkItem> reader,
            DiscordSocketClient client,
            CancellationToken cancellationToken)
        {
            try
            {
                await foreach (DiscordNotificationWorkItem workItem in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                {
                    if (workItem.IsDirectMessage)
                    {
                        bool sent = await SendDirectMessageCoreAsync(
                            client,
                            workItem.DiscordUserId,
                            workItem.DirectMessage,
                            cancellationToken).ConfigureAwait(false);
                        workItem.Completion.TrySetResult(sent);
                        continue;
                    }

                    await SendEmbedToChannelsAsync(
                        client,
                        workItem.ChannelIds,
                        workItem.Embed,
                        workItem.NotificationGroup,
                        cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                log.Error("Discord notification delivery worker stopped unexpectedly.", exception);
            }
            finally
            {
                while (reader.TryRead(out DiscordNotificationWorkItem pending))
                    pending.Completion?.TrySetResult(false);
            }
        }

        private static async Task SendEmbedToChannelsAsync(
            DiscordSocketClient client,
            IReadOnlyList<string> channelIds,
            Discord.Embed embed,
            string notificationGroup,
            CancellationToken cancellationToken)
        {
            for (int i = 0; i < channelIds.Count; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                string channelId = channelIds[i];
                try
                {
                    if (!ulong.TryParse(channelId, out ulong channelIdUlong))
                    {
                        LogDiscordWarning($"Discord {notificationGroup} channel ID is invalid: {channelId}");
                        continue;
                    }

                    if (client.GetChannel(channelIdUlong) is not SocketTextChannel channel)
                    {
                        LogDiscordWarning($"Discord {notificationGroup} channel not found: {channelId}");
                        continue;
                    }

                    await channel.SendMessageAsync(embed: embed).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    LogDiscordWarning($"Discord {notificationGroup} message failed for channel {channelId}: {exception.Message}");
                }
            }
        }

        private static async Task<bool> SendDirectMessageCoreAsync(
            DiscordSocketClient client,
            string discordUserId,
            string message,
            CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
                return false;

            try
            {
                if (!ulong.TryParse(discordUserId, out ulong userId))
                {
                    LogDiscordWarning($"Discord user ID is invalid: {discordUserId}");
                    return false;
                }

                var user = client.GetUser(userId);
                if (user == null)
                {
                    LogDiscordWarning($"Could not find Discord user with ID {discordUserId}");
                    return false;
                }

                await user.SendMessageAsync(message).ConfigureAwait(false);
                return true;
            }
            catch (Exception exception)
            {
                LogDiscordWarning($"Discord direct message failed for user {discordUserId}: {exception.Message}");
                return false;
            }
        }

        private static void LogDiscordWarning(string message)
        {
            long now = Environment.TickCount64;
            long last = Interlocked.Read(ref _lastDiscordWarningTick);
            if (last != 0 && now - last < TimeSpan.TicksPerMinute / TimeSpan.TicksPerMillisecond)
                return;

            if (Interlocked.CompareExchange(ref _lastDiscordWarningTick, now, last) == last)
                log.Warn(message);
        }

        [OnPlayerAction(EPlayerAction.KillMob)]
        private static async void OnDragonKilled(BTPlayer killer, EnemyKilledEventArgs args)
        {
            try 
            {
                if (!(args.Target is GameEpicBoss dragon)) return;

                if (dragon is AlbGolestandt || dragon is HibCuuldurach || dragon is MidGjalpinulva)
                {
                    string dragonId = dragon.InternalID;

                    bool isNewKill;
                    lock (_lockObject)
                    {
                        long now = GameLoop.GameLoopTime;
                        if (now - _lastDragonKillTime > 60000)
                            _processedDragonKills.Clear();
                        isNewKill = _processedDragonKills.Add(dragonId);
                        _lastDragonKillTime = now;
                    }

                    if (killer is BotPlayer)
                        return;

                    if (isNewKill)
                    {
                        // Admin/GM-Check
                        if (killer?.Client?.Account?.PrivLevel > 1)
                            return;

                        if (killer != null)
                        {
                            await DiscordGatewayService.NotifyDragonKill(dragon, killer);
                        }
                    }
                }
                
            }
            catch (Exception ex)
            {
                log.Error($"Error in OnDragonKilled: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Notifies Discord about a dragon kill event
        /// </summary>
        /// <param name="dragon">The dragon that was killed</param>
        /// <param name="killer">The player who killed the dragon</param>
        public static Task NotifyDragonKill(GameEpicBoss dragon, GamePlayer killer)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled ||
                Volatile.Read(ref _isInitialized) == 0 ||
                Volatile.Read(ref _client) == null)
                return Task.CompletedTask;

            IReadOnlyList<string> channelIds = DiscordNotificationRoutingService.GetChannelIds(
                DiscordNotificationRoutingService.PveGroup,
                killer.Realm);
            if (channelIds.Count == 0)
                return Task.CompletedTask;
            var (realmName, realmColor) = GetRealmNameAndColor((int)killer.Realm);
            int numPlayers = dragon.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE).Count;
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            string thumbnailUrl = realmName switch
            {
                "Hibernia" => "https://media.discordapp.net/attachments/1375210791082655804/1377746775615737959/hibernia_tree.webp?ex=683a162c&is=6838c4ac&hm=5056607faedf1cf714cdf3780fd890b0c764be8d4c2cab5940dc10889eb6cda6&=&format=webp",
                "Albion" => "https://media.discordapp.net/attachments/1375210791082655804/1377746776202678403/albion_cup.webp?ex=683a162c&is=6838c4ac&hm=c36ad7c6133326068f1ff06ff45ebbdc66b0d88c44772c331570867c517878a0&=&format=webp",
                "Midgard" => "https://media.discordapp.net/attachments/1375210791082655804/1377746775976444035/midgard_hammer.webp?ex=683a162c&is=6838c4ac&hm=4ff08b8f475e6b454e83ca07c9e8ce571138864e572dfa868eb8fecadfb09a0f&=&format=webp",
                _ => "https://cdn.discordapp.com/attachments/1121162211453317181/1373389489967206481/Round_background_Tree.png"
            };

            var embed = new EmbedBuilder()
                .WithTitle($":dragon: Epic Dragon Slain :dragon:")
                .WithThumbnailUrl(thumbnailUrl)
                .WithColor(realmColor)
                .AddField("\u200B", $"**{dragon.Name}** has been slain by a force of **{numPlayers} warriors** from {realmName}!\n" +
                        $"\n<t:{timestamp}:F>", false)
                .Build();

            TryQueueEmbed(channelIds, embed, "pve");
            return Task.CompletedTask;
        }

        private static async void OnCapturedKeepsChanged(DOLEvent e, object sender, EventArgs args)
        {
            try
            {
                if (sender is GamePlayer player)
                {
                    if (player is BotPlayer)
                        return;

                    // Admin/GM-Check
                    if (player.Client?.Account?.PrivLevel > 1)
                        return;

                    var capturedArgs = args as KeepEventArgs;
                    if (capturedArgs == null)
                        return;

                    await DiscordGatewayService.NotifyCapturedKeep(capturedArgs, player);

                }
                else
                {
                    log.Error("Sender is not GamePlayer");
                }
            }
            catch (Exception ex)
            {
                log.Error($"Discord Error handling capture keep event: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Notifies Discord about players captured a keep
        /// </summary>
        public static Task NotifyCapturedKeep(KeepEventArgs e, GamePlayer player)
        {
            log.Info("NotifyCapturedKeep called");
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // Check if the Discord service is initialized and the player is valid
            if (!DiscordRuntimeSettings.NotificationsEnabled ||
                Volatile.Read(ref _isInitialized) == 0 ||
                Volatile.Read(ref _client) == null ||
                player == null)
                return Task.CompletedTask;

            // Check if the Discord service is initialized and the player is valid
            IReadOnlyList<string> channelIds = DiscordNotificationRoutingService.GetChannelIds(
                DiscordNotificationRoutingService.RvrGroup);
            if (channelIds.Count == 0)
                return Task.CompletedTask;

            var keep = e.Keep;
            var keepName = keep?.Name ?? "unknown keep";
            var lord = keep?.Guards.Values.OfType<GuardLord>().FirstOrDefault();

            int playerCount = 0;
            List<GamePlayer> players = new();
            if (lord != null)
            {
                // Collect all GamePlayers who gained XP from the lord
                lock (lord.XpGainersLock)
                {
                    foreach (var pair in lord.XPGainers)
                    {
                        if (pair.Key is GamePlayer gp)
                            players.Add(gp);
                    }
                    playerCount = players.Count;
                }
            }

            // Try to get the name of the battlegroup leader, if any
            string bgLeaderName = null;
            foreach (var bgplayer in players)
            {
                var bg = bgplayer.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
                if (bg != null && bg.Leader is GamePlayer leader)
                {
                    bgLeaderName = leader.Name;
                    break;
                }
            }

            // Fallback to the last killer's name or "Unknown"
            string lastKillerName = players.Count == 0 ? null : players[players.Count - 1].Name;
            string displayName = bgLeaderName ?? lastKillerName ?? "Unknown";

            // Get the realm name and color for the embed
            var (realmName, realmColor) = GetRealmNameAndColor(keep != null ? (int)keep.Realm : 0);

            // Select a thumbnail image based on the realm
            string thumbnailUrl = GetKeepCaptureThumbnailUrl(keep?.Realm ?? eRealm.None);

            // Build the player text depending on the number of players
            string playerText = playerCount == 1
                ? $"by **{displayName}** of the realm **{realmName}**."
                : $"by **{displayName}** and {playerCount} players of the realm **{realmName}**.";

            var embed = new EmbedBuilder()
                .WithTitle($"<a:Big_Castle:1378782812190015568>  Keep Captured  <a:Big_Castle:1378782812190015568>")
                .WithDescription($"**{keepName}** was captured {playerText}")
                .WithThumbnailUrl(thumbnailUrl)
                .WithColor(realmColor)
                .AddField("\u200B", $"<t:{timestamp}:F>", true)
                .Build();
            TryQueueEmbed(channelIds, embed, "rvr");
            return Task.CompletedTask;
        }

        private static string GetKeepCaptureThumbnailUrl(eRealm realm) => realm switch
        {
            eRealm.Albion => "https://blackthorn-daoc.com/keep_alb.png",
            eRealm.Hibernia => "https://blackthorn-daoc.com/keep_hib.png",
            eRealm.Midgard => "https://blackthorn-daoc.com/keep_mid.png",
            _ => null
        };

        private static async Task StopNotificationDeliveryAsync()
        {
            Channel<DiscordNotificationWorkItem> notificationQueue =
                Interlocked.Exchange(ref _notificationQueue, null);
            CancellationTokenSource cancellation =
                Interlocked.Exchange(ref _cancellationTokenSource, null);
            Task worker = Interlocked.Exchange(ref _notificationWorker, null);

            notificationQueue?.Writer.TryComplete();
            cancellation?.Cancel();

            if (worker != null)
            {
                try
                {
                    await worker.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    log.Warn("Discord notification delivery worker did not stop within 5 seconds.");
                }
                catch (Exception exception)
                {
                    log.Warn($"Discord notification delivery worker stopped with an error: {exception.Message}");
                }
            }

            cancellation?.Dispose();
        }

        /// <summary>
        /// Shuts down the Discord Gateway service
        /// </summary>
        public static async Task Shutdown()
        {
            await LifecycleGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _isInitialized) == 0 && Volatile.Read(ref _client) == null)
                    return;

                Volatile.Write(ref _isInitialized, 0);
                DiscordSocketClient client = Interlocked.Exchange(ref _client, null);
                await StopNotificationDeliveryAsync().ConfigureAwait(false);

                GameEventMgr.RemoveHandler(KeepEvent.KeepTaken, new DOLEventHandler(OnCapturedKeepsChanged));

                if (client != null)
                {
                    try
                    {
                        await client.StopAsync().ConfigureAwait(false);
                        await client.LogoutAsync().ConfigureAwait(false);
                    }
                    catch (Exception exception)
                    {
                        log.Warn($"Error stopping Discord Gateway client: {exception.Message}");
                    }
                    finally
                    {
                        client.Dispose();
                    }
                }

                Interlocked.Exchange(ref _startupNotificationSent, 0);
                log.Info("Discord Gateway service shut down successfully");
            }
            catch (Exception ex)
            {
                log.Error($"Error shutting down Discord Gateway service: {ex.Message}", ex);
            }
            finally
            {
                LifecycleGate.Release();
            }
        }

        /// <summary>
        /// Handles Discord log events
        /// </summary>
        private static Task LogAsync(LogMessage log)
        {
            switch (log.Severity)
            {
                case LogSeverity.Critical:
                case LogSeverity.Error:
                    DiscordGatewayService.log.Error($"Discord:error: {log.Message}", log.Exception);
                    break;
                case LogSeverity.Warning:
                    DiscordGatewayService.log.Warn($"Discord:warn: {log.Message}");
                    break;
                case LogSeverity.Info:
                    DiscordGatewayService.log.Info($"Discord:info: {log.Message}");
                    break;
                case LogSeverity.Verbose:
                case LogSeverity.Debug:
                    DiscordGatewayService.log.Debug($"Discord: {log.Message}");
                    break;
            }

            return Task.CompletedTask;
        }

        /// <summary>
        /// Dispatches slash commands from the single interaction event. This keeps
        /// command routing deterministic alongside the existing component handlers.
        /// </summary>
        private static async Task InteractionCreatedAsync(SocketInteraction interaction)
        {
            if (interaction is not SocketSlashCommand command)
                return;

            string commandName = command.Data.Name;
            log.Info($"Discord slash command received: /{commandName} guild={command.GuildId} channel={command.Channel?.Id}");

            if (DiscordNotificationCommands.IsNotificationCommand(commandName))
            {
                await DiscordNotificationCommands.HandleSlashAsync(command).ConfigureAwait(false);
                return;
            }

            if (string.Equals(commandName, "btgrp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(commandName, "grp", StringComparison.OrdinalIgnoreCase))
            {
                await DiscordGroupPlanner.HandleSlashAsync(command).ConfigureAwait(false);
                return;
            }

            // This gateway owns the GameServer commands only. AI-agent commands are
            // handled by the separate AI application and retain its channel allowlist.
            log.Debug($"Ignoring unhandled GameServer slash command /{commandName}.");
        }

        /// <summary>
        /// Handles Discord ready event
        /// </summary>
        private static async Task ReadyAsync()
        {
            DiscordSocketClient client = Volatile.Read(ref _client);
            if (client == null)
                return;

            log.Info($"Discord Gateway connected as {client.CurrentUser.Username}#{client.CurrentUser.Discriminator}");
            await Task.WhenAll(
                DiscordGroupPlanner.RegisterAsync(client),
                DiscordNotificationCommands.RegisterAsync(client));
        }

        /// <summary>
        /// Handles Discord message received event
        /// </summary>
        private static async Task MessageReceivedAsync(SocketMessage message)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled)
                return;

            try
            {
                // Ignore messages from bots (including our own bot)
                if (message.Author.IsBot)
                    return;

                // Discord ticket-thread messages are intentionally not ingested by the game server.
                if (message.Channel is SocketThreadChannel)
                    return;

                bool bypassCommandChannelRestriction = HasDiscordCommandBypass(message);

                // Get the channel ID
                string channelId = message.Channel.Id.ToString();
                if (string.IsNullOrEmpty(channelId))
                {
                    log.Error("Discord message missing channel_id");
                    return;
                }

                // Get the message content
                string content = message.Content;
                if (string.IsNullOrEmpty(content))
                {
                    // Ignore empty messages
                    return;
                }

                // Get the author information
                string userId = message.Author.Id.ToString();
                string username = message.Author.Username;

                if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(username))
                {
                    log.Error("Discord message missing author information");
                    return;
                }

                // Check if this is a message in the Discord link channel
                if (channelId == Properties.DISCORD_LINK_CHANNEL_ID)
                {
                    await ProcessDiscordLinkMessage(userId, username, content);
                    // Delete the message to keep the channel clean
                    await message.DeleteAsync();
                    return;
                }

                // Handle advice channel (hardcoded for now)
                if (channelId == "1259966168463183893") // advice channel
                {
                    // If the message is a command, ignore it in the advice channel
                    if (content.StartsWith("!"))
                    {
                        return;
                    }
                    foreach (GamePlayer player in ClientService.Instance.GetPlayers())
                    {
                        player.Out.SendMessage($"[ADVICE] {username}: {content}", PacketHandler.eChatType.CT_Advise, PacketHandler.eChatLoc.CL_ChatWindow);
                    }
                    return; // Don't process as regular commands
                }

                if (!Properties.DISCORD_COMMANDS_ENABLED)
                    return;

                // Only process commands if we're in the allowed channel (unless bypass)
                if (!bypassCommandChannelRestriction &&
                    !string.IsNullOrEmpty(Properties.DISCORD_COMMANDS_CHANNEL_ID) &&
                    channelId != Properties.DISCORD_COMMANDS_CHANNEL_ID)
                {
                    // If a command is used in the wrong channel, notify the user.
                    if (content.StartsWith("!"))
                    {
                        await message.Channel.SendMessageAsync($"Commands can only be used in <#{Properties.DISCORD_COMMANDS_CHANNEL_ID}>.");
                    }
                    return;
                }

                // Process Discord commands
                if (content.Equals("!help", StringComparison.OrdinalIgnoreCase))
                {
                    var embed = new EmbedBuilder()
                        .WithTitle("Blackthorn Discord Bot – Help & FAQ")
                        .WithColor(Color.Gold)
                        .WithThumbnailUrl("https://cdn.discordapp.com/attachments/1121162211453317181/1373389489967206481/Round_background_Tree.png")
                        .AddField("**!help**", "Shows this help message.", false)
                        .AddField("**!homepage / !home**", "Visit the Blackthorn homepage.", false)
                        .AddField("**!wiki**", "Access the Blackthorn Wiki for guides and information.", false)    
                        .AddField("**!charplaner / !char / !charplan**", "Plan your character with the Blackthorn Charplaner.", false)
                        .AddField("**!connect**", "Get started with all the details you need to connect and play on Blackthorn.", false)
                        .AddField("**!play**", "Step-by-step instructions to download and play Blackthorn.", false)
                        .AddField("**!launcher**", "Download the Blackthorn Launcher to get started.", false)
                        .AddField("**!player <Name>**", "Shows statistics for the specified player.", false)
                        .AddField("**!bug**", "Information on how to report a bug.", false)
                        .AddField("\u200B", "For further questions, don't hesitate to ask for help in the #support channel!", false)
                        .Build();

                    await message.Channel.SendMessageAsync(embed: embed);
                    return;
                }

                if (content.Equals("!charplaner", StringComparison.OrdinalIgnoreCase) || content.Equals("!char", StringComparison.OrdinalIgnoreCase) || content.Equals("!charplan", StringComparison.OrdinalIgnoreCase))
                {
                    string charplanLink = Properties.BLACKTHORN_CHARPLANER_LINK;
                    var embed = new EmbedBuilder()
                        .WithTitle("Blackthorn Charplaner")
                        .WithThumbnailUrl("https://cdn.discordapp.com/attachments/1121162211453317181/1373389489967206481/Round_background_Tree.png?ex=68322522&is=6830d3a2&hm=86e7bfc8db0c3baf83b65c6d88f40e945f1c0e48ba804b73825951e0e250a697&")
                        .WithColor(Color.DarkPurple)
                        .AddField("\u200B", "Charplan lets you plan your Blackthorn character's class, spec lines, and Realm Abilities before jumping into the game.", false)
                        .AddField("\u200B", $"Explore it here: {charplanLink}", false)
                        .Build();

                    await message.Channel.SendMessageAsync(embed: embed);
                    return;
                }

                if (content.Equals("!wiki", StringComparison.OrdinalIgnoreCase))
                {
                    string wikiLink = Properties.BLACKTHORN_WIKI_LINK;
                    string uiWikiLink = Properties.BLACKTHORN_UI_WIKI_LINK;
                    string standingWikiLink = Properties.BLACKTHORN_REALM_STANDING_WIKI_LINK;
                    string craftingWikiLink = Properties.BLACKTHORN_CRAFTING_WIKI_LINK;
                    string rvrWikiLink = Properties.BLACKTHORN_RVR_WIKI_LINK;

                    var embed = new EmbedBuilder()
                        .WithTitle("Blackthorn Wiki – Your Guide to Everything")
                        .WithThumbnailUrl("https://cdn.discordapp.com/attachments/1121162211453317181/1373389489967206481/Round_background_Tree.png?ex=68322522&is=6830d3a2&hm=86e7bfc8db0c3baf83b65c6d88f40e945f1c0e48ba804b73825951e0e250a697&")
                        .WithColor(Color.DarkBlue)
                        .AddField("**Blackthorn UI & Features**", 
                            $"[Explore the BT Map & UI]({uiWikiLink})\n" +
                            "Learn about the custom interface and map features unique to Blackthorn.", 
                            false)
                        .AddField("**Realm Standing System**", 
                            $"[Swear Your Allegiance]({standingWikiLink})\n" +
                            "Discover rewards for building standing with your chosen realm.", 
                            false)
                        .AddField("**Crafting & Enhancing**", 
                            $"[Master Your Skills]({craftingWikiLink})\n" +
                            "Learn advanced crafting and enhancement mechanics.", 
                            false)
                        .AddField("**RvR Systems**", 
                            $"[Keep Reforging & More]({rvrWikiLink})\n" +
                            "Discover participation systems, contender mechanics, realm porting, relics, scouts & more.", 
                            false)
                        .AddField("\u200B", 
                            $"Need more help? [Check the full wiki]({wikiLink}) or ask in #support!", 
                            false)
                        .Build();

                    await message.Channel.SendMessageAsync(embed: embed);
                    return;
                }

                if (content.Equals("!homepage", StringComparison.OrdinalIgnoreCase) || content.Equals("!home", StringComparison.OrdinalIgnoreCase))
                {
                    string homepageLink = Properties.BLACKTHORN_HOMEPAGE_LINK;
                    var embed = new EmbedBuilder()
                        .WithTitle("Blackthorn Homepage")
                        .WithThumbnailUrl("https://cdn.discordapp.com/attachments/1121162211453317181/1373389489967206481/Round_background_Tree.png?ex=68322522&is=6830d3a2&hm=86e7bfc8db0c3baf83b65c6d88f40e945f1c0e48ba804b73825951e0e250a697&")
                        .WithColor(Color.LightOrange)
                        .AddField("\u200B", "Discover a unique Dark Age of Camelot freeshard blending classic gameplay with innovative custom features like enhanced realm abilities, active RvR, immersive crafting, and balanced progression.", false)
                        .AddField("\u200B", $"{homepageLink}", false)
                        .Build();

                    await message.Channel.SendMessageAsync(embed: embed);
                    return;
                }

                if (content.Equals("!connect", StringComparison.OrdinalIgnoreCase))
                {
                    string connectLink = Properties.BLACKTHORN_CONNECT_LINK;
                    string dlLink =$"https://blackthorn-daoc.com/download";
                    var embed = new EmbedBuilder()
                        .WithTitle("Blackthorn -- How to Connect")
                        .WithThumbnailUrl("https://cdn.discordapp.com/attachments/1121162211453317181/1373389489967206481/Round_background_Tree.png?ex=68322522&is=6830d3a2&hm=86e7bfc8db0c3baf83b65c6d88f40e945f1c0e48ba804b73825951e0e250a697&")
                        .WithColor(Color.LightOrange)
                        .AddField("\u200B", $"Begin your adventure on the Blackthorn DAoC server with the connection guide below:\n[How to Connect]({dlLink})", false)
                        .AddField("\u200B", $"The realm awaits—step forward and make your mark!", false)
                        .Build();

                    await message.Channel.SendMessageAsync(embed: embed);
                    return;
                }

                if (content.Equals("!play", StringComparison.OrdinalIgnoreCase))
                {
                    string megaDlLink = Properties.BLACKTHORN_MEGADOWNLOAD_LINK;
                    string mediaDlLink = Properties.BLACKTHORN_MEDIADOWNLOAD_LINK;
                    string launcherDlLink = Properties.BLACKTHORN_LAUNCHERDOWNLOAD_LINK;
                    string netEightDlLink = Properties.BLACKTHORN_NET8_DOWNLOAD_LINK;

                    string dlLink =$"https://blackthorn-daoc.com/download";

                    var embed = new EmbedBuilder()
                        .WithTitle("Blackthorn – How to Play")
                        .WithThumbnailUrl("https://cdn.discordapp.com/attachments/1393516617832595527/1393522507688050811/7037293.png?ex=68737a78&is=687228f8&hm=9962a2490bf2bfd5ebb6f3416c438cbb5af17c1644708695772ab6c145f48e21&")
                        .WithColor(Color.DarkTeal)
                        .AddField("Getting Started", 
                            $"1. Download the Blackthorn DAoC client from [this link]({dlLink}). \n" +
                            $"   **Important:** Install the game to a folder like `C:\\Games` (or `D:`, `E:`, etc.), **not** to `C:\\Program Files` or `C:\\Program Files (x86)`.", 
                            false)
                        .AddField("\u200B", 
                            $"2. Unzip it.\n" +
                            $"   Open `BlackthornLauncher.exe`, and select your `Blackthorn DAoC` folder.", 
                            false)
                        .AddField("\u200B", 
                            $"3. Enter your account details and click **Login** to connect.\n" +
                            $"   If this is your first account, simply enter your desired credentials and log in.", 
                            false)
                        .Build();

                    await message.Channel.SendMessageAsync(embed: embed);
                    return;
                }

                if (content.Equals("!launcher", StringComparison.OrdinalIgnoreCase))
                {
                    string launcherLink = "https://blackthorn-daoc.com/download";
                    var embed = new EmbedBuilder()
                        .WithTitle("Blackthorn Launcher")
                        .WithThumbnailUrl("https://cdn.discordapp.com/attachments/1121162211453317181/1373389489967206481/Round_background_Tree.png?ex=68322522&is=6830d3a2&hm=86e7bfc8db0c3baf83b65c6d88f40e945f1c0e48ba804b73825951e0e250a697&")
                        .WithColor(Color.DarkTeal)
                        .AddField("\u200B", "Download the Blackthorn Launcher and start your adventure on Blackthorn DAoC!", false)
                        .AddField("\u200B", $"[Download Launcher]({launcherLink})", false)
                        .Build();

                    await message.Channel.SendMessageAsync(embed: embed);
                    return;
                }

                if (content.Equals("!player", StringComparison.OrdinalIgnoreCase))
                {
                    await message.Channel.SendMessageAsync("Please provide a player name after !player command. Usage: !player <Name>");
                    return;
                }

                if (content.StartsWith("!player ", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        string playerName = content.Substring(8).Trim();
                        if (string.IsNullOrEmpty(playerName))
                        {
                            await message.Channel.SendMessageAsync("Please provide a player name after !player command. Usage: !player <Name>");
                            return;
                        }

                        var character = GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column("Name").IsEqualTo(playerName));

                        if (character == null)
                        {
                            await message.Channel.SendMessageAsync("Player not found.");
                            return;
                        }

                        var realmpoints = character.RealmPoints;
                        var (realmName, realmColor) = GetRealmNameAndColor(character.Realm);
                        var level = character.Level;
                        string guildName = "";
                        if (!string.IsNullOrEmpty(character.GuildID))
                        {
                            var guild = GuildMgr.GetGuildByGuildID(character.GuildID);
                            guildName = guild?.Name ?? "";
                        }
                        var className = ((eCharacterClass)character.Class).ToString();
                        var raceName = ((eRace)character.Race).ToString();
                        var lastname = character.LastName ?? "";
                        var realmLevel = character.RealmLevel;
                        int rank = (realmLevel / 10) + 1;
                        int rLevel = realmLevel % 10;
                        string realmRank = $"RR{rank}L{rLevel}";
                        long currentRP = character.CurrentWeekRps;
                        long lastWeekRP = character.LastWeekRps;
                        long currentMonthRP = character.CurrentMonthRps;
                        long lastMonthRP = character.LastMonthRps;
                        int deathTotal = character.DeathsPvP;
                        int deathsThisWeek = character.CurrentWeekDeathsPvP;
                        int deathsLastWeek = character.LastWeekDeathsPvP;
                        int deathsThisMonth = character.CurrentMonthDeathsPvP;
                        int deathsLastMonth= character.LastMonthDeathsPvP;                          
                        var embed = new EmbedBuilder()
                        .WithTitle($"{character.Name} {lastname}")
                        .WithThumbnailUrl("https://cdn.discordapp.com/attachments/1121162211453317181/1373389489967206481/Round_background_Tree.png?ex=68322522&is=6830d3a2&hm=86e7bfc8db0c3baf83b65c6d88f40e945f1c0e48ba804b73825951e0e250a697&")
                        .WithColor(realmColor)
                        .AddField("Player Statistics",
                            $"Guild: {(string.IsNullOrEmpty(guildName) ? "none" : $"<{guildName}>")}\n" +
                            $"Level: {level}\n" +
                            $"Class: {className}\n" +
                            $"Race: {raceName}\n" +
                            $"Realm: {realmName}\n" +
                            $"Realm Rank: {realmRank}\n" +
                            $"Total Realmpoints: {realmpoints}\n" +
                            $"Last Week RPs: {lastWeekRP}",
                            false)
                        .Build();

                        await message.Channel.SendMessageAsync(embed: embed);
                        return;

                    }
                    catch (Exception ex)
                    {
                        log.Error("DISCORD ERROR -- Database connect isn`t working:  " + ex.Message);
                        await SendDirectMessage(userId, "DISCORD ERROR -- Database connect isn`t working: " + ex.Message);
                        return;
                    }
                }

                if (content.Equals("!bug", StringComparison.OrdinalIgnoreCase))
                {
                    var embed = new EmbedBuilder()
                        .WithTitle("Blackthorn Bug Reports")
                        .WithThumbnailUrl("https://cdn.discordapp.com/attachments/1121162211453317181/1373389489967206481/Round_background_Tree.png?ex=68322522&is=6830d3a2&hm=86e7bfc8db0c3baf83b65c6d88f40e945f1c0e48ba804b73825951e0e250a697&")
                        .WithColor(Color.DarkRed)
                        .AddField("How to Report a Bug", 
                            "Please log into the game and use the **/bug** window to report issues. Bug reports submitted this way help us track and fix problems more effectively.", 
                            false)
                        .AddField("What Makes a Good Bug Report?", 
                            "To be considered, bug reports must include sufficient detail to allow us to reproduce and verify the problem. This includes, where applicable:\n\n" +
                            "• **Clear description** of the issue\n" +
                            "• **Detailed, step-by-step reproduction instructions**\n" +
                            "• **Expected behavior** versus **actual behavior**\n" +
                            "• **Relevant screenshots, logs, or videos**\n" +
                            "• **Supporting sources** or references (such as patch notes, videos, or documentation) when claiming classic behavior or mechanics",
                            false)
                        .AddField("Note", 
                            "Bug reports that lack sufficient detail, are not reproducible, or do not contain adequate supporting information will be closed without investigation.",
                            false)
                        .Build();

                    await message.Channel.SendMessageAsync(embed: embed);
                    return;
                }

            }
            catch (Exception ex)
            {
                log.Error($"Error handling Discord message received event: {ex.Message}", ex);
            }
        }

        private static (string Name, Color Color) GetRealmNameAndColor(int realm)
        {
            switch (realm)
            {
                case 1: return ("Albion", Color.Red);
                case 2: return ("Midgard", Color.Blue);
                case 3: return ("Hibernia", Color.Green);
                default: return ("Unknown", Color.LightGrey);
            }
        }

        /// <summary>
        /// Processes a message in the Discord link channel
        /// </summary>
        private static async Task ProcessDiscordLinkMessage(string userId, string username, string content)
        {
            try
            {
                DiscordSocketClient discordClient = Volatile.Read(ref _client);
                if (discordClient == null)
                    return;

                // Get the link channel
                var linkChannel = discordClient.GetChannel(ulong.Parse(Properties.DISCORD_LINK_CHANNEL_ID))
                    as IMessageChannel;
                if (linkChannel == null)
                {
                    log.Error("Could not find Discord link channel");
                    return;
                }

                // Check if the content is a 6-digit code
                if (!content.All(a => char.IsDigit(a)) || content.Length != 6)
                {
                    // Send a message to the link channel mentioning the user
                    await linkChannel.SendMessageAsync(
                        $"<@{userId}> Please enter a valid 6-digit code to link your Discord account to your game account."
                    );
                    return;
                }

                // Directly look up the account name using the code as key
                string matchedAccount = BTCache.Get<string>($"discord_link_{content}");


                if (matchedAccount == null)
                {
                    // Code not found, send a message to the link channel mentioning the user
                    await linkChannel.SendMessageAsync(
                        $"<@{userId}> The code you entered is invalid or has expired. Please generate a new code in the game using the `/discord` command..."
                    );
                    return;
                }

                // Check if the code has expired
                string expiryStr = BTCache.Get<string>($"discord_link_expiry_{content}");

                if (string.IsNullOrEmpty(expiryStr) || DateTime.Parse(expiryStr) < DateTime.UtcNow)
                {
                    // Code expired, send a message to the link channel mentioning the user
                    await linkChannel.SendMessageAsync(
                        $"<@{userId}> The code you entered has expired. Please generate a new code in the game using the `/discord` command."
                    );
                    return;
                }
                GameClient client = ClientService.Instance.GetClientFromAccountName(matchedAccount);
                if (client?.Player == null)
                {
                    await linkChannel.SendMessageAsync(
                        $"<@{userId}> You need to be logged in"
                    );
                    return;
                }
                BTPlayer player = client.Player as BTPlayer;

                if (player.AccountSettings == null)
                {
                    // Account settings missing, send a message to the link channel mentioning the user
                    await linkChannel.SendMessageAsync(
                        $"<@{userId}> Account settings missing. Please contact an administrator."
                    );
                    return;
                }

                // Link the Discord account to the game account
                player.AccountSettings.DiscordID = userId;
                player.AccountSettings.DiscordUsername = username;
                player.AccountSettings.Dirty = true;
                GameServer.Database.SaveObject(player.AccountSettings);

                // Clear the cache entries
                BTCache.Remove($"discord_link_{content}");
                BTCache.Remove($"discord_link_expiry_{content}");

                // Send a confirmation DM to the user through the bounded Discord queue.
                await SendDirectMessage(
                    userId,
                    "Your Discord account has been successfully linked to your game account!").ConfigureAwait(false);

                log.Info($"Discord account {userId} ({username}) linked to account {matchedAccount}");
            }
            catch (Exception ex)
            {
                log.Error($"Error processing Discord link message: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Sends a direct message to a Discord user
        /// </summary>
        /// <param name="discordUserId">The Discord user ID to send the message to</param>
        /// <param name="message">The message to send</param>
        /// <returns>True if the message was sent successfully, false otherwise</returns>
        public static Task<bool> SendDirectMessage(string discordUserId, string message)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled ||
                Volatile.Read(ref _isInitialized) == 0 ||
                Volatile.Read(ref _client) == null)
            {
                log.Error("Discord Gateway service not initialized");
                return Task.FromResult(false);
            }

            if (string.IsNullOrEmpty(discordUserId) || string.IsNullOrEmpty(message))
            {
                log.Error("Discord user ID or message is empty");
                return Task.FromResult(false);
            }

            if (!ulong.TryParse(discordUserId, out _))
            {
                LogDiscordWarning($"Discord user ID is invalid: {discordUserId}");
                return Task.FromResult(false);
            }

            return TryQueueDirectMessage(discordUserId, message);
        }
    }
}
