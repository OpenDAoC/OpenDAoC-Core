using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/bugs/{ticketId}/internal-note", "Add a staff-only ticket investigation note")]
    public class AddInternalTicketNote : InGameRouteHandler
    {
        private const int MaxNoteLength = 3500;
        private const int MaxDevNotesLength = 60000;
        private const string DefaultOwnerId = "agent-markjacobs-root-cause";
        private const string DefaultOwnerName = "Markjacobs Root Cause";
        private static readonly Regex SafeOwnerId = new("^[a-zA-Z0-9._-]{1,80}$", RegexOptions.Compiled);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (c.Request.Headers["BTAPI_KEY"] != ServerProperties.Properties.BTAPI_KEY)
            {
                c.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            string ticketId = c.Request.RouteValues["ticketId"]?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(ticketId))
            {
                c.Response.StatusCode = StatusCodes.Status400BadRequest;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket ID is required" });
                return;
            }

            DBTicket ticket = GameServer.Database.SelectObject<DBTicket>(
                DB.Column("ID").IsEqualTo(ticketId).And(DB.Column("Type").IsEqualTo(1))
            );
            if (ticket == null)
            {
                c.Response.StatusCode = StatusCodes.Status404NotFound;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket not found" });
                return;
            }

            string requestBody;
            using (var reader = new StreamReader(c.Request.Body))
            {
                requestBody = await reader.ReadToEndAsync();
            }

            InternalTicketNoteRequest request;
            try
            {
                request = JsonConvert.DeserializeObject<InternalTicketNoteRequest>(requestBody);
            }
            catch (JsonException)
            {
                request = null;
            }

            string text = request?.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxNoteLength)
            {
                c.Response.StatusCode = StatusCodes.Status400BadRequest;
                await c.Response.WriteAsJsonAsync(new { success = false, error = $"Note text must be between 1 and {MaxNoteLength} characters" });
                return;
            }

            string requestedOwnerId = c.Request.Headers["OwnerID"].ToString().Trim();
            string ownerId = SafeOwnerId.IsMatch(requestedOwnerId) ? requestedOwnerId : DefaultOwnerId;
            string ownerName = c.Request.Headers["OwnerName"].ToString().Trim();
            if (string.IsNullOrWhiteSpace(ownerName) || ownerName.Length > 80)
            {
                ownerName = DefaultOwnerName;
            }

            string marker = $"[agent:{ownerId}]";
            if (!string.IsNullOrWhiteSpace(ticket.DevNotes) &&
                ticket.DevNotes.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                await c.Response.WriteAsJsonAsync(new { success = true, ticketId, stored = false, alreadyExists = true, verified = true });
                return;
            }

            string entry = $"{marker} [{DateTime.UtcNow:O}] {ownerName}\n{text}";
            string separator = string.IsNullOrWhiteSpace(ticket.DevNotes) ? string.Empty : "\n\n";
            string updatedNotes = (ticket.DevNotes ?? string.Empty) + separator + entry;
            if (updatedNotes.Length > MaxDevNotesLength)
            {
                c.Response.StatusCode = StatusCodes.Status409Conflict;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal ticket notes are full" });
                return;
            }

            ticket.DevNotes = updatedNotes;
            ticket.Dirty = true;
            bool saved = GameServer.Database.SaveObject(ticket);
            if (!saved)
            {
                c.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await c.Response.WriteAsJsonAsync(new { success = false, ticketId, stored = false, alreadyExists = false, verified = false, error = "Internal ticket note could not be persisted" });
                return;
            }

            // Intentionally do not create a DBTicketComment, Typesense document,
            // Discord message, or player notification. DevNotes is staff-only.
            await c.Response.WriteAsJsonAsync(new { success = true, ticketId, stored = true, alreadyExists = false, verified = true });
        }
    }

    public class InternalTicketNoteRequest
    {
        [JsonProperty("text")]
        public string Text { get; set; }
    }
}
