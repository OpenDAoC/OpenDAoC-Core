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
    [APIRoute(APIMethod.POST, "/toggle-btui-menu", "Enable or disable opening the Blackthorn UI menu on login")]
    public class ToggleBtuiMenu : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            ToggleBtuiMenuDto dto = JsonConvert.DeserializeObject<ToggleBtuiMenuDto>(body);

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
                var (player, btuiMenuEnabled, completionSource) = state;

                try
                {
                    BTMiniMenuCommandHandler.SetBtuiMenuOnLoginEnabled(player, btuiMenuEnabled);

                    completionSource.SetResult(new
                    {
                        success = true
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, btuiMenuEnabled: dto.btuiMenuEnabled, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class ToggleBtuiMenuDto
    {
        public bool btuiMenuEnabled
        {
            get;
            set;
        }
    }
}
