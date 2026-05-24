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
        private const int MaxCommentsPerTicket = 20;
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

                var results = new List<object>();

                foreach (DBTicket ticket in tickets)
                {
                    var comments = GameServer.Database
                        .SelectObjects<DBTicketComment>(
                            DB.Column("TicketID").IsEqualTo(ticket.ID)
                        )
                        .OrderBy(comment => comment.CreatedAt)
                        .ToList();

                    if (!includeTriaged && comments.Any(comment =>
                            string.Equals(comment.OwnerID, agentOwnerId, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    results.Add(ToAgentTicket(ticket, comments));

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

            return !ticket.Status.Equals("Closed", StringComparison.OrdinalIgnoreCase) &&
                   !ticket.Status.Equals("Resolved", StringComparison.OrdinalIgnoreCase) &&
                   !ticket.Status.Equals("Duplicate", StringComparison.OrdinalIgnoreCase);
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

        private static object ToAgentTicket(DBTicket ticket, List<DBTicketComment> comments)
        {
            DateTimeOffset createdAt = new(ticket.CreatedAt);
            DBTicketMetadata metadata = DBTicketMetadata.FromJson(ticket.Metadata);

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
                createdAt = createdAt.ToUnixTimeSeconds(),
                metadata = metadata == null ? null : new
                {
                    name = metadata.Name,
                    houseNumber = metadata.HouseNumber,
                    classId = metadata.ClassID,
                    realmId = metadata.RealmID,
                    level = metadata.Level,
                    screenshots = metadata.Screenshots ?? new List<string>()
                },
                comments = comments
                    .TakeLast(MaxCommentsPerTicket)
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
