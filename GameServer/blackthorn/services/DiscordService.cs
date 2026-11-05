using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.ServerProperties;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using DOL.GS.Scripts.discord;
namespace DOL.GS.Services
{
    public static class DiscordService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        private static readonly HttpClient httpClient = new HttpClient();
        private static readonly SemaphoreSlim LifecycleGate = new(1, 1);
        private static string botUserId;

        // Discord API endpoints
        private const string DiscordApiBaseUrl = "https://discord.com/api/v10";

        private static HttpRequestMessage CreateRequest(
            HttpMethod method,
            string url,
            HttpContent content = null)
        {
            var request = new HttpRequestMessage(method, url)
            {
                Content = content
            };
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bot",
                ServerProperties.Properties.DISCORD_BOT_TOKEN);
            return request;
        }

        /// <summary>
        /// Initializes the Discord service
        /// </summary>
        public static async Task Initialize()
        {
            await LifecycleGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!DiscordRuntimeSettings.NotificationsEnabled)
                    return;

                // The legacy Discord bot and the dedicated notification bot are
                // separate clients with separate tokens.
                await DiscordGatewayService.Initialize();
                await DiscordNotificationBotService.Initialize();

                log.Info("Discord service initialized successfully");
            }
            catch (Exception ex)
            {
                log.Error($"Error initializing Discord service: {ex.Message}", ex);
            }
            finally
            {
                LifecycleGate.Release();
            }
        }

        /// <summary>
        /// Shuts down the Discord service
        /// </summary>
        public static async Task Shutdown()
        {
            await LifecycleGate.WaitAsync().ConfigureAwait(false);
            try
            {
                // Shut down both Discord clients.
                await DiscordNotificationBotService.Shutdown();
                await DiscordGatewayService.Shutdown();
                log.Info("Discord service shut down successfully");
            }
            catch (Exception ex)
            {
                log.Error($"Error shutting down Discord service: {ex.Message}", ex);
            }
            finally
            {
                LifecycleGate.Release();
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
                var threadRequest = new
                {
                    name = $"{ticket.Title}",
                    type = 11, // GUILD_PUBLIC_THREAD
                    auto_archive_duration = 10080 // 1 week in minutes
                };

                using var content = new StringContent(
                    JsonConvert.SerializeObject(threadRequest),
                    Encoding.UTF8,
                    "application/json"
                );
                using var request = CreateRequest(HttpMethod.Post, createThreadUrl, content);
                using var response = await httpClient.SendAsync(request);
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

                using var content = new StringContent(
                    JsonConvert.SerializeObject(messageRequest),
                    Encoding.UTF8,
                    "application/json"
                );
                using var request = CreateRequest(HttpMethod.Post, sendMessageUrl, content);
                using var response = await httpClient.SendAsync(request);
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
        /// Sends a Discord embed to a channel.
        /// </summary>
        public static async Task<bool> SendEmbedToChannel(string channelId, object embed)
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
                var messageRequest = new { embeds = new[] { embed }, allowed_mentions = new { parse = Array.Empty<string>() } };
                using var content = new StringContent(
                    JsonConvert.SerializeObject(messageRequest),
                    Encoding.UTF8,
                    "application/json"
                );
                using var request = CreateRequest(HttpMethod.Post, sendMessageUrl, content);
                using var response = await httpClient.SendAsync(request);
                var responseBody = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                {
                    log.Error($"Failed to send Discord embed: {responseBody}");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Error sending Discord embed: {ex.Message}", ex);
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
                    metadata.Name,
                    metadata.ClassID,
                    metadata.ClassSpecs,
                    metadata.RealmID,
                    metadata.Level,
                    metadata.RegionID,
                    metadata.RegionName,
                    metadata.ZoneID,
                    metadata.ZoneName,
                    metadata.Position,
                    metadata.GlobalCoordinates,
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

            if (string.IsNullOrWhiteSpace(ticket.OwnerID))
                return fallbackName;

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(ticket.OwnerID);
            return string.IsNullOrWhiteSpace(account?.DisplayName)
                ? ticket.OwnerID
                : account.DisplayName.Trim();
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

                using var request = CreateRequest(HttpMethod.Get, getMessagesUrl);
                using var response = await httpClient.SendAsync(request);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    log.Error($"Failed to get Discord thread messages: {responseBody}");
                    return false;
                }

                // Parse the response to get the first message ID
                var messages = JsonConvert.DeserializeObject<List<JObject>>(responseBody);
                if (messages == null || messages.Count == 0)
                {
                    // No messages found, send a new message with the updated information
                    return await SendMessageToThread(ticket.DiscordThreadID, FormatTicketDescription(ticket, true));
                }

                var firstMessage = messages[0];
                var messageId = firstMessage["id"]?.ToString();
                var authorId = firstMessage["author"]?["id"]?.ToString();
                if (string.IsNullOrEmpty(messageId))
                    return false;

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

                    using var content = new StringContent(
                        JsonConvert.SerializeObject(messageRequest),
                        Encoding.UTF8,
                        "application/json"
                    );
                    using var updateRequest = CreateRequest(
                        new HttpMethod("PATCH"),
                        updateMessageUrl,
                        content);
                    using var updateResponse = await httpClient.SendAsync(updateRequest);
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
                string cachedBotUserId = Volatile.Read(ref botUserId);
                if (!string.IsNullOrEmpty(cachedBotUserId))
                    return cachedBotUserId;

                if (!DiscordRuntimeSettings.NotificationsEnabled)
                    return null;

                if (string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_BOT_TOKEN))
                {
                    return null;
                }

                var getMeUrl = $"{DiscordApiBaseUrl}/users/@me";

                using var request = CreateRequest(HttpMethod.Get, getMeUrl);
                using var response = await httpClient.SendAsync(request);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    log.Error($"Failed to get bot user ID: {responseBody}");
                    return null;
                }

                var meResponse = JsonConvert.DeserializeObject<JObject>(responseBody);
                string resolvedBotUserId = meResponse?["id"]?.ToString();
                if (!string.IsNullOrEmpty(resolvedBotUserId))
                    Interlocked.CompareExchange(ref botUserId, resolvedBotUserId, null);

                return resolvedBotUserId;
            }
            catch (Exception ex)
            {
                log.Error($"Error getting bot user ID: {ex.Message}", ex);
                return null;
            }
        }
    }

}
