using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.ServerProperties;
using Newtonsoft.Json;
using DOL.GS.Scripts.discord;
namespace DOL.GS.Services
{
    public static class DiscordService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        private static readonly HttpClient httpClient = new HttpClient();

        // Discord API endpoints
        private const string DiscordApiBaseUrl = "https://discord.com/api/v10";

        /// <summary>
        /// Initializes the Discord service
        /// </summary>
        public static async Task Initialize()
        {
            try
            {
                if (!DiscordRuntimeSettings.NotificationsEnabled)
                    return;

                // Initialize the Discord Gateway service
                await DiscordGatewayService.Initialize();

                // Create the Discord link channel if it doesn't exist
                await EnsureDiscordLinkChannelExists();

                log.Info("Discord service initialized successfully");
            }
            catch (Exception ex)
            {
                log.Error($"Error initializing Discord service: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Ensures that the Discord link channel exists
        /// </summary>
        private static async Task EnsureDiscordLinkChannelExists()
        {
            try
            {
                if (string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_LINK_CHANNEL_ID) ||
                    string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_BOT_TOKEN))
                {
                    log.Error("Discord link channel ID or bot token not configured");
                    return;
                }

                // Check if the channel exists
                var getChannelUrl = $"{DiscordApiBaseUrl}/channels/{ServerProperties.Properties.DISCORD_LINK_CHANNEL_ID}";

                httpClient.DefaultRequestHeaders.Clear();
                httpClient.DefaultRequestHeaders.Add("Authorization", $"Bot {ServerProperties.Properties.DISCORD_BOT_TOKEN}");

                var response = await httpClient.GetAsync(getChannelUrl);

                // If channel doesn't exist and we have a guild ID, create it
                if (!response.IsSuccessStatusCode && !string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_GUILD_ID))
                {
                    log.Info("Discord link channel doesn't exist, creating it");

                    // Create the channel
                    var createChannelUrl = $"{DiscordApiBaseUrl}/guilds/{ServerProperties.Properties.DISCORD_GUILD_ID}/channels";

                    var channelRequest = new
                    {
                        name = "discord-link",
                        type = 0, // GUILD_TEXT
                        topic = "Link your Discord account to your game account",
                        permission_overwrites = new[]
                        {
                            new
                            {
                                id = ServerProperties.Properties.DISCORD_GUILD_ID, // @everyone role
                                type = 0, // role
                                allow = "0",
                                deny = "2048" // Deny embed links permission to hide message content
                            }
                        }
                    };

                    var content = new StringContent(
                        JsonConvert.SerializeObject(channelRequest),
                        Encoding.UTF8,
                        "application/json"
                    );

                    httpClient.DefaultRequestHeaders.Clear();
                    httpClient.DefaultRequestHeaders.Add("Authorization", $"Bot {ServerProperties.Properties.DISCORD_BOT_TOKEN}");

                    var createResponse = await httpClient.PostAsync(createChannelUrl, content);
                    var responseBody = await createResponse.Content.ReadAsStringAsync();

                    if (!createResponse.IsSuccessStatusCode)
                    {
                        log.Error($"Failed to create Discord link channel: {responseBody}");
                        return;
                    }

                    // Parse the response to get the channel ID
                    var channelResponse = JsonConvert.DeserializeObject<Dictionary<string, object>>(responseBody);
                    var channelId = channelResponse["id"].ToString();

                    // Update the server property
                    ServerProperties.Properties.DISCORD_LINK_CHANNEL_ID = channelId;

                    // Send initial message to the channel
                    await SendMessageToChannel(channelId, "**Discord Account Linking**\n\nTo link your Discord account to your game account:\n\n1. Use the `/discord` command in-game to get a 6-digit code\n2. Enter the code in this channel\n3. Your accounts will be linked automatically\n\nNote: This channel will not show any messages to keep your code private.");

                    log.Info($"Created Discord link channel with ID {channelId}");
                }
                else if (response.IsSuccessStatusCode)
                {
                    log.Info("Discord link channel already exists");
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error ensuring Discord link channel exists: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Shuts down the Discord service
        /// </summary>
        public static async Task Shutdown()
        {
            try
            {
                // Shutdown the Discord Gateway service
                await DiscordGatewayService.Shutdown();
                log.Info("Discord service shut down successfully");
            }
            catch (Exception ex)
            {
                log.Error($"Error shutting down Discord service: {ex.Message}", ex);
            }
        }


        /// <summary>
        /// Creates a new thread in the bug reports channel for a ticket
        /// </summary>
        /// <param name="ticket">The ticket to create a thread for</param>
        /// <returns>The ID of the created thread, or null if creation failed</returns>
        public static async Task<string> CreateThreadForTicket(DBTicket ticket)
        {
            try
            {
                if (!DiscordRuntimeSettings.NotificationsEnabled)
                    return null;

                if (string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_BUG_REPORTS_CHANNEL_ID) || string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_BOT_TOKEN))
                {
                    log.Error("Discord bug reports channel ID or bot token not configured");
                    return null;
                }

                // Create the thread
                var createThreadUrl = $"{DiscordApiBaseUrl}/channels/{ServerProperties.Properties.DISCORD_BUG_REPORTS_CHANNEL_ID}/threads";

                log.Info($"createThreadUrl {createThreadUrl}");
                log.Info($"ServerProperties.Properties.DISCORD_BOT_TOKEN {ServerProperties.Properties.DISCORD_BOT_TOKEN}");
                var threadRequest = new
                {
                    name = $"{ticket.Title}",
                    type = 11, // GUILD_PUBLIC_THREAD
                    auto_archive_duration = 10080 // 1 week in minutes
                };

                var content = new StringContent(
                    JsonConvert.SerializeObject(threadRequest),
                    Encoding.UTF8,
                    "application/json"
                );

                httpClient.DefaultRequestHeaders.Clear();
                httpClient.DefaultRequestHeaders.Add("Authorization", $"Bot {ServerProperties.Properties.DISCORD_BOT_TOKEN}");

                var response = await httpClient.PostAsync(createThreadUrl, content);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    log.Error($"Failed to create Discord thread: {responseBody}");
                    return null;
                }

                // Parse the response to get the thread ID
                var threadResponse = JsonConvert.DeserializeObject<Dictionary<string, object>>(responseBody);
                var threadId = threadResponse["id"].ToString();

                // Send the initial message with ticket details
                await SendMessageToThread(threadId, FormatTicketDescription(ticket));

                // Log success
                log.Info($"Created Discord thread {threadId} for ticket {ticket.ID}");

                return threadId;
            }
            catch (Exception ex)
            {
                log.Error($"Error creating Discord thread: {ex.Message}", ex);
                return null;
            }
        }

