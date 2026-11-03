using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class ReportFeedback
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        private static readonly HashSet<string> AllowedCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Launcher",
            "Leveling",
            "Class Balance",
            "PvE",
            "RvR",
            "UI/UX",
            "Economy",
            "Other"
        };

        private const int MaxMessageLength = 2000;

        public static async Task Handle(HttpContext c)
        {
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no player found" });
                return;
            }

            try
            {
                using var reader = new StreamReader(c.Request.Body);
                string body = await reader.ReadToEndAsync();
                var feedback = JsonConvert.DeserializeObject<ReportFeedbackDto>(body);
                if (feedback == null)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "invalid request" });
                    return;
                }

                string category = (feedback.category ?? string.Empty).Trim();
                string message = (feedback.message ?? string.Empty).Trim();
                if (!AllowedCategories.Contains(category))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "invalid category" });
                    return;
                }

                if (string.IsNullOrEmpty(message) || message.Length > MaxMessageLength)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "invalid message length" });
                    return;
                }

                var dbFeedback = new DBFeedback
                {
                    FeedbackID = Guid.NewGuid().ToString("N"),
                    OwnerID = player.InternalID,
                    OwnerName = player.Name,
                    OwnerType = "game",
                    Category = category,
                    Message = message,
                    CreatedAt = DateTime.UtcNow
                };

                bool inserted = GameServer.Database.AddObject(dbFeedback);
                if (!inserted)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "failed to store feedback" });
                    return;
                }

                await c.Response.WriteAsJsonAsync(new { success = true });
            }
            catch (Exception ex)
            {
                log.Error($"Error storing feedback: {ex.Message}", ex);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "failed to process feedback" });
            }
        }
    }

    public class ReportFeedbackDto
    {
        public string category { get; set; }
        public string message { get; set; }
    }
}
