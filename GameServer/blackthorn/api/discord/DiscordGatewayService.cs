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
        private const string HouseRentThumbnailUrl = "https://blackthorn-daoc.com/houserent.webp";
        private static long _droppedNotificationMessages;
        private static long _lastDiscordWarningTick;

        public static bool IsInitialized => Volatile.Read(ref _isInitialized) != 0;

        private sealed class DiscordNotificationWorkItem
        {
            private DiscordNotificationWorkItem(
                string discordUserId,
                string directMessage,
                Discord.Embed embed,
                bool suppressNotifications,
                TaskCompletionSource<bool> completion)
            {
                DiscordUserId = discordUserId;
                DirectMessage = directMessage;
                Embed = embed;
                SuppressNotifications = suppressNotifications;
                Completion = completion;
            }

            public static DiscordNotificationWorkItem ForDirectMessage(
                string discordUserId,
                string message,
                TaskCompletionSource<bool> completion) =>
                new(discordUserId, message, null, false, completion);

            public static DiscordNotificationWorkItem ForDirectEmbed(
                string discordUserId,
                Discord.Embed embed) =>
                new(discordUserId, null, embed, true, null);

            public string DiscordUserId { get; }
            public string DirectMessage { get; }
            public Discord.Embed Embed { get; }
            public bool SuppressNotifications { get; }
            public TaskCompletionSource<bool> Completion { get; }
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

            var guildUser = message.Author as SocketGuildUser ?? guildChannel.Guild.GetUser(message.Author.Id);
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
                    AlwaysDownloadUsers = false
                };

                DiscordSocketClient client = new(config);
                Volatile.Write(ref _client, client);

                // Set up event handlers
                client.Log += LogAsync;
                client.Ready += ReadyAsync;
                client.MessageReceived += MessageReceivedAsync;
                client.InteractionCreated += InteractionCreatedAsync;
                client.ButtonExecuted += DiscordGroupPlanner.HandleComponentAsync;
                client.SelectMenuExecuted += DiscordGroupPlanner.HandleComponentAsync;

                // Start the client
                await client.LoginAsync(TokenType.Bot, Properties.DISCORD_BOT_TOKEN);
                await client.StartAsync();

                Channel<DiscordNotificationWorkItem> notificationQueue = CreateNotificationQueue();
                CancellationTokenSource notificationCancellation = _cancellationTokenSource;
                Volatile.Write(ref _notificationQueue, notificationQueue);
                _notificationWorker = Task.Run(() => ProcessNotificationQueueAsync(
                    notificationQueue,
                    client,
                    notificationCancellation.Token));

                Volatile.Write(ref _isInitialized, 1);
                log.Info("Discord Gateway service initialized successfully");
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _isInitialized, 0);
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
            string thumbnailUrl = null,
            Color? colorOverride = null) =>
            DiscordNotificationBotService.TrySendNotificationMessage(
                notificationGroup,
                text,
                realm,
                subject,
                thumbnailUrl,
                colorOverride);

        public static bool TrySendRelicGateNotification(
            eRealm templeRealm,
            eRelicType relicType,
            bool opened,
            string message) =>
            DiscordNotificationBotService.TrySendRelicGateNotification(
                templeRealm,
                relicType,
                opened,
                message);

        public static bool TrySendDarknessFallsNotification(
            eRealm previousOwner,
            eRealm newOwner) =>
            DiscordNotificationBotService.TrySendDarknessFallsNotification(
                previousOwner,
                newOwner);

        /// <summary>
        /// Queues a house-rent reminder as a direct-message embed. The caller is
        /// responsible for deciding whether the recipient is allowed to pay rent.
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
                Volatile.Read(ref _isInitialized) == 0 ||
                Volatile.Read(ref _client) == null ||
                string.IsNullOrWhiteSpace(discordUserId) ||
                !ulong.TryParse(discordUserId, out _))
                return false;

            Discord.Embed embed = BuildHouseRentReminderEmbed(
                guildHouse,
                houseNumber,
                realm,
                areaName,
                timeRemaining);
            return TryQueueDirectEmbed(discordUserId, embed);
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

        private static bool TryQueueDirectEmbed(string discordUserId, Discord.Embed embed)
        {
            if (embed == null)
                return false;

            Channel<DiscordNotificationWorkItem> notificationQueue = Volatile.Read(ref _notificationQueue);
            if (notificationQueue != null && notificationQueue.Writer.TryWrite(
                    DiscordNotificationWorkItem.ForDirectEmbed(discordUserId, embed)))
                return true;

            long dropped = Interlocked.Increment(ref _droppedNotificationMessages);
            if (dropped == 1 || dropped % 100 == 0)
                log.Warn($"Dropped {dropped} Discord messages because the delivery queue is full.");

            return false;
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
            Channel<DiscordNotificationWorkItem> queue,
            DiscordSocketClient client,
            CancellationToken cancellationToken)
        {
            ChannelReader<DiscordNotificationWorkItem> reader = queue.Reader;
            try
            {
                await foreach (DiscordNotificationWorkItem workItem in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                {
                    bool sent = await SendDirectMessageCoreAsync(
                        client,
                        workItem.DiscordUserId,
                        workItem.DirectMessage,
                        workItem.Embed,
                        workItem.SuppressNotifications,
                        cancellationToken).ConfigureAwait(false);
                    workItem.Completion?.TrySetResult(sent);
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

                // Do not leave a completed worker behind a writable queue.
                Interlocked.CompareExchange(ref _notificationQueue, null, queue);
                queue.Writer.TryComplete();
            }
        }

        private static async Task<bool> SendDirectMessageCoreAsync(
            DiscordSocketClient client,
            string discordUserId,
            string message,
            Discord.Embed embed,
            bool suppressNotifications,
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

                var user = await client.GetUserAsync(
                    userId,
                    new RequestOptions { CancelToken = cancellationToken })
                    .ConfigureAwait(false);
                if (user == null)
                {
                    LogDiscordWarning($"Could not find Discord user with ID {discordUserId}");
                    return false;
                }

                if (embed != null)
                {
                    IMessageChannel directMessageChannel = await user.CreateDMChannelAsync(
                        new RequestOptions { CancelToken = cancellationToken })
                        .ConfigureAwait(false);
                    await directMessageChannel.SendMessageAsync(
                        embed: embed,
                        flags: suppressNotifications ? MessageFlags.SuppressNotification : MessageFlags.None,
                        options: new RequestOptions { CancelToken = cancellationToken })
                        .ConfigureAwait(false);
                }
                else
                {
                    await user.SendMessageAsync(
                        text: message,
                        options: new RequestOptions { CancelToken = cancellationToken })
                        .ConfigureAwait(false);
                }
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return false;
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

        public static Task NotifyDragonKill(GameEpicBoss dragon, GamePlayer killer) =>
            DiscordNotificationBotService.NotifyDragonKill(dragon, killer);

        public static Task NotifyCapturedKeep(KeepEventArgs e, GamePlayer player) =>
            DiscordNotificationBotService.NotifyCapturedKeep(e, player);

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
                    await worker.ConfigureAwait(false);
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

            if (string.Equals(commandName, "btgrp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(commandName, "grp", StringComparison.OrdinalIgnoreCase))
            {
                await DiscordGroupPlanner.HandleSlashAsync(command).ConfigureAwait(false);
                return;
            }

            log.Debug($"Ignoring unhandled Discord slash command /{commandName}.");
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
            await DiscordGroupPlanner.RegisterAsync(client);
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

        private static Discord.Embed BuildHouseRentReminderEmbed(
            bool guildHouse,
            int houseNumber,
            eRealm realm,
            string areaName,
            TimeSpan timeRemaining)
        {
            (string realmName, Color realmColor) = GetRealmNameAndColor((int)realm);
            string houseUrl = $"https://eden-daoc.net/mobs?h={houseNumber}";
            string safeAreaName = EscapeDiscordMarkdown(
                string.IsNullOrWhiteSpace(areaName) ? "Unknown area" : areaName);
            string safeRealmName = EscapeDiscordMarkdown(realmName);
            string houseType = guildHouse ? "Guild House" : "Personal House";
            (long days, long hours, long minutes) = FormatRentTimeRemaining(timeRemaining);
            string description =
                $"The {(guildHouse ? "guild " : string.Empty)}house [**{houseNumber}**]({houseUrl}) " +
                $"in **{safeRealmName}**/{safeAreaName} has **{days}** days " +
                $"**{hours}** hours **{minutes}** minutes left before you have to pay or lose your house. " +
                "Your house will be repossessed if the rent is not paid.";

            return new EmbedBuilder()
                .WithTitle($"{houseType} rent is due!")
                .WithUrl(houseUrl)
                .WithDescription(description)
                .WithColor(realmColor)
                .WithThumbnailUrl(HouseRentThumbnailUrl)
                .AddField("When", $"<t:{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}:R>", false)
                .Build();
        }

        private static (long Days, long Hours, long Minutes) FormatRentTimeRemaining(TimeSpan timeRemaining)
        {
            long totalMinutes = Math.Max(0, timeRemaining.Ticks / TimeSpan.TicksPerMinute);
            long days = totalMinutes / (24 * 60);
            long hours = totalMinutes / 60 % 24;
            long minutes = totalMinutes % 60;
            return (days, hours, minutes);
        }

        private static string EscapeDiscordMarkdown(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "Unknown";

            System.Text.StringBuilder builder = new(value.Length + 8);
            foreach (char character in value)
            {
                if (character is '\\' or '*' or '_' or '~' or '`' or '|' or '>' or '[' or ']' or '(' or ')')
                    builder.Append('\\');

                builder.Append(character);
            }

            return builder.ToString();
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
