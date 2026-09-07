using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public static class CommunityTicketTypes
    {
        public const int Bug = 1;
        public const int Feature = 2;
        public const int Feedback = 3;

        public static bool IsValid(int type) => type == Bug || type == Feature || type == Feedback;
    }

    [APIRoute(APIMethod.POST, "/internal/community/tickets", "List community tickets")]
    public class InternalCommunityTicketsRouteHandler : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!HasInternalApiAccess(c))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            var request = await ReadJson(c);
            int type = ToTicketType(GetValue(request, "type"));
            string account = (GetValue(request, "account") as string)?.Trim().ToLowerInvariant();
            string ticketId = (GetValue(request, "ticketId") as string)?.Trim();

            if (!CommunityTicketTypes.IsValid(type))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid ticket type" });
                return;
            }

            var ticketQuery = DB.Column("Type").IsEqualTo(type);
            if (!string.IsNullOrWhiteSpace(ticketId))
                ticketQuery = ticketQuery.And(DB.Column("ID").IsEqualTo(ticketId));

            int page = ToPositiveInt(GetValue(request, "page"), 1);
            int limit = Math.Min(ToPositiveInt(GetValue(request, "limit"), 25), 25);
            int total;
            List<DBTicket> tickets;

            if (!string.IsNullOrWhiteSpace(ticketId))
            {
                // Detail requests are still resolved by the indexed ID query and
                // must not be affected by list pagination.
                tickets = GameServer.Database.SelectObjects<DBTicket>(ticketQuery);
                total = tickets.Count;
                page = 1;
                limit = Math.Max(tickets.Count, 1);
            }
            else
            {
                total = GameServer.Database.GetObjectCount<DBTicket>($"Type = {type}");
                int totalPages = total > 0 ? (int)Math.Ceiling(total / (double)limit) : 0;
                if (totalPages > 0 && page > totalPages)
                    page = totalPages;

                int offset = totalPages == 0 ? 0 : (page - 1) * limit;
                string orderBy = type == CommunityTicketTypes.Feature
                    ? "Votes DESC, CreatedAt DESC, ID DESC"
                    : "CreatedAt DESC, ID DESC";

                // type is validated above and page/limit are positive integers,
                // so this bounded SQL fragment is safe and lets the database do
                // the sorting and pagination before ticket details are loaded.
                tickets = GameServer.Database.SelectObjectsRaw<DBTicket>(
                    $"Type = {type} ORDER BY {orderBy} LIMIT {offset}, {limit}");
            }

            int pageCount = total > 0 ? (int)Math.Ceiling(total / (double)limit) : 0;
            var pagination = new
            {
                page,
                limit,
                total,
                totalPages = pageCount,
                hasPrevious = page > 1,
                hasNext = pageCount > 0 && page < pageCount,
            };

            if (tickets.Count == 0)
            {
                await c.Response.WriteAsJsonAsync(new { success = true, tickets = new List<object>(), pagination });
                return;
            }

            var votes = GameServer.Database.SelectObjects<DBTicketVote>(
                DB.Column("TicketID").IsIn(tickets.Select(t => t.ID).ToArray())
            );

            var comments = GameServer.Database.SelectObjects<DBTicketComment>(
                DB.Column("TicketID").IsIn(tickets.Select(t => t.ID).ToArray())
                    .And(DB.Column("IsInternal").IsEqualTo(false))
            );

            var commentsByTicket = comments
                .GroupBy(comment => comment.TicketID)
                .ToDictionary(group => group.Key, group => group.OrderBy(comment => comment.CreatedAt).ToList());
            var displayNames = LoadAccountDisplayNames(tickets, comments);

            var voteTotals = votes
                .GroupBy(v => v.TicketID)
                .ToDictionary(group => group.Key, group => group.Sum(v => v.Value == 0 ? 1 : v.Value));
            var userVotes = string.IsNullOrWhiteSpace(account)
                ? new Dictionary<string, int>()
                : votes
                    .Where(v => string.Equals(v.OwnerID, account, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(v => v.TicketID)
                    .ToDictionary(group => group.Key, group => group.Last().Value == 0 ? 1 : group.Last().Value);

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                tickets = tickets.Select(ticket => ToResponse(ticket, voteTotals, userVotes, commentsByTicket, displayNames, account)),
                pagination,
            });
        }

        internal static bool HasInternalApiAccess(HttpContext c)
            => c.Request.Headers["BTAPI_KEY"] == ServerProperties.Properties.BTAPI_KEY;

        internal static IOrderedEnumerable<DBTicket> OrderTickets(IEnumerable<DBTicket> tickets, int type)
        {
            if (type == CommunityTicketTypes.Feature)
                return tickets
                    .OrderByDescending(ticket => ticket.Votes)
                    .ThenByDescending(ticket => ticket.CreatedAt);

            return tickets.OrderByDescending(ticket => ticket.CreatedAt);
        }

        internal static async Task<dynamic> ReadJson(HttpContext c)
        {
            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            return string.IsNullOrWhiteSpace(body)
                ? new ExpandoObject()
                : JsonConvert.DeserializeObject<ExpandoObject>(body);
        }

        internal static int ToTicketType(object value)
        {
            if (value == null)
                return CommunityTicketTypes.Bug;

            string raw = value.ToString();
            if (raw.Equals("feature", StringComparison.OrdinalIgnoreCase))
                return CommunityTicketTypes.Feature;
            if (raw.Equals("feedback", StringComparison.OrdinalIgnoreCase))
                return CommunityTicketTypes.Feedback;
            if (raw.Equals("bug", StringComparison.OrdinalIgnoreCase))
                return CommunityTicketTypes.Bug;

            return int.TryParse(raw, out int parsed) ? parsed : CommunityTicketTypes.Bug;
        }

        internal static int ToPositiveInt(object value, int fallback)
        {
            if (!int.TryParse(value?.ToString(), out int parsed) || parsed < 1)
                return fallback;

            return parsed;
        }

        internal static object GetValue(dynamic request, string key)
        {
            if (request is IDictionary<string, object> values && values.TryGetValue(key, out object value))
                return value;

            return null;
        }

        internal static Dictionary<string, string> LoadAccountDisplayNames(IEnumerable<DBTicket> tickets, IEnumerable<DBTicketComment> comments)
        {
            var accountNames = tickets
                .Where(ticket => IsAccountBackedOwner(ticket.OwnerType))
                .Select(ticket => ticket.OwnerID)
                .Concat(comments
                    .Where(comment => IsAccountBackedOwner(comment.OwnerType))
                    .Select(comment => comment.OwnerID))
                .Where(ownerId => !string.IsNullOrWhiteSpace(ownerId))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (accountNames.Length == 0)
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            return GameServer.Database.SelectObjects<DbAccount>(DB.Column("Name").IsIn(accountNames))
                .ToDictionary(account => account.Name, GetSafeAccountDisplayName, StringComparer.OrdinalIgnoreCase);
        }

        internal static string GetAccountDisplayName(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return "Adventurer";

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
            return GetSafeAccountDisplayName(account);
        }

        private static string GetSafeAccountDisplayName(DbAccount account)
            => string.IsNullOrWhiteSpace(account?.DisplayName) ? "Adventurer" : account.DisplayName.Trim();

        private static bool IsAccountBackedOwner(string ownerType)
            => string.Equals(ownerType, "game", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ownerType, "website", StringComparison.OrdinalIgnoreCase);

        private static string ResolveOwnerDisplayName(string ownerId, string ownerName, string ownerType, Dictionary<string, string> displayNames)
        {
            if (IsAccountBackedOwner(ownerType))
            {
                if (!string.IsNullOrWhiteSpace(ownerId) && displayNames.TryGetValue(ownerId, out string displayName))
                    return displayName;

                return "Adventurer";
            }

            return string.IsNullOrWhiteSpace(ownerName) ? "Adventurer" : ownerName;
        }

        internal static object ToResponse(
            DBTicket ticket,
            Dictionary<string, int> voteTotals,
            Dictionary<string, int> userVotes,
            Dictionary<string, List<DBTicketComment>> commentsByTicket,
            Dictionary<string, string> displayNames,
            string account = null
        )
        {
            DateTimeOffset createdAt = new(ticket.CreatedAt);
            DBTicketMetadata metadata = DBTicketMetadata.FromJson(ticket.Metadata);
            int voteScore = voteTotals.TryGetValue(ticket.ID, out int score) ? score : 0;
            int userVote = userVotes.TryGetValue(ticket.ID, out int value) ? value : 0;
            var comments = commentsByTicket.TryGetValue(ticket.ID, out var ticketComments)
                ? ticketComments
                : new List<DBTicketComment>();

            return new
            {
                id = ticket.ID,
                title = ticket.Title,
                description = ticket.Description,
                type = ticket.Type,
                category = ticket.Category,
                status = ticket.Status,
                ownerId = ticket.OwnerID,
                ownerAccountId = ticket.OwnerID,
                ownerDisplayName = ResolveOwnerDisplayName(ticket.OwnerID, ticket.OwnerName, ticket.OwnerType, displayNames),
                ownerName = ResolveOwnerDisplayName(ticket.OwnerID, ticket.OwnerName, ticket.OwnerType, displayNames),
                ownerType = ticket.OwnerType,
                canEdit = string.Equals(ticket.OwnerType, "website", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(account)
                    && string.Equals(ticket.OwnerID, account, StringComparison.OrdinalIgnoreCase),
                createdAt = createdAt.ToUnixTimeSeconds(),
                voteScore,
                voteCount = voteScore,
                userVote,
                commentCount = comments.Count,
                comments = comments.Select(comment => ToCommentResponse(comment, displayNames)),
                screenshots = metadata?.Screenshots ?? new List<string>()
            };
        }

        internal static object ToCommentResponse(DBTicketComment comment, Dictionary<string, string> displayNames = null)
        {
            DateTimeOffset createdAt = new(comment.CreatedAt);
            return new
            {
                id = comment.ObjectId,
                ticketId = comment.TicketID,
                ownerId = comment.OwnerID,
                ownerAccountId = comment.OwnerID,
                ownerDisplayName = ResolveOwnerDisplayName(
                    comment.OwnerID,
                    comment.OwnerName,
                    comment.OwnerType,
                    displayNames ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)),
                ownerName = ResolveOwnerDisplayName(
                    comment.OwnerID,
                    comment.OwnerName,
                    comment.OwnerType,
                    displayNames ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)),
                ownerType = comment.OwnerType,
                text = comment.Text,
                createdAt = createdAt.ToUnixTimeSeconds()
            };
        }
    }

    [APIRoute(APIMethod.POST, "/internal/community/tickets/create", "Create community ticket")]
    public class InternalCreateCommunityTicketRouteHandler : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
            string account = (InternalCommunityTicketsRouteHandler.GetValue(request, "account") as string)?.Trim().ToLowerInvariant();
            string title = (InternalCommunityTicketsRouteHandler.GetValue(request, "title") as string)?.Trim();
            string description = (InternalCommunityTicketsRouteHandler.GetValue(request, "description") as string)?.Trim();
            int type = InternalCommunityTicketsRouteHandler.ToTicketType(InternalCommunityTicketsRouteHandler.GetValue(request, "type"));
            int category = ToInt(InternalCommunityTicketsRouteHandler.GetValue(request, "category"));
            string displayName = InternalCommunityTicketsRouteHandler.GetAccountDisplayName(account);

            if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(description))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Account, title, and description are required" });
                return;
            }

            if (!CommunityTicketTypes.IsValid(type))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid ticket type" });
                return;
            }

            var ticket = new DBTicket
            {
                ID = Guid.NewGuid().ToString("N"),
                OwnerID = account,
                OwnerName = displayName,
                OwnerType = "website",
                Title = title,
                Description = description,
                Type = type,
                Category = category,
                Status = "Unset",
                CreatedAt = DateTime.UtcNow,
                Metadata = JsonConvert.SerializeObject(new DBTicketMetadata()),
                Votes = 0
            };

            GameServer.Database.AddObject(ticket);
            await TicketNotificationService.NotifyCreated(ticket);

            if (type == CommunityTicketTypes.Bug)
            {
                try
                {
                    await ReportBug.EnsureBugReportsCollectionExists();
                    await TypesenseService.CreateDocument("bugreports", TypesenseService.ConvertTicketToTypesenseDocument(ticket));
                }
                catch
                {
                    // Search indexing should not block the player from submitting a community ticket.
                }
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                ticket = InternalCommunityTicketsRouteHandler.ToResponse(
                    ticket,
                    new Dictionary<string, int>(),
                    new Dictionary<string, int>(),
                    new Dictionary<string, List<DBTicketComment>>(),
                    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        [account] = displayName
                    },
                    account
                )
            });
        }

        private static int ToInt(object value)
            => value == null || !int.TryParse(value.ToString(), out int parsed) ? 0 : parsed;
    }

    [APIRoute(APIMethod.POST, "/internal/community/tickets/{ticketId}/edit", "Edit community ticket")]
    public class InternalEditCommunityTicketRouteHandler : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            string ticketId = c.Request.RouteValues["ticketId"]?.ToString();
            var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
            string account = (InternalCommunityTicketsRouteHandler.GetValue(request, "account") as string)?.Trim().ToLowerInvariant();
            string title = (InternalCommunityTicketsRouteHandler.GetValue(request, "title") as string)?.Trim();
            string description = (InternalCommunityTicketsRouteHandler.GetValue(request, "description") as string)?.Trim();

            if (string.IsNullOrWhiteSpace(ticketId) || string.IsNullOrWhiteSpace(account))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket and account are required" });
                return;
            }

            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(description))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Title and description are required" });
                return;
            }

            var ticket = GameServer.Database.SelectObject<DBTicket>(
                DB.Column("ID").IsEqualTo(ticketId)
                    .And(DB.Column("Type").IsIn(new[] { CommunityTicketTypes.Bug, CommunityTicketTypes.Feature, CommunityTicketTypes.Feedback }))
            );

            if (ticket == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket not found" });
                return;
            }

            if (!string.Equals(ticket.OwnerType, "website", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(ticket.OwnerID, account, StringComparison.OrdinalIgnoreCase))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "You can only edit your own posts" });
                return;
            }

            ticket.Title = title;
            ticket.Description = description;
            ticket.Dirty = true;
            GameServer.Database.SaveObject(ticket);
            var displayName = InternalCommunityTicketsRouteHandler.GetAccountDisplayName(account);
            await TicketNotificationService.NotifyUpdated(ticket, displayName, "Title or description changed.");

            if (ticket.Type == CommunityTicketTypes.Bug)
            {
                try
                {
                    await TypesenseService.UpdateBugInTypesense(ticket);
                }
                catch
                {
                    // Search indexing should not block the player from editing a community ticket.
                }

                if (!string.IsNullOrEmpty(ticket.DiscordThreadID))
                {
                    try
                    {
                        await DiscordService.UpdateBugInDiscord(ticket);
                    }
                    catch
                    {
                        // Discord sync should not block the website edit.
                    }
                }
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                ticket = InternalCommunityTicketsRouteHandler.ToResponse(
                    ticket,
                    new Dictionary<string, int>(),
                    new Dictionary<string, int>(),
                    new Dictionary<string, List<DBTicketComment>>(),
                    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        [account] = displayName
                    },
                    account
                )
            });
        }
    }

    [APIRoute(APIMethod.POST, "/internal/community/tickets/{ticketId}/vote", "Vote on community ticket")]
    public class InternalVoteCommunityTicketRouteHandler : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            string ticketId = c.Request.RouteValues["ticketId"]?.ToString();
            var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
            string account = (InternalCommunityTicketsRouteHandler.GetValue(request, "account") as string)?.Trim().ToLowerInvariant();
            int value = Math.Clamp(ToInt(InternalCommunityTicketsRouteHandler.GetValue(request, "value")), -1, 1);

            if (string.IsNullOrWhiteSpace(ticketId) || string.IsNullOrWhiteSpace(account) || value == 0)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket, account, and vote value are required" });
                return;
            }

            var ticket = GameServer.Database.SelectObject<DBTicket>(
                DB.Column("ID").IsEqualTo(ticketId)
                    .And(DB.Column("Type").IsIn(new[] { CommunityTicketTypes.Bug, CommunityTicketTypes.Feature, CommunityTicketTypes.Feedback }))
            );

            if (ticket == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket not found" });
                return;
            }

            var existingVote = GameServer.Database.SelectObject<DBTicketVote>(
                DB.Column("TicketID").IsEqualTo(ticketId).And(DB.Column("OwnerID").IsEqualTo(account))
            );

            if (existingVote == null)
            {
                existingVote = new DBTicketVote
                {
                    TicketID = ticketId,
                    OwnerID = account,
                    Value = value,
                    CreatedAt = DateTime.UtcNow
                };
                GameServer.Database.AddObject(existingVote);
            }
            else if (existingVote.Value == value)
            {
                GameServer.Database.DeleteObject(existingVote);
            }
            else
            {
                // An opposite arrow removes the current vote first. This
                // keeps +1 -> 0 and -1 -> 0 predictable; another click can
                // then cast the opposite vote and move the score below zero.
                GameServer.Database.DeleteObject(existingVote);
            }

            var votes = GameServer.Database.SelectObjects<DBTicketVote>(DB.Column("TicketID").IsEqualTo(ticketId));
            int voteScore = votes.Sum(v => v.Value == 0 ? 1 : v.Value);
            int userVote = votes
                .Where(v => string.Equals(v.OwnerID, account, StringComparison.OrdinalIgnoreCase))
                .Select(v => v.Value == 0 ? 1 : v.Value)
                .LastOrDefault();

            int oldVoteScore = ticket.Votes;
            ticket.Votes = voteScore;
            ticket.Dirty = true;
            GameServer.Database.SaveObject(ticket);
            await TicketNotificationService.NotifyVotesChanged(ticket, account, oldVoteScore, voteScore);

            await c.Response.WriteAsJsonAsync(new { success = true, voteScore, voteCount = voteScore, userVote });
        }

        private static int ToInt(object value)
            => value == null || !int.TryParse(value.ToString(), out int parsed) ? 0 : parsed;
    }

    [APIRoute(APIMethod.POST, "/internal/community/tickets/{ticketId}/comment", "Comment on community ticket")]
    public class InternalCommentCommunityTicketRouteHandler : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            string ticketId = c.Request.RouteValues["ticketId"]?.ToString();
            var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
            string account = (InternalCommunityTicketsRouteHandler.GetValue(request, "account") as string)?.Trim().ToLowerInvariant();
            string text = (InternalCommunityTicketsRouteHandler.GetValue(request, "text") as string)?.Trim();

            if (string.IsNullOrWhiteSpace(ticketId) || string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(text))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket, account, and comment text are required" });
                return;
            }

            var ticket = GameServer.Database.SelectObject<DBTicket>(
                DB.Column("ID").IsEqualTo(ticketId)
                    .And(DB.Column("Type").IsIn(new[] { CommunityTicketTypes.Bug, CommunityTicketTypes.Feature, CommunityTicketTypes.Feedback }))
            );

            if (ticket == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket not found" });
                return;
            }

            var comment = new DBTicketComment
            {
                TicketID = ticketId,
                OwnerID = account,
                OwnerName = InternalCommunityTicketsRouteHandler.GetAccountDisplayName(account),
                OwnerType = "website",
                Text = text,
                IsInternal = false,
                CreatedAt = DateTime.UtcNow
            };

            GameServer.Database.AddObject(comment);
            await TicketNotificationService.NotifyComment(ticket, comment);
            var displayNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [account] = comment.OwnerName
            };

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                comment = InternalCommunityTicketsRouteHandler.ToCommentResponse(comment, displayNames)
            });
        }
    }
}
