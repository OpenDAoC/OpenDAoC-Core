using System;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using DOL.GS.PacketHandler;
using DOL.Database;
using DOL.GS.Quests;

namespace DOL.GS.API.Routes
{
    /// <summary>
    /// DTO for quest management request
    /// </summary>
    public class QuestManagementDto
    {
        public int QuestId { get; set; }
        public int QuestStepId { get; set; }
    }

    /// <summary>
    /// Handles the /quest/manage API route for quest assignment and step management
    /// </summary>
    [APIRoute(APIMethod.POST, "/quest/manage", "Manages quest assignment and step progression")]
    public class QuestManagementRouteHandler : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Handles the quest management request
        /// </summary>
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            // Assigning quests and jumping to arbitrary steps is a GM tool only.
            if (!GmNpcApi.IsGm(Player))
            {
                c.Response.StatusCode = StatusCodes.Status403Forbidden;
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "GM privileges required."
                });
                return;
            }

            try
            {
                // Parse the request body
                using var reader = new StreamReader(c.Request.Body);
                var body = await reader.ReadToEndAsync();
                var request = JsonConvert.DeserializeObject<QuestManagementDto>(body);

                if (request == null)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Invalid request format"
                    });
                    return;
                }

                // Validate request
                if (request.QuestId <= 0)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Invalid quest ID"
                    });
                    return;
                }

                if (request.QuestStepId <= 0)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Invalid quest step ID"
                    });
                    return;
                }

                // Execute quest management through the game loop
                GameLoopService.Instance.Post(static async state =>
                {
                    var (httpContext, gamePlayer, taskCompletionSource, questId, questStepId) = state;

                    try
                    {
                        string result = await ManageQuest(gamePlayer, questId, questStepId);
                        
                        await httpContext.Response.WriteAsJsonAsync(new
                        {
                            success = true,
                            message = result
                        });
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Error managing quest for player {gamePlayer.Name}: {ex.Message}", ex);
                        
                        await httpContext.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "An error occurred while managing the quest"
                        });
                    }
                    finally
                    {
                        taskCompletionSource.SetResult();
                    }
                }, (context: c, Player: Player, taskCompletionSource: taskCompletionSource, questId: request.QuestId, questStepId: request.QuestStepId));

                await taskCompletionSource.Task;
            }
            catch (JsonException)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid JSON format"
                });
            }
            catch (Exception ex)
            {
                log.Error($"Error processing quest management request: {ex.Message}", ex);
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "An unexpected error occurred"
                });
            }
        }

        /// <summary>
        /// Manages quest assignment and step progression
        /// </summary>
        private static async Task<string> ManageQuest(BTPlayer player, int questId, int questStepId)
        {
            // Check if the quest exists in the cache
            var baseQuest = GameObject.DataQuestCache.FirstOrDefault(q => q.ID == questId);
            if (baseQuest == null)
            {
                return $"Quest with ID {questId} not found";
            }

            // Check if player already has this quest
            var existingQuest = player.QuestList.Keys.OfType<PlayerRewardQuestProgress>().FirstOrDefault(q => q.ID == questId);
            
            if (existingQuest == null)
            {
                // Player doesn't have the quest, give it to them
                player.GiveQuest(questId, true); // true for silent mode
                
                // Get the newly assigned quest
                existingQuest = player.QuestList.Keys.OfType<PlayerRewardQuestProgress>().FirstOrDefault(q => q.ID == questId);
                
                if (existingQuest == null)
                {
                    return $"Failed to assign quest {baseQuest.Name}";
                }

                // Now set the step
                var targetGoal = existingQuest.Goals.FirstOrDefault(g => g.ID == questStepId);
                if (targetGoal == null)
                {
                    return $"Quest step {questStepId} not found in quest {baseQuest.Name}";
                }

                existingQuest.CurrentGoal = targetGoal;
                existingQuest.CurrentGoal.Load();
                existingQuest.CurrentGoal.Current = 0;
                
                // Send message to player
                player.Out.SendMessage($"Quest '{baseQuest.Name}' has been assigned and set to step: {targetGoal.Description}", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
                // Update quest UI
                player.OnQuestsChanged();
                player.Out.SendQuestListUpdate();
                
                return $"Quest '{baseQuest.Name}' assigned and set to step: {targetGoal.Description}";
            }
            else
            {
                // Player already has the quest, change the step
                var targetGoal = existingQuest.Goals.FirstOrDefault(g => g.ID == questStepId);
                if (targetGoal == null)
                {
                    return $"Quest step {questStepId} not found in quest {baseQuest.Name}";
                }

                // Set the current goal
                existingQuest.CurrentGoal = targetGoal;
                existingQuest.CurrentGoal.Load();
                existingQuest.CurrentGoal.Current = 0;

                // Send message to player
                player.Out.SendMessage($"Quest '{baseQuest.Name}' step changed to: {targetGoal.Description}", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
                // Update quest UI
                player.OnQuestsChanged();
                player.Out.SendQuestListUpdate();
                
                return $"Quest '{baseQuest.Name}' step changed to: {targetGoal.Description}";
            }
        }
    }
} 