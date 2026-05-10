using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using log4net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using System.Text.Json.Serialization;
using System.Net.Http;
using System.Text;
using DOL.GS.Services;

namespace DOL.GS
{
    public class GetUserBugs
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        static GetUserBugs() { }

        public static async Task Handle(HttpContext c)
        {
            try
            {
                // Authenticate the request
                string btToken = c.Request.Headers["BT"];
                if (string.IsNullOrEmpty(btToken))
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "Authentication required" }
                    );
                    return;
                }

                BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                if (player == null)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "No player found" }
                    );
                    return;
                }

                log.Info($"Fetching bugs for player: {player.Name} (ID: {player.InternalID})");

                // Query the tickets table for all bugs owned by this player with type = 1
                var bugs = GameServer.Database.SelectObjects<DBTicket>(
                    DB.Column("OwnerID").IsEqualTo(player.InternalID).And(DB.Column("Type").IsEqualTo(1))
                );

                if (bugs == null || !bugs.Any())
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = true, bugs = new List<object>() }
                    );
                    return;
                }

                // Create a list to hold the formatted bug data
                var formattedBugs = new List<object>();

                foreach (var bug in bugs)
                {
                    // Check if the player has voted on this ticket
                    var vote = GameServer.Database.SelectObject<DBTicketVote>(
                        DB.Column("TicketID").IsEqualTo(bug.ID).And(DB.Column("OwnerID").IsEqualTo(player.InternalID))
                    );
                    bool hasVoted = vote != null;

                    // Get the total vote count for this ticket
                    var voteCount = GameServer.Database.GetObjectCount<DBTicketVote>($"TicketID = '{GameServer.Database.Escape(bug.ID)}'");

                    // Fetch comments from Typesense
                    var comments = await GetCommentsFromTypesense(bug.ID);

                    DateTimeOffset dto = new DateTimeOffset(bug.CreatedAt);
                    DBTicketMetadata metadata = DBTicketMetadata.FromJson(bug.Metadata);
                    formattedBugs.Add(new
                    {
                        id = bug.ID,
                        title = bug.Title,
                        description = bug.Description,
                        ownerId = bug.OwnerID,
                        ownerName = bug.OwnerName,
                        createdAt = dto.ToUnixTimeSeconds(),
                        hasVoted = hasVoted,
                        voteCount = voteCount,
                        comments = comments,
                        screenshots = metadata?.Screenshots ?? new List<string>()
                    });
                }

                // Return the bugs data
                await c.Response.WriteAsJsonAsync(
                    new
                    {
                        success = true,
                        bugs = formattedBugs
                    }
                );
            }
            catch (Exception ex)
            {
                log.Error($"Error retrieving user bugs: {ex.Message}", ex);
                await c.Response.WriteAsJsonAsync(
                    new { success = false, error = "Failed to retrieve bug information" }
                );
            }
        }

        private static async Task<List<CommentData>> GetCommentsFromTypesense(string ticketId)
        {
            return await TypesenseService.GetCommentsForTicket(ticketId);
        }
    }
}
