using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using log4net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/bugs/{bugId}", "Gets bug info")]
    public class GetBug : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {   
            try
            {
                // Get the bugId from the route parameters
                var routeValues = c.Request.RouteValues;
                if (
                    !routeValues.ContainsKey("bugId")
                    || string.IsNullOrEmpty(routeValues["bugId"]?.ToString())
                )
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "Bug ID is required" }
                    );
                    return;
                }

                string bugId = routeValues["bugId"].ToString();
                log.Info($"Fetching bug with IDdd: {bugId}");


                // Authenticate the request
                string btToken = c.Request.Headers["BT"];
                BTPlayer player = null;
                if (!string.IsNullOrEmpty(btToken))
                {
                    player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                }
                /*
                BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                if (player == null)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "no player found" }
                    );
                    return;
                }*/

              
                // Query the tickets table for the bug with the specified ID and type = 1
                var bug = GameServer.Database.SelectObject<DBTicket>(
                    DB.Column("ID").IsEqualTo(bugId).And(DB.Column("Type").IsEqualTo(1))
                );

                if (bug == null)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "Bug not found" }
                    );
                    return;
                }

                bool hasVoted = false;
                if (player != null)
                {
                    // Check if the player has voted on this ticket
                    var vote = GameServer.Database.SelectObject<DBTicketVote>(
                        DB.Column("TicketID").IsEqualTo(bugId).And(DB.Column("OwnerID").IsEqualTo(player.InternalID))
                    );

                    hasVoted = vote != null;
                }
               

               // Get the total vote count for this ticket
               var voteCount = GameServer.Database.GetObjectCount<DBTicketVote>($"TicketID = '{GameServer.Database.Escape(bugId)}'");

                // Read comments from the database so every stored Discord, player,
                // supporter, admin, and developer message is returned.
                var comments = TypesenseService.GetCommentsFromDatabase(bugId);
                DateTimeOffset dto = new DateTimeOffset(bug.CreatedAt);
                DBTicketMetadata metadata = DBTicketMetadata.FromJson(bug.Metadata);
                // Return the bug data with comments and vote count
                await c.Response.WriteAsJsonAsync(
                    new
                    {
                        success = true,
                        bug = new
                        {
                            id = bug.ID,
                            title = bug.Title,
                            description = bug.Description,
                            ownerId = bug.OwnerID,
                            createdAt = dto.ToUnixTimeSeconds(),
                            hasVoted = hasVoted,
                            voteCount = voteCount,
                            comments = comments,
                            isOwner = string.Equals(bug.OwnerID, player?.AccountName, StringComparison.OrdinalIgnoreCase),
                            forumPostUrl = bug.ForumPostUrl,
                            screenshots = metadata?.Screenshots ?? new List<string>()
                        }
                    }
                );
            }
            catch (Exception ex)
            {
                log.Error($"Error retrieving bug: {ex.Message}");
                await c.Response.WriteAsJsonAsync(
                    new { success = false, error = "Failed to retrieve bug information" }
                );
            }
        }

        /*    IEnumerable<string> ownerIds = comments.Select(a => GameServer.Database.Escape( a.OwnerId));
            if (ownerIds.ToArray().Length > 0)
            {
                string sql = $"DOLCharacters_ID IN ({string.Join(",", ownerIds.Select(o => "\"" + o + "\"").ToList())})";
                List<DbCoreCharacter> characters = GameServer.Database.SelectObjectsRaw<DbCoreCharacter>(sql).ToList();
                foreach (var comment in comments)
                {
                    DbCoreCharacter foundCharacter = characters.FirstOrDefault(a => a.ObjectId == comment.OwnerId);
                    comment.OwnerName = foundCharacter != null ? foundCharacter.Name : "Anonymous";
                }
            }*/
            //return comments;
       // }
    }

    public class TypesenseCommentsResponse
    {
        [JsonProperty("hits")]
        public List<TypesenseCommentHit> Hits { get; set; }
    }

    public class TypesenseCommentHit
    {
        [JsonProperty("document")]
        public TypesenseCommentDocument Document { get; set; }
    }

    public class TypesenseCommentDocument
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("ticket_id")]
        public string TicketId { get; set; }

        [JsonProperty("owner_id")]
        public string OwnerId { get; set; }
        [JsonProperty("owner_name")]
        public string OwnerName { get; set; }

        [JsonProperty("owner_type")]
        public string OwnerType { get; set; }


        [JsonProperty("text")]
        public string Text { get; set; }

        [JsonProperty("created_at")]
        public long CreatedAt { get; set; }
    }

    public class CommentData
    {
        public string Id { get; set; }
        public string TicketId { get; set; }
        public string OwnerId { get; set; }
        public string Text { get; set; }
        public long CreatedAt { get; set; }
        public string OwnerName { get; set; }
        public string OwnerType { get; set; }
    }
}
