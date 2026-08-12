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
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || string.IsNullOrWhiteSpace(AccountName))
            {
                taskCompletionSource.SetResult();
                return;
            }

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
                taskCompletionSource.SetResult();
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, btuiMenuEnabled, completionSource) = state;

                try
                {
                    bool success = BTMiniMenuCommandHandler.TrySetBtuiMenuOnLoginEnabled(accountName, btuiMenuEnabled, out string error);

                    completionSource.SetResult(new
                    {
                        success,
                        error
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (AccountName, btuiMenuEnabled: dto.btuiMenuEnabled, completionSource));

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
