using System;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using Microsoft.AspNetCore.Http;
using DOL.GS.Services;

namespace DOL.GS
{
    public class VoteOnTicket
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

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

                string accountName = player.AccountName;
                string displayName = InternalCommunityTicketsRouteHandler.GetAccountDisplayName(accountName);
                if (string.IsNullOrWhiteSpace(displayName))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "The authenticated account must have a display name" });
                    return;
                }

                DBTicket ticket = null;
                bool alreadyVoted = false;
                int oldVoteCount = 0;
                int voteCount = 0;

                lock (InternalCommunityTicketsRouteHandler.VoteLock)
                {
                    // Verify the ticket and insert the vote atomically with the
                    // duplicate check. The shared lock also covers the newer
                    // community vote endpoint.
                    ticket = GameServer.Database.SelectObject<DBTicket>(
                        DB.Column("ID").IsEqualTo(ticketId).And(DB.Column("Type").IsEqualTo(1))
                    );

                    if (ticket != null)
                    {
                        DBTicketVote existingVote = GameServer.Database.SelectObject<DBTicketVote>(
                            DB.Column("TicketID").IsEqualTo(ticketId).And(DB.Column("OwnerID").IsEqualTo(accountName))
                        );

                        if (existingVote != null)
                        {
                            alreadyVoted = true;
                        }
                        else
                        {
                            DBTicketVote vote = new DBTicketVote
                            {
                                TicketID = ticketId,
                                OwnerID = accountName,
                                CreatedAt = DateTime.UtcNow
                            };

                            GameServer.Database.AddObject(vote);
                            oldVoteCount = ticket.Votes;
                            voteCount = GameServer.Database.GetObjectCount<DBTicketVote>(
                                $"TicketID = '{GameServer.Database.Escape(ticketId)}'");
                            ticket.Votes = voteCount;
                            ticket.Dirty = true;
                            GameServer.Database.SaveObject(ticket);
                        }
                    }
                }

                if (ticket == null)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "Ticket not found" }
                    );
                    return;
                }

                if (alreadyVoted)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "You have already voted on this ticket" }
                    );
                    return;
                }

                await TicketNotificationService.NotifyVotesChanged(ticket, displayName, oldVoteCount, voteCount);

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
