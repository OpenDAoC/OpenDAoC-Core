using System;
using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/quest-tracker/open", "Remember whether this character's /questsview tracker is open, so it reopens at login")]
    public class SetQuestTrackerOpen : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || Player == null)
            {
                taskCompletionSource.SetResult();
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            SetQuestTrackerOpenDto dto = JsonConvert.DeserializeObject<SetQuestTrackerOpenDto>(await reader.ReadToEndAsync());
            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing data" });
                taskCompletionSource.SetResult();
                return;
            }

            TaskCompletionSource<bool> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, open, done) = state;
                try
                {
                    QuestTrackerWindowService.SetOpen(player, open);
                    done.SetResult(true);
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            }, (Player, open: dto.open, done));

            await c.Response.WriteAsJsonAsync(new { success = await done.Task });
            taskCompletionSource.SetResult();
        }
    }

    public class SetQuestTrackerOpenDto
    {
        public bool open { get; set; }
    }
}
