using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Handles Discord webhook events for thread messages
    /// </summary>
    public class DiscordWebhookHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        
        public static async Task Handle(HttpContext c)
        {
            try
            {
                // Verify the request is from Discord
                if (!VerifyRequest(c))
                {
                    log.Warn("Received unauthorized Discord webhook request");
                    c.Response.StatusCode = 401; // Unauthorized
                    return;
                }

                // Read the request body
                string requestBody;
                using (var reader = new StreamReader(c.Request.Body))
                {
                    requestBody = await reader.ReadToEndAsync();
                }

                // Parse the request body
                var payload = JObject.Parse(requestBody);

                // Check if this is a ping event (Discord sends this when setting up a webhook)
                if (payload["type"]?.ToString() == "1")
                {
                    // Respond to the ping with a pong
                    await c.Response.WriteAsJsonAsync(new { type = 1 });
                    return;
                }

                // Check if this is a message event
                if (payload["type"]?.ToString() == "0" && payload["t"]?.ToString() == "MESSAGE_CREATE")
                {
                    await HandleMessageCreate(payload["d"] as JObject);
                }

                // Return a 200 OK response
                c.Response.StatusCode = 200;
            }
            catch (Exception ex)
            {
                log.Error($"Error handling Discord webhook: {ex.Message}", ex);
                c.Response.StatusCode = 500; // Internal Server Error
            }
        }

        /// <summary>
        /// Verifies that the request is from Discord
        /// </summary>
        private static bool VerifyRequest(HttpContext c)
        {
            // In a production environment, you should verify the request signature
            // using the X-Signature-Ed25519 and X-Signature-Timestamp headers
            // For simplicity, we'll just check for a verification token in the query string
            
            if (string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_WEBHOOK_VERIFICATION_TOKEN))
            {
                log.Warn("Discord webhook verification token not configured");
                return false;
            }

            string token = c.Request.Query["token"];
            return token == ServerProperties.Properties.DISCORD_WEBHOOK_VERIFICATION_TOKEN;
        }

        /// <summary>
        /// Handles a Discord message create event
        /// </summary>
        private static async Task HandleMessageCreate(JObject data)
        {
            try
            {
                // Ignore messages from bots
                if (data["author"]?["bot"]?.Value<bool>() == true)
                {
                    return;
                }

                // Get the channel ID (thread ID)
                string threadId = data["channel_id"]?.ToString();
                if (string.IsNullOrEmpty(threadId))
                {
                    log.Error("Discord message missing channel_id");
                    return;
                }

                // Get the message content
                string content = data["content"]?.ToString();
                if (string.IsNullOrEmpty(content))
                {
                    // Ignore empty messages
                    return;
                }

                // Get the author information
                string userId = data["author"]?["id"]?.ToString();
                string username = data["author"]?["username"]?.ToString();
                
                if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(username))
                {
                    log.Error("Discord message missing author information");
                    return;
                }

                // Process the message and create a ticket comment
                await DiscordService.ProcessThreadMessage(threadId, userId, username, content);
            }
            catch (Exception ex)
            {
                log.Error($"Error handling Discord message create event: {ex.Message}", ex);
            }
        }
    }
}
