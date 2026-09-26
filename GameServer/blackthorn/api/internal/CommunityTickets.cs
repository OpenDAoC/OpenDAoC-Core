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
        // Community vote mutations are serialized inside this process. The
        // database unique constraint below is the final cross-process guard.
        internal static readonly object VoteLock = new();
        internal static readonly object ViewLock = new();
        private static readonly Dictionary<string, ViewSessionState> ViewSessions = new(StringComparer.Ordinal);
        private static int ViewCleanupCounter;
        private static readonly TimeSpan ViewSessionTimeout = TimeSpan.FromHours(1);
        internal static readonly Dictionary<string, int> EmptyVoteTotals = new();
        internal static readonly Dictionary<string, int> EmptyUserVotes = new();
        internal static readonly Dictionary<string, List<DBTicketComment>> EmptyCommentsByTicket = new();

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
            string viewerKey = (GetValue(request, "viewerKey") as string)?.Trim();
            string viewPage = (GetValue(request, "viewPage") as string)?.Trim();
            bool isHumanView = ToBool(GetValue(request, "isHumanView"));
            bool onlyOwnTickets = ToBool(GetValue(request, "mine"));
            bool authorPosts = ToBool(GetValue(request, "authorPosts"));

            if (!CommunityTicketTypes.IsValid(type))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid ticket type" });
                return;
            }

            if (authorPosts)
            {
                await HandleAuthorPosts(c, request, account);
                return;
            }

            var ticketQuery = DB.Column("Type").IsEqualTo(type);
            if (onlyOwnTickets)
            {
                if (string.IsNullOrWhiteSpace(account))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Account is required" });
                    return;
                }

                ticketQuery = ticketQuery.And(DB.Column("OwnerID").IsEqualTo(account));
            }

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
                string ownerFilter = onlyOwnTickets
                    ? $" AND OwnerID = '{GameServer.Database.Escape(account)}'"
                    : string.Empty;
                total = GameServer.Database.GetObjectCount<DBTicket>($"Type = {type}{ownerFilter}");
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
                    $"Type = {type}{ownerFilter} ORDER BY {orderBy} LIMIT {offset}, {limit}");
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

            if (isHumanView && !string.IsNullOrWhiteSpace(viewerKey))
            {
                if (string.IsNullOrWhiteSpace(ticketId))
                {
                    TrackViewPage(viewerKey, viewPage, $"list:{type}:{page}");
                }
                else if (tickets.Count == 1)
                {
                    DBTicket viewedTicket = tickets[0];
                    bool shouldCount = RegisterViewPage(viewerKey, viewPage, $"ticket:{viewedTicket.ID}");
                    if (type == CommunityTicketTypes.Bug && shouldCount)
                    {
                        string escapedTicketId = GameServer.Database.Escape(viewedTicket.ID);
                        GameServer.Database.ExecuteNonQuery(
                            $"UPDATE ticket SET Views = GREATEST(Views, 0) + 1 WHERE ID = '{escapedTicketId}'");
                        viewedTicket.Views = Math.Max(0, viewedTicket.Views) + 1;
                    }
                }
            }

            if (tickets.Count == 0)
            {
                await c.Response.WriteAsJsonAsync(new { success = true, tickets = Array.Empty<object>(), pagination });
                return;
            }

            string[] ticketIds = tickets.Select(t => t.ID).ToArray();
            var votes = GameServer.Database.SelectObjects<DBTicketVote>(
                DB.Column("TicketID").IsIn(ticketIds)
            );

            var comments = GameServer.Database.SelectObjects<DBTicketComment>(
                DB.Column("TicketID").IsIn(ticketIds)
                    .And(DB.Column("IsInternal").IsEqualTo(false))
            );

            var commentsByTicket = comments
                .GroupBy(comment => comment.TicketID)
                .ToDictionary(group => group.Key, group => group.OrderBy(comment => comment.CreatedAt).ToList());
            var ownerTypesById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DBTicket ticket in tickets)
            {
                if (IsAccountOwnerType(ticket.OwnerType) && !string.IsNullOrWhiteSpace(ticket.OwnerID))
                    ownerTypesById[ticket.OwnerID] = ticket.OwnerType;
            }

            foreach (DBTicketComment comment in comments)
            {
                if (IsAccountOwnerType(comment.OwnerType) && !string.IsNullOrWhiteSpace(comment.OwnerID))
                    ownerTypesById[comment.OwnerID] = comment.OwnerType;
            }

            OwnerResolution ownerResolution = ResolveOwners(ownerTypesById);
            bool isStaff = IsStaffAccount(account);
            var voteTotals = votes
                .GroupBy(v => v.TicketID)
                .ToDictionary(
                    group => group.Key,
                    group => Math.Max(0, group.Sum(v => v.Value == 0 ? 1 : v.Value)));
            var userVotes = string.IsNullOrWhiteSpace(account)
                ? EmptyUserVotes
                : votes
                    .Where(v => string.Equals(v.OwnerID, account, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(v => v.TicketID)
                    .ToDictionary(group => group.Key, group => group.Last().Value == 0 ? 1 : group.Last().Value);

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                tickets = tickets.Select(ticket => ToResponse(ticket, voteTotals, userVotes, commentsByTicket, account, ownerResolution, isStaff)),
                pagination,
            });
        }

        private static async Task HandleAuthorPosts(HttpContext c, dynamic request, string account)
        {
            if (string.IsNullOrWhiteSpace(account))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Account is required" });
                return;
            }

            int page = ToPositiveInt(GetValue(request, "page"), 1);
            int limit = Math.Min(ToPositiveInt(GetValue(request, "limit"), 25), 25);
            List<string> searchTerms = BuildSearchTerms(GetValue(request, "keywords") as string);
            string escapedAccount = GameServer.Database.Escape(account);

            string ticketWhere = $"Type = {CommunityTicketTypes.Bug} AND OwnerID = '{escapedAccount}'";
            string commentWhere = $"IsInternal = 0 AND OwnerID = '{escapedAccount}' AND TicketID IN (SELECT ID FROM ticket WHERE Type = {CommunityTicketTypes.Bug})";
            ticketWhere += BuildTicketSearchClause(searchTerms);
            commentWhere += BuildCommentSearchClause(searchTerms);

            int ticketTotal = GameServer.Database.GetObjectCount<DBTicket>(ticketWhere);
            int commentTotal = GameServer.Database.GetObjectCount<DBTicketComment>(commentWhere);
            int total = ticketTotal + commentTotal;
            int totalPages = total > 0 ? (int)Math.Ceiling(total / (double)limit) : 0;
            if (totalPages > 0 && page > totalPages)
                page = totalPages;

            int fetchCount = Math.Max(limit, page * limit);
            List<DBTicket> tickets = GameServer.Database.SelectObjectsRaw<DBTicket>(
                $"{ticketWhere} ORDER BY CreatedAt DESC, ID DESC LIMIT 0, {fetchCount}");
            List<DBTicketComment> comments = GameServer.Database.SelectObjectsRaw<DBTicketComment>(
                $"{commentWhere} ORDER BY CreatedAt DESC, ticketcomment_ID DESC LIMIT 0, {fetchCount}");

            Dictionary<string, DBTicket> ticketsById = new(StringComparer.OrdinalIgnoreCase);
            foreach (DBTicket ticket in tickets)
                ticketsById[ticket.ID] = ticket;

            HashSet<string> commentTicketIds = new(StringComparer.OrdinalIgnoreCase);
            foreach (DBTicketComment comment in comments)
            {
                if (!string.IsNullOrWhiteSpace(comment.TicketID))
                    commentTicketIds.Add(comment.TicketID);
            }

            if (commentTicketIds.Count > 0)
            {
                List<DBTicket> commentTickets = GameServer.Database.SelectObjectsRaw<DBTicket>(
                    $"Type = {CommunityTicketTypes.Bug} AND ID IN ({BuildSqlInClause(commentTicketIds)})");
                foreach (DBTicket ticket in commentTickets)
                    ticketsById[ticket.ID] = ticket;
            }

            string displayName = GetAccountDisplayNameOrFallback(account);
            List<CommunityAuthorPost> posts = new(tickets.Count + comments.Count);
            foreach (DBTicket ticket in tickets)
            {
                posts.Add(new CommunityAuthorPost
                {
                    PostId = "bug-ticket:" + ticket.ID,
                    TicketId = ticket.ID,
                    Subject = ticket.Title,
                    Snippet = BuildAuthorPostSnippet(ticket.Description),
                    CreatedAt = new DateTimeOffset(ticket.CreatedAt).ToUnixTimeSeconds(),
                    Status = string.IsNullOrWhiteSpace(ticket.Status) ? "New" : ticket.Status,
                    OwnerDisplayName = displayName,
                    IsReply = false,
                });
            }

            foreach (DBTicketComment comment in comments)
            {
                if (!ticketsById.TryGetValue(comment.TicketID, out DBTicket ticket))
                    continue;

                string commentId = comment.ObjectId;
                posts.Add(new CommunityAuthorPost
                {
                    PostId = "bug-comment:" + (string.IsNullOrWhiteSpace(commentId) ? comment.TicketID + ":" + comment.CreatedAt.Ticks : commentId),
                    TicketId = ticket.ID,
                    CommentId = commentId,
                    Subject = "Re: " + ticket.Title,
                    Snippet = BuildAuthorPostSnippet(comment.Text),
                    CreatedAt = new DateTimeOffset(comment.CreatedAt).ToUnixTimeSeconds(),
                    Status = string.IsNullOrWhiteSpace(ticket.Status) ? "New" : ticket.Status,
                    OwnerDisplayName = displayName,
                    IsReply = true,
                });
            }

            posts.Sort((left, right) =>
            {
                int createdAtComparison = right.CreatedAt.CompareTo(left.CreatedAt);
                return createdAtComparison != 0
                    ? createdAtComparison
                    : string.CompareOrdinal(right.PostId, left.PostId);
            });

            int start = Math.Max(0, (page - 1) * limit);
            List<object> result = new(limit);
            for (int index = start; index < posts.Count && result.Count < limit; index++)
            {
                CommunityAuthorPost post = posts[index];
                result.Add(new
                {
                    postId = post.PostId,
                    ticketId = post.TicketId,
                    commentId = post.CommentId,
                    subject = post.Subject,
                    snippet = post.Snippet,
                    createdAt = post.CreatedAt,
                    status = post.Status,
                    ownerDisplayName = post.OwnerDisplayName,
                    isReply = post.IsReply,
                });
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                posts = result,
                total,
                page,
                limit,
                totalPages,
            });
        }

        private static List<string> BuildSearchTerms(string rawKeywords)
        {
            if (string.IsNullOrWhiteSpace(rawKeywords))
                return new List<string>();

            string[] rawTerms = rawKeywords.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> terms = new(Math.Min(rawTerms.Length, 8));
            foreach (string rawTerm in rawTerms)
            {
                string term = rawTerm.Trim();
                if (term.Length < 3)
                    continue;
                if (term.Length > 64)
                    term = term.Substring(0, 64);

                terms.Add(term);
                if (terms.Count >= 8)
                    break;
            }

            return terms;
        }

        private static string BuildTicketSearchClause(IReadOnlyList<string> searchTerms)
        {
            if (searchTerms.Count == 0)
                return string.Empty;

            List<string> clauses = new(searchTerms.Count);
            foreach (string term in searchTerms)
            {
                string escapedTerm = GameServer.Database.Escape(term);
                clauses.Add($"(Title LIKE '%{escapedTerm}%' OR Description LIKE '%{escapedTerm}%')");
            }

            return " AND " + string.Join(" AND ", clauses);
        }

        private static string BuildCommentSearchClause(IReadOnlyList<string> searchTerms)
        {
            if (searchTerms.Count == 0)
                return string.Empty;

            List<string> clauses = new(searchTerms.Count);
            foreach (string term in searchTerms)
            {
                string escapedTerm = GameServer.Database.Escape(term);
                clauses.Add($"(Text LIKE '%{escapedTerm}%' OR TicketID IN (SELECT ID FROM ticket WHERE Type = {CommunityTicketTypes.Bug} AND (Title LIKE '%{escapedTerm}%' OR Description LIKE '%{escapedTerm}%')))");
            }

            return " AND " + string.Join(" AND ", clauses);
        }

        private static string BuildAuthorPostSnippet(string text)
        {
            string snippet = string.IsNullOrWhiteSpace(text)
                ? string.Empty
                : string.Join(" ", text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            return snippet.Length > 240 ? snippet.Substring(0, 237).TrimEnd() + "…" : snippet;
        }

        private sealed class CommunityAuthorPost
        {
            internal string PostId;
            internal string TicketId;
            internal string CommentId;
            internal string Subject;
            internal string Snippet;
            internal long CreatedAt;
            internal string Status;
            internal string OwnerDisplayName;
            internal bool IsReply;
        }

        internal static bool HasInternalApiAccess(HttpContext c)
            => c.Request.Headers["BTAPI_KEY"] == ServerProperties.Properties.BTAPI_KEY;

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

        internal static bool ToBool(object value)
        {
            if (value is bool boolean)
                return boolean;

            return bool.TryParse(value?.ToString(), out bool parsed) && parsed;
        }

        private static void TrackViewPage(string viewerKey, string viewPage, string fallbackPage)
        {
            string page = NormalizeViewPage(viewPage, fallbackPage);
            if (string.IsNullOrWhiteSpace(viewerKey) || string.IsNullOrWhiteSpace(page))
                return;

            DateTime now = DateTime.UtcNow;
            lock (ViewLock)
            {
                ViewSessions[viewerKey] = new ViewSessionState(page, now);
                CleanupViewSessions(now);
            }
        }

        private static bool RegisterViewPage(string viewerKey, string viewPage, string fallbackPage)
        {
            string page = NormalizeViewPage(viewPage, fallbackPage);
            if (string.IsNullOrWhiteSpace(viewerKey) || string.IsNullOrWhiteSpace(page))
                return false;

            DateTime now = DateTime.UtcNow;
            lock (ViewLock)
            {
                bool shouldCount = !ViewSessions.TryGetValue(viewerKey, out ViewSessionState previous)
                    || !string.Equals(previous.Page, page, StringComparison.Ordinal)
                    || now - previous.LastSeen >= ViewSessionTimeout;

                ViewSessions[viewerKey] = new ViewSessionState(page, now);
                CleanupViewSessions(now);
                return shouldCount;
            }
        }

        private static string NormalizeViewPage(string viewPage, string fallbackPage)
        {
            string page = string.IsNullOrWhiteSpace(viewPage) ? fallbackPage : viewPage.Trim();
            if (page.Length > 512)
                page = page.Substring(0, 512);

            return page;
        }

        private static void CleanupViewSessions(DateTime now)
        {
            if (++ViewCleanupCounter < 512)
                return;

            ViewCleanupCounter = 0;
            DateTime cutoff = now - ViewSessionTimeout;
            List<string> expiredKeys = null;
            foreach (KeyValuePair<string, ViewSessionState> entry in ViewSessions)
            {
                if (entry.Value.LastSeen < cutoff)
                    (expiredKeys ??= new List<string>()).Add(entry.Key);
            }

            if (expiredKeys == null)
                return;

            foreach (string expiredKey in expiredKeys)
                ViewSessions.Remove(expiredKey);
        }

        private readonly struct ViewSessionState
        {
            internal ViewSessionState(string page, DateTime lastSeen)
            {
                Page = page;
                LastSeen = lastSeen;
            }

            internal string Page { get; }
            internal DateTime LastSeen { get; }
        }

        internal static object GetValue(dynamic request, string key)
        {
            if (request is IDictionary<string, object> values && values.TryGetValue(key, out object value))
                return value;

            return null;
        }

        internal static List<string> GetStringList(object value)
        {
            const int maxItems = 4;
            var result = new List<string>();

            if (value is string singleValue)
            {
                if (!string.IsNullOrWhiteSpace(singleValue))
                    result.Add(singleValue);
                return result;
            }

            if (value is System.Collections.IEnumerable values)
            {
                foreach (object item in values)
                {
                    if (item is string stringValue && !string.IsNullOrWhiteSpace(stringValue))
                        result.Add(stringValue);
                    if (result.Count >= maxItems)
                        break;
                }
            }

            return result;
        }

        internal static List<int> GetAttachmentIds(object value)
        {
            const int maxItems = 10;
            var result = new List<int>();

            if (value is string json)
            {
                if (string.IsNullOrWhiteSpace(json))
                    return result;

                try
                {
                    value = JsonConvert.DeserializeObject(json);
                }
                catch
                {
                    return result;
                }
            }

            if (!(value is System.Collections.IEnumerable values))
                return result;

            foreach (object item in values)
            {
                if (!int.TryParse(item?.ToString(), out int id) || id <= 0 || result.Contains(id))
                    continue;
                result.Add(id);
                if (result.Count >= maxItems)
                    break;
            }

            return result;
        }

        internal static List<int> GetAttachmentIds(DBTicketComment comment)
            => GetAttachmentIds(comment?.AttachmentIds);

        internal static string SerializeAttachmentIds(IEnumerable<int> attachmentIds)
        {
            List<int> ids = attachmentIds?
                .Where(id => id > 0)
                .Distinct()
                .Take(10)
                .ToList() ?? new List<int>();
            return ids.Count == 0 ? null : JsonConvert.SerializeObject(ids);
        }

        internal static string GetAccountDisplayName(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return null;

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
            return account?.DisplayName?.Trim();
        }

        // Account identity remains the ownership key. This generic label is
        // only a safe presentation fallback when display-name enrichment is
        // temporarily unavailable; never expose the private account name.
        internal static string GetAccountDisplayNameOrFallback(string accountName)
        {
            string displayName = GetAccountDisplayName(accountName);
            return string.IsNullOrWhiteSpace(displayName) ? "Player" : displayName;
        }

        internal static bool IsStaffAccount(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return false;

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
            return account != null && account.PrivLevel >= 2;
        }

        internal static object BuildProfileStats(string accountName)
        {
            string account = accountName?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(account))
            {
                return new
                {
                    posts = 0,
                    totalPosts = 0,
                    mostActiveTopic = (object)null
                };
            }

            HashSet<string> ownerIds = new(StringComparer.OrdinalIgnoreCase)
            {
                account,
                "editor-" + account
            };

            string escapedAccount = GameServer.Database.Escape(account);
            List<DbCoreCharacter> characters = GameServer.Database.SelectObjectsRaw<DbCoreCharacter>(
                $"LOWER(AccountName) = '{escapedAccount}'");
            foreach (DbCoreCharacter character in characters)
            {
                if (!string.IsNullOrWhiteSpace(character.ObjectId))
                    ownerIds.Add(character.ObjectId);
            }

            string ownerClause = BuildSqlInClause(ownerIds);
            List<DBTicket> userTickets = GameServer.Database.SelectObjectsRaw<DBTicket>(
                $"Type = {CommunityTicketTypes.Bug} AND OwnerID IN ({ownerClause})");
            List<DBTicketComment> userComments = GameServer.Database.SelectObjectsRaw<DBTicketComment>(
                $"IsInternal = 0 AND TicketID IN (SELECT ID FROM ticket WHERE Type = {CommunityTicketTypes.Bug}) AND OwnerID IN ({ownerClause})");

            int totalBugTickets = GameServer.Database.GetObjectCount<DBTicket>(
                $"Type = {CommunityTicketTypes.Bug}");
            int totalBugComments = GameServer.Database.GetObjectCount<DBTicketComment>(
                $"IsInternal = 0 AND TicketID IN (SELECT ID FROM ticket WHERE Type = {CommunityTicketTypes.Bug})");

            Dictionary<string, DBTicket> ticketsById = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> postCountsByTicket = new(StringComparer.OrdinalIgnoreCase);
            foreach (DBTicket ticket in userTickets)
            {
                ticketsById[ticket.ID] = ticket;
                postCountsByTicket[ticket.ID] = 1;
            }

            HashSet<string> missingTicketIds = new(StringComparer.OrdinalIgnoreCase);
            foreach (DBTicketComment comment in userComments)
            {
                if (postCountsByTicket.TryGetValue(comment.TicketID, out int count))
                    postCountsByTicket[comment.TicketID] = count + 1;
                else
                {
                    postCountsByTicket[comment.TicketID] = 1;
                    missingTicketIds.Add(comment.TicketID);
                }
            }

            if (missingTicketIds.Count > 0)
            {
                List<DBTicket> commentedTickets = GameServer.Database.SelectObjectsRaw<DBTicket>(
                    $"Type = {CommunityTicketTypes.Bug} AND ID IN ({BuildSqlInClause(missingTicketIds)})");
                foreach (DBTicket ticket in commentedTickets)
                    ticketsById[ticket.ID] = ticket;
            }

            DBTicket mostActiveTicket = null;
            int mostActiveTicketPosts = 0;
            foreach (KeyValuePair<string, int> entry in postCountsByTicket)
            {
                if (!ticketsById.TryGetValue(entry.Key, out DBTicket ticket))
                    continue;

                if (entry.Value > mostActiveTicketPosts
                    || (entry.Value == mostActiveTicketPosts
                        && (mostActiveTicket == null || ticket.CreatedAt > mostActiveTicket.CreatedAt)))
                {
                    mostActiveTicket = ticket;
                    mostActiveTicketPosts = entry.Value;
                }
            }

            object mostActiveTopic = mostActiveTicket == null
                ? null
                : new
                {
                    id = mostActiveTicket.ID,
                    title = mostActiveTicket.Title,
                    posts = mostActiveTicketPosts
                };

            return new
            {
                posts = userTickets.Count + userComments.Count,
                totalPosts = totalBugTickets + totalBugComments,
                mostActiveTopic
            };
        }

        private static string BuildSqlInClause(IEnumerable<string> values)
        {
            List<string> escapedValues = new();
            foreach (string value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    escapedValues.Add("'" + GameServer.Database.Escape(value) + "'");
            }

            return string.Join(",", escapedValues);
        }

        internal static bool CanEditComment(DBTicketComment comment, string account)
        {
            if (comment == null || string.IsNullOrWhiteSpace(account))
                return false;

            var ownerTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(comment.OwnerID))
                ownerTypes[comment.OwnerID] = comment.OwnerType;

            OwnerResolution resolution = ResolveOwners(ownerTypes);
            string ownerAccount = ResolveOwnerAccountName(comment.OwnerID, comment.OwnerType, resolution);
            return string.Equals(ownerAccount, account, StringComparison.OrdinalIgnoreCase);
        }

        private static OwnerResolution ResolveOwners(Dictionary<string, string> ownerTypesById)
        {
            OwnerResolution resolution = new();
            if (ownerTypesById.Count == 0)
                return resolution;

            Dictionary<string, string> directAccountNamesByOwnerId = new(StringComparer.OrdinalIgnoreCase);
            string[] ownerIds = ownerTypesById.Keys
                .Where(ownerId => !string.IsNullOrWhiteSpace(ownerId))
                .ToArray();

            foreach (KeyValuePair<string, string> owner in ownerTypesById)
            {
                string accountName = owner.Key;
                if ((string.Equals(owner.Value, "editor", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(owner.Value, "discord", StringComparison.OrdinalIgnoreCase))
                    && accountName.StartsWith("editor-", StringComparison.OrdinalIgnoreCase))
                    accountName = accountName.Substring("editor-".Length);

                if (!string.IsNullOrWhiteSpace(accountName))
                    directAccountNamesByOwnerId[owner.Key] = accountName;
            }

            Dictionary<string, string> characterAccountNamesByOwnerId = new(StringComparer.OrdinalIgnoreCase);
            if (ownerIds.Length > 0)
            {
                List<DbCoreCharacter> characters = GameServer.Database.SelectObjects<DbCoreCharacter>(
                    DB.Column("DOLCharacters_ID").IsIn(ownerIds));

                foreach (DbCoreCharacter character in characters)
                {
                    if (!string.IsNullOrWhiteSpace(character.AccountName))
                        characterAccountNamesByOwnerId[character.ObjectId] = character.AccountName;
                }
            }

            HashSet<string> accountNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (string accountName in directAccountNamesByOwnerId.Values)
                accountNames.Add(accountName);
            foreach (string accountName in characterAccountNamesByOwnerId.Values)
                accountNames.Add(accountName);

            if (accountNames.Count == 0)
                return resolution;

            List<DbAccount> accounts = GameServer.Database.SelectObjects<DbAccount>(
                DB.Column("Name").IsIn(accountNames.ToArray()));
            Dictionary<string, string> displayNamesByAccountName = accounts
                .Where(account => !string.IsNullOrWhiteSpace(account.DisplayName))
                .ToDictionary(account => account.Name, account => account.DisplayName.Trim(), StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, string> owner in ownerTypesById)
            {
                string accountName = null;
                if (characterAccountNamesByOwnerId.TryGetValue(owner.Key, out string characterAccountName))
                    accountName = characterAccountName;
                else if (directAccountNamesByOwnerId.TryGetValue(owner.Key, out string directAccountName))
                    accountName = directAccountName;

                if (string.IsNullOrWhiteSpace(accountName))
                    continue;

                resolution.AccountNamesByOwnerId[owner.Key] = accountName;
                if (displayNamesByAccountName.TryGetValue(accountName, out string displayName))
                    resolution.DisplayNamesByOwnerId[owner.Key] = displayName;
            }

            return resolution;
        }

        internal static object ToResponse(
            DBTicket ticket,
            Dictionary<string, int> voteTotals,
            Dictionary<string, int> userVotes,
            Dictionary<string, List<DBTicketComment>> commentsByTicket,
            string account = null,
            OwnerResolution ownerResolution = null,
            bool isStaff = false
        )
        {
            DateTimeOffset createdAt = new(ticket.CreatedAt);
            DBTicketMetadata metadata = DBTicketMetadata.FromJson(ticket.Metadata);
            int voteScore = voteTotals.TryGetValue(ticket.ID, out int score) ? score : 0;
            int userVote = userVotes.TryGetValue(ticket.ID, out int value) ? value : 0;
            IReadOnlyCollection<DBTicketComment> comments = commentsByTicket.TryGetValue(ticket.ID, out var ticketComments)
                ? ticketComments
                : Array.Empty<DBTicketComment>();
            IReadOnlyList<string> screenshots = metadata?.Screenshots;
            screenshots ??= Array.Empty<string>();

            return new
            {
                id = ticket.ID,
                title = ticket.Title,
                description = ticket.Description,
                type = ticket.Type,
                category = ticket.Category,
                status = ticket.Status,
                ownerId = ticket.OwnerID,
                ownerAccountId = ResolveOwnerAccountName(ticket.OwnerID, ticket.OwnerType, ownerResolution),
                ownerDisplayName = ResolveOwnerDisplayName(ticket.OwnerID, ticket.OwnerType, ticket.OwnerName, ownerResolution),
                ownerName = ResolveOwnerDisplayName(ticket.OwnerID, ticket.OwnerType, ticket.OwnerName, ownerResolution),
                ownerType = ticket.OwnerType,
                canEdit = ticket.Type != CommunityTicketTypes.Bug
                    && string.Equals(ticket.OwnerType, "website", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(account)
                    && string.Equals(ticket.OwnerID, account, StringComparison.OrdinalIgnoreCase),
                staffActions = new
                {
                    canEdit = isStaff && ticket.Type == CommunityTicketTypes.Bug,
                    canDelete = isStaff && ticket.Type == CommunityTicketTypes.Bug,
                    canManage = isStaff && ticket.Type == CommunityTicketTypes.Bug,
                },
                createdAt = createdAt.ToUnixTimeSeconds(),
                views = Math.Max(0, ticket.Views),
                voteScore,
                voteCount = voteScore,
                userVote,
                commentCount = comments.Count,
                comments = comments.Select(comment => ToCommentResponse(comment, ownerResolution, account, isStaff)),
                screenshots
            };
        }

        internal static object ToCommentResponse(
            DBTicketComment comment,
            OwnerResolution ownerResolution = null,
            string account = null,
            bool isStaff = false)
        {
            DateTimeOffset createdAt = new(comment.CreatedAt);
            string ownerAccount = ResolveOwnerAccountName(comment.OwnerID, comment.OwnerType, ownerResolution);
            return new
            {
                id = comment.ObjectId,
                ticketId = comment.TicketID,
                ownerId = comment.OwnerID,
                ownerAccountId = ownerAccount,
                ownerDisplayName = ResolveOwnerDisplayName(comment.OwnerID, comment.OwnerType, comment.OwnerName, ownerResolution),
                ownerName = ResolveOwnerDisplayName(comment.OwnerID, comment.OwnerType, comment.OwnerName, ownerResolution),
                ownerType = comment.OwnerType,
                canEdit = isStaff || (!string.IsNullOrWhiteSpace(account)
                    && string.Equals(ownerAccount, account, StringComparison.OrdinalIgnoreCase)),
                text = comment.Text,
                attachmentIds = GetAttachmentIds(comment),
                createdAt = createdAt.ToUnixTimeSeconds()
            };
        }

        private static bool IsAccountOwnerType(string ownerType)
            => string.Equals(ownerType, "game", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ownerType, "website", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ownerType, "editor", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ownerType, "discord", StringComparison.OrdinalIgnoreCase);

        private static string ResolveOwnerDisplayName(
            string ownerId,
            string ownerType,
            string storedOwnerName,
            OwnerResolution ownerResolution)
        {
            if (IsAccountOwnerType(ownerType)
                && ownerResolution != null
                && !string.IsNullOrWhiteSpace(ownerId)
                && ownerResolution.DisplayNamesByOwnerId.TryGetValue(ownerId, out string displayName))
                return displayName;

            return storedOwnerName;
        }

        private static string ResolveOwnerAccountName(string ownerId, string ownerType, OwnerResolution ownerResolution)
        {
            if (!IsAccountOwnerType(ownerType)
                || ownerResolution == null
                || string.IsNullOrWhiteSpace(ownerId))
                return null;

            return ownerResolution.AccountNamesByOwnerId.TryGetValue(ownerId, out string accountName)
                ? accountName
                : null;
        }

        internal sealed class OwnerResolution
        {
            internal Dictionary<string, string> AccountNamesByOwnerId { get; } = new(StringComparer.OrdinalIgnoreCase);
            internal Dictionary<string, string> DisplayNamesByOwnerId { get; } = new(StringComparer.OrdinalIgnoreCase);
        }
    }

    [APIRoute(APIMethod.POST, "/internal/community/profile-stats", "Get community profile statistics")]
    public class InternalCommunityProfileStatsRouteHandler : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!InternalCommunityTicketsRouteHandler.HasInternalApiAccess(c))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            var request = await InternalCommunityTicketsRouteHandler.ReadJson(c);
            string account = (InternalCommunityTicketsRouteHandler.GetValue(request, "account") as string)?.Trim();
            if (string.IsNullOrWhiteSpace(account))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Account is required" });
                return;
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                stats = InternalCommunityTicketsRouteHandler.BuildProfileStats(account)
            });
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
            List<string> screenshotData = InternalCommunityTicketsRouteHandler.GetStringList(
                InternalCommunityTicketsRouteHandler.GetValue(request, "screenshots"));
            string displayName = InternalCommunityTicketsRouteHandler.GetAccountDisplayNameOrFallback(account);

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

            string ticketId = Guid.NewGuid().ToString("N");
            var metadata = new DBTicketMetadata();
            if (type == CommunityTicketTypes.Bug && screenshotData.Count > 0)
            {
                try
                {
                    metadata.Screenshots = await ReportBug.StoreScreenshotsAsync(screenshotData, ticketId);
                }
                catch
                {
                    // Screenshot storage must never prevent the ticket itself from being saved.
                    metadata.Screenshots = new List<string>();
                }
            }

            var ticket = new DBTicket
            {
                ID = ticketId,
                OwnerID = account,
                OwnerName = displayName,
                OwnerType = "website",
                Title = title,
                Description = description,
                Type = type,
                Category = category,
                Status = "Unset",
                CreatedAt = DateTime.UtcNow,
                Metadata = JsonConvert.SerializeObject(metadata),
                Votes = 0
            };

            bool inserted = await CommunityTicketCreationService.CreateAsync(
                ticket,
                createForumTopic: false,
                playerForSearch: null);
            if (!inserted)
            {
                c.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Failed to save community ticket"
                });
                return;
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                ticket = InternalCommunityTicketsRouteHandler.ToResponse(
                    ticket,
                    InternalCommunityTicketsRouteHandler.EmptyVoteTotals,
                    InternalCommunityTicketsRouteHandler.EmptyUserVotes,
                    InternalCommunityTicketsRouteHandler.EmptyCommentsByTicket,
                    account,
                    null,
                    InternalCommunityTicketsRouteHandler.IsStaffAccount(account)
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
            string commentId = (InternalCommunityTicketsRouteHandler.GetValue(request, "commentId") as string)?.Trim();
            string commentText = (InternalCommunityTicketsRouteHandler.GetValue(request, "text") as string)?.Trim();
            object rawAttachmentIds = InternalCommunityTicketsRouteHandler.GetValue(request, "attachmentIds");
            List<int> attachmentIds = InternalCommunityTicketsRouteHandler.GetAttachmentIds(rawAttachmentIds);

            if (string.IsNullOrWhiteSpace(ticketId) || string.IsNullOrWhiteSpace(account))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket and account are required" });
                return;
            }

            string displayName = InternalCommunityTicketsRouteHandler.GetAccountDisplayNameOrFallback(account);

            var ticket = GameServer.Database.SelectObject<DBTicket>(
                DB.Column("ID").IsEqualTo(ticketId)
                    .And(DB.Column("Type").IsIn(new[] { CommunityTicketTypes.Bug, CommunityTicketTypes.Feature, CommunityTicketTypes.Feedback }))
            );

            if (ticket == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket not found" });
                return;
            }

            bool isStaff = InternalCommunityTicketsRouteHandler.IsStaffAccount(account);
            if (!string.IsNullOrWhiteSpace(commentId))
            {
                if (string.IsNullOrWhiteSpace(commentText))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Reply text is required" });
                    return;
                }

                DBTicketComment comment = null;
                List<DBTicketComment> comments = GameServer.Database.SelectObjects<DBTicketComment>(
                    DB.Column("TicketID").IsEqualTo(ticketId));
                foreach (DBTicketComment candidate in comments)
                {
                    if (string.Equals(candidate.ObjectId, commentId, StringComparison.OrdinalIgnoreCase))
                    {
                        comment = candidate;
                        break;
                    }
                }

                if (comment == null || comment.IsInternal)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Reply not found" });
                    return;
                }

                if (!isStaff && !InternalCommunityTicketsRouteHandler.CanEditComment(comment, account))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "You can only edit your own replies" });
                    return;
                }

                comment.Text = commentText;
                if (rawAttachmentIds != null)
                    comment.AttachmentIds = InternalCommunityTicketsRouteHandler.SerializeAttachmentIds(attachmentIds);
                comment.Dirty = true;
                GameServer.Database.SaveObject(comment);
                await TicketNotificationService.NotifyUpdated(ticket, displayName, "A reply was edited.");

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    comment = InternalCommunityTicketsRouteHandler.ToCommentResponse(comment, null, account, isStaff)
                });
                return;
            }

            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(description))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Title and description are required" });
                return;
            }

            if (ticket.Type == CommunityTicketTypes.Bug)
            {
                if (!isStaff)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Only staff can edit bug reports" });
                    return;
                }
            }
            else if (!string.Equals(ticket.OwnerType, "website", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(ticket.OwnerID, account, StringComparison.OrdinalIgnoreCase))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "You can only edit your own posts" });
                return;
            }

            ticket.Title = title;
            ticket.Description = description;
            ticket.Dirty = true;
            GameServer.Database.SaveObject(ticket);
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
                    InternalCommunityTicketsRouteHandler.EmptyVoteTotals,
                    InternalCommunityTicketsRouteHandler.EmptyUserVotes,
                    InternalCommunityTicketsRouteHandler.EmptyCommentsByTicket,
                    account,
                    null,
                    InternalCommunityTicketsRouteHandler.IsStaffAccount(account)
                )
            });
        }
    }

    [APIRoute(APIMethod.POST, "/internal/community/tickets/{ticketId}/moderate", "Moderate community bug report")]
    public class InternalModerateCommunityTicketRouteHandler : InGameRouteHandler
    {
        private static readonly HashSet<string> AllowedStatuses = new(StringComparer.OrdinalIgnoreCase)
        {
            "new",
            "confirmed",
            "in_progress",
            "resolved",
            "closed",
            "invalid",
            "duplicate",
        };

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
            string operation = (InternalCommunityTicketsRouteHandler.GetValue(request, "operation") as string)?.Trim().ToLowerInvariant();
            string status = (InternalCommunityTicketsRouteHandler.GetValue(request, "status") as string)?.Trim().ToLowerInvariant();
            string commentId = (InternalCommunityTicketsRouteHandler.GetValue(request, "commentId") as string)?.Trim();

            if (string.IsNullOrWhiteSpace(ticketId) || string.IsNullOrWhiteSpace(account))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket and account are required" });
                return;
            }

            if (!InternalCommunityTicketsRouteHandler.IsStaffAccount(account))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Staff access required" });
                return;
            }

            DBTicket ticket = GameServer.Database.SelectObject<DBTicket>(
                DB.Column("ID").IsEqualTo(ticketId)
                    .And(DB.Column("Type").IsEqualTo(CommunityTicketTypes.Bug)));
            if (ticket == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Bug report not found" });
                return;
            }

            if (operation == "delete_comment")
            {
                if (string.IsNullOrWhiteSpace(commentId))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Comment ID is required" });
                    return;
                }

                DBTicketComment comment = null;
                List<DBTicketComment> comments = GameServer.Database.SelectObjects<DBTicketComment>(
                    DB.Column("TicketID").IsEqualTo(ticketId));
                foreach (DBTicketComment candidate in comments)
                {
                    if (string.Equals(candidate.ObjectId, commentId, StringComparison.OrdinalIgnoreCase))
                    {
                        comment = candidate;
                        break;
                    }
                }

                if (comment == null)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Reply not found" });
                    return;
                }

                GameServer.Database.DeleteObject(comment);
                await c.Response.WriteAsJsonAsync(new { success = true, deleted = true });
                return;
            }

            if (operation == "delete")
            {
                List<DBTicketComment> comments = GameServer.Database.SelectObjects<DBTicketComment>(
                    DB.Column("TicketID").IsEqualTo(ticketId));
                foreach (DBTicketComment comment in comments)
                    GameServer.Database.DeleteObject(comment);

                List<DBTicketVote> votes = GameServer.Database.SelectObjects<DBTicketVote>(
                    DB.Column("TicketID").IsEqualTo(ticketId));
                foreach (DBTicketVote vote in votes)
                    GameServer.Database.DeleteObject(vote);

                GameServer.Database.DeleteObject(ticket);
                await c.Response.WriteAsJsonAsync(new { success = true, deleted = true });
                return;
            }

            if (operation == "status")
            {
                if (!AllowedStatuses.Contains(status))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid bug report status" });
                    return;
                }

                string displayName = InternalCommunityTicketsRouteHandler.GetAccountDisplayNameOrFallback(account);
                ticket.Status = status;
                ticket.Dirty = true;
                GameServer.Database.SaveObject(ticket);
                await TicketNotificationService.NotifyUpdated(ticket, displayName, "Status changed to " + status + ".");

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    status = ticket.Status,
                    ticket = InternalCommunityTicketsRouteHandler.ToResponse(
                        ticket,
                        InternalCommunityTicketsRouteHandler.EmptyVoteTotals,
                        InternalCommunityTicketsRouteHandler.EmptyUserVotes,
                        InternalCommunityTicketsRouteHandler.EmptyCommentsByTicket,
                        account,
                        null,
                        true)
                });
                return;
            }

            await c.Response.WriteAsJsonAsync(new { success = false, error = "Unsupported moderation operation" });
        }
    }

    [APIRoute(APIMethod.POST, "/internal/community/tickets/{ticketId}/report", "Report community bug report")]
    public class InternalReportCommunityTicketRouteHandler : InGameRouteHandler
    {
        private const int MaxReportLength = 4000;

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
            string reason = (InternalCommunityTicketsRouteHandler.GetValue(request, "reason") as string)?.Trim();
            string details = (InternalCommunityTicketsRouteHandler.GetValue(request, "text") as string)?.Trim();
            string commentId = (InternalCommunityTicketsRouteHandler.GetValue(request, "commentId") as string)?.Trim();

            if (string.IsNullOrWhiteSpace(ticketId) || string.IsNullOrWhiteSpace(account))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket and account are required" });
                return;
            }

            DBTicket ticket = GameServer.Database.SelectObject<DBTicket>(
                DB.Column("ID").IsEqualTo(ticketId)
                    .And(DB.Column("Type").IsEqualTo(CommunityTicketTypes.Bug)));
            if (ticket == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Bug report not found" });
                return;
            }

            if (!string.IsNullOrWhiteSpace(commentId))
            {
                bool commentExists = false;
                List<DBTicketComment> comments = GameServer.Database.SelectObjects<DBTicketComment>(
                    DB.Column("TicketID").IsEqualTo(ticketId));
                foreach (DBTicketComment comment in comments)
                {
                    if (string.Equals(comment.ObjectId, commentId, StringComparison.OrdinalIgnoreCase))
                    {
                        commentExists = true;
                        break;
                    }
                }

                if (!commentExists)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Reply not found" });
                    return;
                }
            }

            string reportScope = string.IsNullOrWhiteSpace(commentId) ? "bug" : "reply:" + commentId;
            string marker = "[community-report:" + account + ":" + reportScope + "]";
            if (!string.IsNullOrWhiteSpace(ticket.DevNotes)
                && ticket.DevNotes.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                await c.Response.WriteAsJsonAsync(new { success = true, alreadyReported = true });
                return;
            }

            string report = string.IsNullOrWhiteSpace(details)
                ? reason
                : reason + "\n" + details;
            if (string.IsNullOrWhiteSpace(report))
                report = "No reason supplied";
            if (report.Length > MaxReportLength)
                report = report.Substring(0, MaxReportLength);

            string displayName = InternalCommunityTicketsRouteHandler.GetAccountDisplayNameOrFallback(account);
            string entry = marker + " " + displayName + ": " + report;
            string separator = string.IsNullOrWhiteSpace(ticket.DevNotes) ? string.Empty : "\n\n";
            string updatedNotes = (ticket.DevNotes ?? string.Empty) + separator + entry;
            if (updatedNotes.Length > 60000)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "The report log is full" });
                return;
            }

            ticket.DevNotes = updatedNotes;
            ticket.Dirty = true;
            GameServer.Database.SaveObject(ticket);
            await TicketNotificationService.NotifyUpdated(ticket, displayName, "A community member reported this bug report.");

            await c.Response.WriteAsJsonAsync(new { success = true });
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

            DBTicket ticket = null;
            int voteScore = 0;
            int userVote = 0;
            int oldVoteScore = 0;

            lock (InternalCommunityTicketsRouteHandler.VoteLock)
            {
                ticket = GameServer.Database.SelectObject<DBTicket>(
                    DB.Column("ID").IsEqualTo(ticketId)
                        .And(DB.Column("Type").IsIn(new[] { CommunityTicketTypes.Bug, CommunityTicketTypes.Feature, CommunityTicketTypes.Feedback }))
                );

                if (ticket != null)
                {
                    DBTicketVote existingVote = GameServer.Database.SelectObject<DBTicketVote>(
                        DB.Column("TicketID").IsEqualTo(ticketId).And(DB.Column("OwnerID").IsEqualTo(account))
                    );

                    if (existingVote == null)
                    {
                        // A downvote may only reduce an existing positive score.
                        // Do not create a negative-only vote when the score is
                        // already zero; the aggregate must never become negative.
                        if (value > 0)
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
                    }
                    else
                    {
                        // Clicking an active arrow, or the opposite arrow,
                        // removes the account's current vote.
                        GameServer.Database.DeleteObject(existingVote);
                    }

                    List<DBTicketVote> votes = GameServer.Database.SelectObjects<DBTicketVote>(
                        DB.Column("TicketID").IsEqualTo(ticketId));
                    foreach (DBTicketVote vote in votes)
                    {
                        int normalizedValue = vote.Value == 0 ? 1 : vote.Value;
                        voteScore += normalizedValue;
                        if (string.Equals(vote.OwnerID, account, StringComparison.OrdinalIgnoreCase))
                            userVote = normalizedValue;
                    }

                    voteScore = Math.Max(0, voteScore);
                    oldVoteScore = Math.Max(0, ticket.Votes);
                    ticket.Votes = voteScore;
                    ticket.Dirty = true;
                    GameServer.Database.SaveObject(ticket);
                }
            }

            if (ticket == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket not found" });
                return;
            }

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
            List<int> attachmentIds = InternalCommunityTicketsRouteHandler.GetAttachmentIds(
                InternalCommunityTicketsRouteHandler.GetValue(request, "attachmentIds"));

            if (string.IsNullOrWhiteSpace(ticketId) || string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(text))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Ticket, account, and comment text are required" });
                return;
            }

            string displayName = InternalCommunityTicketsRouteHandler.GetAccountDisplayNameOrFallback(account);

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
                OwnerName = displayName,
                OwnerType = "website",
                Text = text,
                AttachmentIds = InternalCommunityTicketsRouteHandler.SerializeAttachmentIds(attachmentIds),
                IsInternal = false,
                CreatedAt = DateTime.UtcNow
            };

            GameServer.Database.AddObject(comment);
            await TicketNotificationService.NotifyComment(ticket, comment);
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                comment = InternalCommunityTicketsRouteHandler.ToCommentResponse(
                    comment,
                    null,
                    account,
                    InternalCommunityTicketsRouteHandler.IsStaffAccount(account))
            });
        }
    }
}
