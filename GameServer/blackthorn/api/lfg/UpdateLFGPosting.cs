using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/lfg/update-posting", "Update an existing LFG posting")]
    public class UpdateLFGPosting : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
            { 
                taskCompletionSource.SetResult();
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            UpdateLFGPostingDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<UpdateLFGPostingDto>(body);
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize CreateLFGPostingDto for update: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Missing request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, responseCompletionSource, dto) = state;

                try
                {
                    // "Now" can omit startTime from the payload; normalize defaults to current UTC.
                    var normalizedStartTime = dto.startTime <= DateTime.UnixEpoch
                        ? DateTime.UtcNow
                        : dto.startTime.ToUniversalTime();

                    // Build config from DTO
                    var config = new LFGPostingConfig
                    {
                        ActivityType = dto.ActivityType, 
                        TimeType = dto.TimeType,
                        Objective = dto.Objective,
                        NeededRoles = dto.NeededRoles,
                        MinLevel = dto.MinLevel,
                        MaxLevel = dto.MaxLevel,
                        AutosplitCoins = dto.AutosplitCoins,
                        AutosplitLoot = dto.AutosplitLoot, 
                        StartTime = normalizedStartTime
                    };

                    // Update the posting
                    var success = LFGPostingService.Instance.UpdatePosting(player,dto.postingId,  config);

                    if (!success)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Failed to update posting. You may not have an active posting."
                        });
                        return;
                    }

                    // Return success
                    responseCompletionSource.SetResult(new
                    {
                        success = true
                    });

                    log.Info($"[API] Updated LFG posting for {player.Name}");
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error updating LFG posting: {ex.Message}", ex);
                    responseCompletionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while updating the posting"
                    });
                }

            }, (Player, responseCompletionSource, dto));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
            await taskCompletionSource.Task;
        }
    }
    public class UpdateLFGPostingDto : CreateLFGPostingDto
    {
        public string postingId
        {
            get;
            set;
        }
    }
}
