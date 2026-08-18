using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using DOL.GS.Services;

namespace DOL.GS
{
    public class EditBug
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        static EditBug() { }

        public static async Task Handle(HttpContext c)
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
                log.Info($"Editing bug with ID: {bugId}");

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

                // Check if the player is the owner of the bug
                if (!string.Equals(bug.OwnerID, player.AccountName, StringComparison.OrdinalIgnoreCase))
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "You can only edit your own bug reports" }
                    );
                    return;
                }

                // Parse the request body
                EditBugDto editBugDto;
                using (var reader = new StreamReader(c.Request.Body))
                {
                    var body = await reader.ReadToEndAsync();
                    editBugDto = JsonConvert.DeserializeObject<EditBugDto>(body);
                }

                // Validate the request
                if (editBugDto == null)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "Invalid request body" }
                    );
                    return;
                }

                // Update the bug fields
                bool hasChanges = false;

                if (!string.IsNullOrEmpty(editBugDto.Title))
                {
                    bug.Title = editBugDto.Title;
                    hasChanges = true;
                }

                if (!string.IsNullOrEmpty(editBugDto.Description))
                {
                    bug.Description = editBugDto.Description;
                    hasChanges = true;
                }

                if (!hasChanges)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "No changes were provided" }
                    );
                    return;
                }

                // Save the updated bug to the database
                GameServer.Database.SaveObject(bug);
                log.Info($"Bug {bugId} updated successfully by {player.Name}");
                await TicketNotificationService.NotifyUpdated(bug, player.Name, "Title or description changed.");

                // Update the Typesense document if it exists
                await TypesenseService.UpdateBugInTypesense(bug, player);

                // If there's a Discord thread associated with this ticket, update the message there
                if (!string.IsNullOrEmpty(bug.DiscordThreadID))
                {
                    try
                    {
                        await DiscordService.UpdateBugInDiscord(bug);
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Failed to update bug in Discord: {ex.Message}", ex);
                        // Continue execution even if Discord update fails
                    }
                }

                // Return success response
                DateTimeOffset dto = new DateTimeOffset(bug.CreatedAt);
                DBTicketMetadata metadata = DBTicketMetadata.FromJson(bug.Metadata);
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
                            ownerName = bug.OwnerName,
                            createdAt = dto.ToUnixTimeSeconds(),
                            screenshots = metadata?.Screenshots ?? new List<string>()
                        }
                    }
                );
            }
            catch (Exception ex)
            {
                log.Error($"Error editing bug: {ex.Message}", ex);
                await c.Response.WriteAsJsonAsync(
                    new { success = false, error = "Failed to edit bug" }
                );
            }
        }
    }

    public class EditBugDto
    {
        [JsonProperty("title")]
        public string Title { get; set; }

        [JsonProperty("description")]
        public string Description { get; set; }
    }
}
