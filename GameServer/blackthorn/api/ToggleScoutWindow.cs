using System;
using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/toggle-scout-window", "Enable or disable opening the scouting report window when new intel arrives")]
    public class ToggleScoutWindow : InGameRouteHandler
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

            ToggleScoutWindowDto dto = JsonConvert.DeserializeObject<ToggleScoutWindowDto>(body);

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
                var (accountName, autoOpen, completionSource) = state;

                try
                {
                    bool success = ScoutingPostService.TrySetScoutWindowAutoOpen(accountName, autoOpen, out string error);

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
            }, (AccountName, autoOpen: dto.autoOpen, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class ToggleScoutWindowDto
    {
        public bool autoOpen
        {
            get;
            set;
        }
    }
}
