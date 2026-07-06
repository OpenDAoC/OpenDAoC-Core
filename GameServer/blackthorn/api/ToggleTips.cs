using System;
using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Commands;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/toggle-tips", "Enable or disable in-game tips")]
    public class ToggleTips : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            ToggleTipsDto dto = JsonConvert.DeserializeObject<ToggleTipsDto>(body);

            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "missing data"
                });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, tipsEnabled, completionSource) = state;

                try
                {
                    TipsCommandHandler.SetTipsEnabled(player, tipsEnabled);

                    completionSource.SetResult(new
                    {
                        success = true
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, tipsEnabled: dto.tipsEnabled, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class ToggleTipsDto
    {
        public bool tipsEnabled
        {
            get;
            set;
        }
    }
}
