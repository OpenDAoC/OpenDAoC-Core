using System;
using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/toggle-game-effect-icons", "Show or hide the player's game effect icons")]
    public class ToggleGameEffectIcons : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();

            ToggleGameEffectIconsDto dto = JsonConvert.DeserializeObject<ToggleGameEffectIconsDto>(body);

            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "hidden is required"
                });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, dto, completionSource) = state;

                try
                {
                    bool hidden = dto.hidden;

                    player.HideGameEffectIcons = hidden;
                    GameServer.Database.SaveObject(player.Client.Account);

                    if (player.effectListComponent is PlayerEffectListComponent effects)
                    {
                        // Going hidden clears whatever the client is showing; going visible re-sends everything it
                        // missed while suppressed.
                        if (hidden)
                            effects.ClearClientIcons();
                        else
                            effects.RefreshClientIcons();
                    }

                    completionSource.SetResult(new
                    {
                        success = true,
                        hidden
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    public class ToggleGameEffectIconsDto
    {
        // true hides the game client's effect icons, false shows them.
        public bool hidden
        {
            get;
            set;
        }
    }
}
