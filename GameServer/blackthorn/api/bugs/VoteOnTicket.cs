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
using DOL.GS.Services;

namespace DOL.GS
{
    public class VoteOnTicket
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        static VoteOnTicket() { }

        public static async Task Handle(HttpContext c)
        {
            try
            {
                // Get the ticketId from the route parameters
                var routeValues = c.Request.RouteValues;
                if (
                    !routeValues.ContainsKey("ticketId")
                    || string.IsNullOrEmpty(routeValues["ticketId"]?.ToString())
                )
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "Ticket ID is required" }
                    );
                    return;
                }

                string ticketId = routeValues["ticketId"].ToString();

                // Authenticate the request
                string btToken = c.Request.Headers["BT"];
                if (string.IsNullOrEmpty(btToken))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                    return;
                }

                BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                if (player == null)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "no player found" }
                    );
                    return;
                }

                // Verify the ticket exists
                var ticket = GameServer.Database.SelectObject<DBTicket>(
                    DB.Column("ID").IsEqualTo(ticketId).And(DB.Column("Type").IsEqualTo(1))
                );

                if (ticket == null)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "Ticket not found" }
                    );
                    return;
                }

                // Check if the player has already voted on this ticket
                var existingVote = GameServer.Database.SelectObject<DBTicketVote>(
                    DB.Column("TicketID").IsEqualTo(ticketId).And(DB.Column("OwnerID").IsEqualTo(player.OwnerID))
                );

                if (existingVote != null)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "You have already voted on this ticket" }
                    );
                    return;
                }

                // Create and save the new vote
                var vote = new DBTicketVote
                {
                    TicketID = ticketId,
                    OwnerID = player.InternalID,
                    CreatedAt = DateTime.UtcNow
                };

                GameServer.Database.AddObject(vote);

                // Count the total votes for this ticket
                int oldVoteCount = ticket.Votes;
                int voteCount = GameServer.Database.GetObjectCount<DBTicketVote>($"TicketID = '{GameServer.Database.Escape(ticketId)}'");
                
                // Update the ticket's vote count
                ticket.Votes = voteCount;
                ticket.Dirty = true;
                GameServer.Database.SaveObject(ticket);
                await TicketNotificationService.NotifyVotesChanged(ticket, player.Name, oldVoteCount, voteCount);

                // Return success response
                await c.Response.WriteAsJsonAsync(
                    new { success = true, message = "Vote recorded successfully", votes = voteCount }
                );
            }
            catch (Exception ex)
            {
                log.Error($"Error recording vote: {ex.Message}");
                await c.Response.WriteAsJsonAsync(
                    new { success = false, error = "Failed to record vote" }
                );
            }
        }
    }
}
