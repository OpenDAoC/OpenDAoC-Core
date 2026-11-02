using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.ServerProperties;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class GetAgentBugQueue
    {
        private const int DefaultLimit = 5;
        private const int MaxLimit = 25;
        private const string DefaultAgentOwnerId = "agent-bug-triage";

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        public static async System.Threading.Tasks.Task Handle(HttpContext c)
        {
            if (!IsAuthorized(c))
            {
                c.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            try
            {
                int limit = GetLimit(c);
                bool includeTriaged = GetBoolQuery(c, "includeTriaged");
                string agentOwnerId = GetStringQuery(c, "ownerId", DefaultAgentOwnerId);

                var tickets = GameServer.Database
                    .SelectObjects<DBTicket>(DB.Column("Type").IsEqualTo(1))
                    .Where(IsOpenForTriage)
                    .OrderByDescending(ticket => ticket.Priority)
                    .ThenByDescending(ticket => ticket.Votes)
                    .ThenBy(ticket => ticket.CreatedAt)
                    .ToList();

                var commentsByTicket = tickets.Count == 0
                    ? new Dictionary<string, List<DBTicketComment>>(StringComparer.OrdinalIgnoreCase)
                    : GameServer.Database
                        .SelectObjects<DBTicketComment>(
                            DB.Column("TicketID").IsIn(tickets.Select(ticket => ticket.ID).ToArray())
                                .And(DB.Column("IsInternal").IsEqualTo(false)))
                        .GroupBy(comment => comment.TicketID, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(
                            group => group.Key,
                            group => group.OrderBy(comment => comment.CreatedAt).ToList(),
                            StringComparer.OrdinalIgnoreCase
                        );

                var results = new List<object>();

                foreach (DBTicket ticket in tickets)
                {
                    var comments = commentsByTicket.TryGetValue(ticket.ID, out var ticketComments)
                        ? ticketComments
                        : new List<DBTicketComment>();

                    if (!includeTriaged && HasInternalAgentNote(ticket, agentOwnerId))
                    {
                        continue;
                    }

                    results.Add(ToAgentTicket(ticket, comments, agentOwnerId));

                    if (results.Count >= limit)
                    {
                        break;
                    }
                }

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    count = results.Count,
                    bugs = results
                });
            }
            catch (Exception ex)
            {
                log.Error($"Error loading agent bug queue: {ex.Message}", ex);
                c.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "failed to load bug queue"
                });
            }
        }

        private static bool IsAuthorized(HttpContext c)
        {
            string btApiKey = c.Request.Headers["BTAPI_KEY"];
            return !string.IsNullOrWhiteSpace(btApiKey) &&
                   btApiKey == Properties.BTAPI_KEY;
        }

        private static bool IsOpenForTriage(DBTicket ticket)
        {
            if (ticket == null)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(ticket.Status))
            {
                return true;
            }

            return ticket.Status.Equals("Confirmed", StringComparison.OrdinalIgnoreCase) ||
                   ticket.Status.Equals("In_Progress", StringComparison.OrdinalIgnoreCase);
        }

        private static int GetLimit(HttpContext c)
        {
            string rawLimit = c.Request.Query["limit"];
            if (!int.TryParse(rawLimit, out int limit))
            {
                return DefaultLimit;
            }

            return Math.Clamp(limit, 1, MaxLimit);
        }

        private static bool GetBoolQuery(HttpContext c, string key)
        {
            string value = c.Request.Query[key];
            return value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("1", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("yes", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetStringQuery(HttpContext c, string key, string fallback)
        {
            string value = c.Request.Query[key];
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        private static bool HasInternalAgentNote(DBTicket ticket, string agentOwnerId)
        {
            if (string.IsNullOrWhiteSpace(ticket?.DevNotes) || string.IsNullOrWhiteSpace(agentOwnerId))
            {
                return false;
            }

            return ticket.DevNotes.IndexOf($"[agent:{agentOwnerId}]", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static object ToAgentTicket(DBTicket ticket, List<DBTicketComment> comments, string agentOwnerId)
        {
            DateTimeOffset createdAt = new(ticket.CreatedAt);
            DBTicketMetadata metadata = null;
            try
            {
                metadata = DBTicketMetadata.FromJson(ticket.Metadata);
            }
            catch (Exception ex)
            {
                log.Warn($"Ignoring malformed metadata while preparing ticket '{ticket.ID}' for triage: {ex.Message}");
            }

            return new
            {
                id = ticket.ID,
                title = ticket.Title,
                description = ticket.Description,
                status = ticket.Status,
                category = ticket.Category,
                priority = ticket.Priority,
                votes = ticket.Votes,
                ownerId = ticket.OwnerID,
                ownerName = ticket.OwnerName,
                ownerType = ticket.OwnerType,
                discordThreadId = ticket.DiscordThreadID,
                hasInternalAgentNote = HasInternalAgentNote(ticket, agentOwnerId),
                createdAt = createdAt.ToUnixTimeSeconds(),
                metadata = metadata == null ? null : new
                {
                    name = metadata.Name,
                    houseNumber = metadata.HouseNumber,
                    classId = metadata.ClassID,
                    realmId = metadata.RealmID,
                    level = metadata.Level,
                    regionId = metadata.RegionID,
                    regionName = metadata.RegionName,
                    zoneId = metadata.ZoneID,
                    zoneName = metadata.ZoneName,
                    position = metadata.Position,
                    globalCoordinates = metadata.GlobalCoordinates,
                    screenshots = metadata.Screenshots ?? new List<string>()
                },
                comments = comments
                    .Select(comment => new
                    {
                        id = comment.ObjectId,
                        ownerId = comment.OwnerID,
                        ownerName = comment.OwnerName,
                        ownerType = comment.OwnerType,
                        text = comment.Text,
                        createdAt = new DateTimeOffset(comment.CreatedAt).ToUnixTimeSeconds()
                    })
                    .ToList()
            };
        }
    }
}
