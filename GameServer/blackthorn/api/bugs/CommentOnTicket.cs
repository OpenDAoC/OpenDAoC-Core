using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/bugs/{ticketId}/comment", "Comment on a ticket")]
    public class CommentOnTicket : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );
 
        private static async Task EnsureTicketCommentsCollectionExists()
        {
            await TypesenseService.EnsureTicketCommentsCollectionExists();
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {  
            try
            {

                // Ensure the ticketcomments collection exists in Typesense
                await EnsureTicketCommentsCollectionExists();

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
                log.Info($"Adding comment to ticket with ID: {ticketId}");

                string ownerId = "";
                string ownerName = "";
                string ownerType = "";

                // Authenticate the request
                string btToken = c.Request.Headers["BT"];
                string btApiKey = c.Request.Headers["BTAPI_KEY"];

                if (!string.IsNullOrEmpty(btToken))
                {
                    BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                    if (player != null)
                    {
                        ownerId = player.AccountName;
                        ownerName = InternalCommunityTicketsRouteHandler.GetAccountDisplayName(ownerId);
                        ownerType = "game";
                    }
                }

                // If no player found, try API Key authentication
                if (string.IsNullOrEmpty(ownerId))
                {
                    if (string.IsNullOrEmpty(btApiKey) || btApiKey != ServerProperties.Properties.BTAPI_KEY)
                    {
                        await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                        return;
                    }

                    ownerId = c.Request.Headers["OwnerID"].ToString().Trim();
                    ownerName = c.Request.Headers["OwnerName"].ToString().Trim();
                    ownerType = "editor";
                }

                if (string.IsNullOrWhiteSpace(ownerId) || string.IsNullOrWhiteSpace(ownerName))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Account name and display name are required"
                    });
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

                // Read the request body to get the comment text
                string requestBody;
                using (var reader = new StreamReader(c.Request.Body))
                {
                    requestBody = await reader.ReadToEndAsync();
                }

                // Deserialize the request body
                var commentRequest = JsonConvert.DeserializeObject<CommentRequest>(requestBody);
                
                if (string.IsNullOrWhiteSpace(commentRequest?.Text))
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "Comment text is required" }
                    );
                    return;
                }

                // Create and save the comment to the database
                var comment = new DBTicketComment
                {
                    TicketID = ticketId,
                    OwnerID = ownerId,
                    OwnerName = ownerName,
                    OwnerType = ownerType,
                    Text = commentRequest.Text,
                    IsInternal = false,
                    CreatedAt = DateTime.UtcNow
                };

                GameServer.Database.AddObject(comment);

                // Create document to insert into Typesense
                var document = new Dictionary<string, object>
                {
                    { "id", comment.ObjectId },
                    { "ticket_id", comment.TicketID },
                    { "owner_id", comment.OwnerID },
                    { "owner_name", ownerName },
                    { "owner_type", ownerType },
                    { "text", comment.Text },
                    { "created_at", ((DateTimeOffset)comment.CreatedAt).ToUnixTimeSeconds() }
                };

                // Insert document into Typesense
                await TypesenseService.CreateDocument("ticketcomments", document);
                log.Info($"Comment on ticket '{ticketId}' inserted into Typesense");

                // If the ticket has a Discord thread, send the comment there as well
                if (!string.IsNullOrEmpty(ticket.DiscordThreadID))
                {
                    try
                    {
                        string formattedMessage = $"**{ownerName}** commented:\n{comment.Text}";
                        await DiscordService.SendMessageToThread(
                            ticket.DiscordThreadID,
                            formattedMessage
                        );
                        log.Info($"Comment sent to Discord thread {ticket.DiscordThreadID}");
                    }
                    catch (Exception ex)
                    {
                        // Log the error but don't fail the comment creation
                        log.Error($"Error sending comment to Discord thread: {ex.Message}", ex);
                    }
                }
                else
                {
                    log.Info($"Ticket doesn't have a valid discord thread id");
                }

                BugCommentNotificationService.NotifyTicketOwner(ticket, comment);
                await TicketNotificationService.NotifyComment(ticket, comment);

                // Return success response
                await c.Response.WriteAsJsonAsync(
                    new { 
                        success = true, 
                        message = "Comment added successfully",
                        comment = new {
                            id = comment.ObjectId,
                            ticketId = comment.TicketID,
                            ownerId = comment.OwnerID,
                            ownerName = ownerName,
                            text = comment.Text,
                            createdAt = ((DateTimeOffset)comment.CreatedAt).ToUnixTimeSeconds()
                        }
                    }
                );
            }
            catch (Exception ex)
            {
                log.Error($"Error adding comment: {ex.Message}");
                await c.Response.WriteAsJsonAsync(
                    new { success = false, error = "Failed to add comment" }
                );
            }
        }
    }

    public class CommentRequest
    {
        [JsonProperty("text")]
        public string Text { get; set; }
    }
}