        /// <summary>
        /// Sends a message to a Discord channel
        /// </summary>
        /// <param name="channelId">The ID of the channel</param>
        /// <param name="message">The message to send</param>
        /// <returns>True if the message was sent successfully</returns>
        public static async Task<bool> SendMessageToChannel(string channelId, string message)
        {
            try
            {
                if (!DiscordRuntimeSettings.NotificationsEnabled)
                    return false;

                if (string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_BOT_TOKEN))
                {
                    log.Error("Discord bot token not configured");
                    return false;
                }

                var sendMessageUrl = $"{DiscordApiBaseUrl}/channels/{channelId}/messages";

                var messageRequest = new
                {
                    content = message
                };

                var content = new StringContent(
                    JsonConvert.SerializeObject(messageRequest),
                    Encoding.UTF8,
                    "application/json"
                );

                httpClient.DefaultRequestHeaders.Clear();
                httpClient.DefaultRequestHeaders.Add("Authorization", $"Bot {ServerProperties.Properties.DISCORD_BOT_TOKEN}");

                var response = await httpClient.PostAsync(sendMessageUrl, content);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    log.Error($"Failed to send Discord message: {responseBody}");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Error sending Discord message: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Sends a message to a Discord thread
        /// </summary>
        /// <param name="threadId">The ID of the thread</param>
        /// <param name="message">The message to send</param>
        /// <returns>True if the message was sent successfully</returns>
        public static async Task<bool> SendMessageToThread(string threadId, string message)
        {
            // Thread channels are just channels, so we can reuse the SendMessageToChannel method
            return await SendMessageToChannel(threadId, message);
        }

        /// <summary>
        /// Formats a ticket description for Discord
        /// </summary>
        /// <param name="ticket">The ticket to format</param>
        /// <param name="isUpdate">Whether this is an update to an existing ticket</param>
        /// <returns>Formatted message for Discord</returns>
        private static string FormatTicketDescription(DBTicket ticket, bool isUpdate = false)
        {
            var sb = new StringBuilder();

            sb.AppendLine(isUpdate ? "**Bug Report Updated**" : "**New Bug Report**");
            sb.AppendLine($"**Title:** {ticket.Title}");
            sb.AppendLine($"**Reported By:** {GetTicketReporterName(ticket)}");
            
            // Only include creation date for new tickets, not updates
            if (!isUpdate)
            {
                sb.AppendLine($"**Created At:** {ticket.CreatedAt}");
            }
            
            sb.AppendLine();
            sb.AppendLine("**Description:**");
            sb.AppendLine(ticket.Description);

            DBTicketMetadata metadata = DBTicketMetadata.FromJson(ticket.Metadata);
            if (metadata != null)
            {
                sb.AppendLine();
                sb.AppendLine("**Metadata:**");
                sb.AppendLine("```json");
                sb.AppendLine(JsonConvert.SerializeObject(new
                {
                    metadata.ClassID,
                    metadata.ClassSpecs,
                    metadata.RealmID,
                    metadata.Level,
                    ScreenshotCount = metadata.Screenshots?.Count ?? 0
                }));
                sb.AppendLine("```");

                if (metadata.Screenshots?.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("**Screenshots:**");
                    foreach (string screenshot in metadata.Screenshots.Where(s => !string.IsNullOrWhiteSpace(s)))
                    {
                        sb.AppendLine(screenshot.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                            ? screenshot
                            : "[stored on ticket]");
                    }
                }
            }

            return sb.ToString();
        }

        private static string GetTicketReporterName(DBTicket ticket)
        {
            if (ticket == null)
                return string.Empty;

            string fallbackName = !string.IsNullOrWhiteSpace(ticket.OwnerName)
                ? ticket.OwnerName
                : ticket.OwnerID;

            bool isGameTicket = string.Equals(ticket.OwnerType, "game", StringComparison.OrdinalIgnoreCase);
            bool isWebsiteTicket = string.Equals(ticket.OwnerType, "website", StringComparison.OrdinalIgnoreCase);
            if (!isGameTicket && !isWebsiteTicket)
                return fallbackName;

            string accountName = ticket.OwnerID;
            if (isGameTicket && !string.IsNullOrWhiteSpace(ticket.OwnerID))
            {
                DbCoreCharacter character = BTUtils.GetPlayer(ticket.OwnerID);
                if (!string.IsNullOrWhiteSpace(character?.AccountName))
                    accountName = character.AccountName;
            }

            if (string.IsNullOrWhiteSpace(accountName))
                return fallbackName;

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
            return string.IsNullOrWhiteSpace(account?.DisplayName)
                ? accountName
                : account.DisplayName.Trim();
        }

        /// <summary>
        /// Processes a message from a Discord thread and creates a ticket comment
        /// </summary>
        /// <param name="threadId">The ID of the thread</param>
        /// <param name="userId">The Discord user ID of the message author</param>
        /// <param name="username">The Discord username of the message author</param>
        /// <param name="content">The message content</param>
        /// <returns>True if the comment was created successfully</returns>
        public static async Task<bool> ProcessThreadMessage(string threadId, string userId, string username, string content)
        {
            try
            {
                // Find the ticket with this thread ID
                var ticket = GameServer.Database.SelectObject<DBTicket>(
                    DB.Column("DiscordThreadID").IsEqualTo(threadId)
                );

                if (ticket == null)
                {
                    log.Info($"No ticket found for Discord thread {threadId}");
                    return false;
                }

                // Create a comment on the ticket
                var comment = new DBTicketComment
                {
                    TicketID = ticket.ID,
                    OwnerID = $"{userId}",
                    OwnerType = "discord",
                    OwnerName = username,
                    Text = content,
                    IsInternal = false,
                    CreatedAt = DateTime.UtcNow
                };

                GameServer.Database.AddObject(comment);

                // Create document to insert into Typesense
                var document = new Dictionary<string, object>
                {
                    { "id", comment.ObjectId },
                    { "ticket_id", comment.TicketID },
                    { "owner_id", comment.OwnerID },
                    { "owner_type", "discord" },
                    { "owner_name", username },
                    { "text", comment.Text },
                    { "created_at", ((DateTimeOffset)comment.CreatedAt).ToUnixTimeSeconds() }
                };

                // Insert document into Typesense
                await TypesenseService.CreateDocument("ticketcomments", document);
                log.Info($"Comment from Discord thread added to ticket {ticket.ID}");
                await TicketNotificationService.NotifyComment(ticket, comment);

                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Error processing Discord thread message: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Updates a bug's information in its Discord thread
        /// </summary>
        /// <param name="ticket">The ticket to update</param>
        /// <returns>True if the update was successful</returns>
        public static async Task<bool> UpdateBugInDiscord(DBTicket ticket)
        {
            try
            {
                if (!DiscordRuntimeSettings.NotificationsEnabled)
                    return false;

                if (string.IsNullOrEmpty(ticket.DiscordThreadID) || string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_BOT_TOKEN))
                {
                    log.Error("Discord thread ID or bot token not configured");
                    return false;
                }

                // Get the first message in the thread (which contains the bug description)
                var getMessagesUrl = $"{DiscordApiBaseUrl}/channels/{ticket.DiscordThreadID}/messages?limit=1";

                httpClient.DefaultRequestHeaders.Clear();
                httpClient.DefaultRequestHeaders.Add("Authorization", $"Bot {ServerProperties.Properties.DISCORD_BOT_TOKEN}");

                var response = await httpClient.GetAsync(getMessagesUrl);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    log.Error($"Failed to get Discord thread messages: {responseBody}");
                    return false;
                }

                // Parse the response to get the first message ID
                var messages = JsonConvert.DeserializeObject<List<Dictionary<string, object>>>(responseBody);
                if (messages == null || messages.Count == 0)
                {
                    // No messages found, send a new message with the updated information
                    return await SendMessageToThread(ticket.DiscordThreadID, FormatTicketDescription(ticket, true));
                }

                var firstMessage = messages[0];
                var messageId = firstMessage["id"].ToString();
                var authorId = firstMessage["author"]?.ToString();

                // Check if the first message was sent by our bot
                var botId = await GetBotUserId();
                if (botId != null && authorId == botId)
                {
                    // Update the message with the new ticket information
                    var updateMessageUrl = $"{DiscordApiBaseUrl}/channels/{ticket.DiscordThreadID}/messages/{messageId}";

                    var messageRequest = new
                    {
                        content = FormatTicketDescription(ticket, true)
                    };

                    var content = new StringContent(
                        JsonConvert.SerializeObject(messageRequest),
                        Encoding.UTF8,
                        "application/json"
                    );

                    httpClient.DefaultRequestHeaders.Clear();
                    httpClient.DefaultRequestHeaders.Add("Authorization", $"Bot {ServerProperties.Properties.DISCORD_BOT_TOKEN}");

                    var updateResponse = await httpClient.PatchAsync(updateMessageUrl, content);
                    var updateResponseBody = await updateResponse.Content.ReadAsStringAsync();

                    if (!updateResponse.IsSuccessStatusCode)
                    {
                        log.Error($"Failed to update Discord message: {updateResponseBody}");
                        return false;
                    }

                    log.Info($"Updated Discord thread message for ticket {ticket.ID}");
                    return true;
                }
                else
                {
                    // First message wasn't sent by our bot, send a new message
                    var updateMessage = FormatTicketDescription(ticket, true);
                    return await SendMessageToThread(ticket.DiscordThreadID, updateMessage);
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error updating Discord thread: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Gets the bot's user ID from Discord
        /// </summary>
        /// <returns>The bot's user ID, or null if it couldn't be retrieved</returns>
        private static async Task<string> GetBotUserId()
        {
            try
            {
                if (!DiscordRuntimeSettings.NotificationsEnabled)
                    return null;

                if (string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_BOT_TOKEN))
                {
                    return null;
                }

                var getMeUrl = $"{DiscordApiBaseUrl}/users/@me";

                httpClient.DefaultRequestHeaders.Clear();
                httpClient.DefaultRequestHeaders.Add("Authorization", $"Bot {ServerProperties.Properties.DISCORD_BOT_TOKEN}");

                var response = await httpClient.GetAsync(getMeUrl);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    log.Error($"Failed to get bot user ID: {responseBody}");
                    return null;
                }

                var meResponse = JsonConvert.DeserializeObject<Dictionary<string, object>>(responseBody);
                return meResponse["id"].ToString();
            }
            catch (Exception ex)
            {
                log.Error($"Error getting bot user ID: {ex.Message}", ex);
                return null;
            }
        }
    }

}
