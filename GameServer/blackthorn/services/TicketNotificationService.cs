using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.ServerProperties;
using Newtonsoft.Json;

namespace DOL.GS.Services
{
    public static class TicketNotificationService
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        private static readonly HttpClient HttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        private const int MaxPreviewLength = 900;

        public static Task NotifyCreated(DBTicket ticket)
        {
            return SendTicketNotification(ticket, "New ticket", null, null, null, null);
        }

        public static Task NotifyUpdated(DBTicket ticket, string actor, string details = null)
        {
            return SendTicketNotification(ticket, "Ticket updated", actor, null, null, details);
        }

        public static Task NotifyComment(DBTicket ticket, DBTicketComment comment)
        {
            string actor = string.IsNullOrWhiteSpace(comment?.OwnerName)
                ? comment?.OwnerID
                : comment.OwnerName;

            return SendTicketNotification(
                ticket,
                "New ticket comment",
                actor,
                null,
                null,
                comment?.Text
            );
        }

        public static Task NotifyVotesChanged(DBTicket ticket, string actor, int oldVotes, int newVotes)
        {
            if (oldVotes == newVotes)
                return Task.CompletedTask;

            return SendTicketNotification(
                ticket,
                "Ticket votes changed",
                actor,
                oldVotes.ToString(),
                newVotes.ToString(),
                null
            );
        }

        private static async Task SendTicketNotification(
            DBTicket ticket,
            string action,
            string actor,
            string oldValue,
            string newValue,
            string details
        )
        {
            if (ticket == null)
                return;

            string webhookUrl = Properties.TICKET_NOTIFICATIONS_WEBHOOK_URL?.Trim();
            if (string.IsNullOrWhiteSpace(webhookUrl))
                return;

            try
            {
                string content = BuildMessage(ticket, action, actor, oldValue, newValue, details);
                var payload = JsonConvert.SerializeObject(new { content });
                using var requestContent = new StringContent(payload, Encoding.UTF8, "application/json");
                var response = await HttpClient.PostAsync(webhookUrl, requestContent);

                if (!response.IsSuccessStatusCode)
                {
                    string body = await response.Content.ReadAsStringAsync();
                    Log.Warn($"Ticket notification webhook failed with {(int)response.StatusCode}: {body}");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"Failed to send ticket notification: {ex.Message}", ex);
            }
        }

        private static string BuildMessage(
            DBTicket ticket,
            string action,
            string actor,
            string oldValue,
            string newValue,
            string details
        )
        {
            var sb = new StringBuilder();
            sb.AppendLine($"**{action}**");
            sb.AppendLine($"**Ticket:** {Safe(ticket.Title, $"Ticket {ticket.ID}")}");
            sb.AppendLine($"**ID:** {ticket.ID}");
            sb.AppendLine($"**Type:** {GetTicketType(ticket.Type)}");

            if (!string.IsNullOrWhiteSpace(actor))
                sb.AppendLine($"**Actor:** {actor}");

            if (oldValue != null || newValue != null)
                sb.AppendLine($"**Change:** {Safe(oldValue, "None")} -> {Safe(newValue, "None")}");

            if (!string.IsNullOrWhiteSpace(details))
            {
                sb.AppendLine();
                sb.AppendLine(Trim(details));
            }

            return sb.ToString();
        }

        private static string GetTicketType(int type)
        {
            return type switch
            {
                1 => "Bug",
                2 => "Feature",
                3 => "Feedback",
                _ => $"Type {type}"
            };
        }

        private static string Safe(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        private static string Trim(string value)
        {
            string trimmed = value.Trim();
            return trimmed.Length > MaxPreviewLength
                ? trimmed.Substring(0, MaxPreviewLength - 3) + "..."
                : trimmed;
        }
    }
}
