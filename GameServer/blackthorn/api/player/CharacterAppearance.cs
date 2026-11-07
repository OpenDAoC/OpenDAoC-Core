using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    // The Character window's doll buttons: the same switches as /helm, /cloak on|off and /hood.
    // Each field left out keeps its current value.
    [APIRoute(APIMethod.POST, "/character-appearance", "Show or hide the helm and cloak, or raise the hood")]
    public class SetCharacterAppearance : InGameRouteHandler
    {
        private sealed class Body
        {
            public bool? helmHidden { get; set; }
            public bool? cloakHidden { get; set; }
            public bool? hoodUp { get; set; }
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            BTPlayer player = Player;
            if (player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            Body body = null;
            try { body = JsonConvert.DeserializeObject<Body>(await reader.ReadToEndAsync()); } catch { }
            if (body == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing data" });
                taskCompletionSource.SetResult();
                return;
            }

            TaskCompletionSource<object> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, body, done) = state;
                try
                {
                    // The setters send the appearance update and the game's own chat line, as the commands do.
                    if (body.helmHidden is bool helm && helm != player.IsHelmInvisible)
                        player.IsHelmInvisible = helm;
                    if (body.cloakHidden is bool cloak && cloak != player.IsCloakInvisible)
                        player.IsCloakInvisible = cloak;
                    if (body.hoodUp is bool hood && hood != player.IsCloakHoodUp)
                        player.IsCloakHoodUp = hood;
                    player.WebSocket?.SendCharacterSheetImmediately();
                    done.SetResult(new
                    {
                        success = true,
                        helmHidden = player.IsHelmInvisible,
                        cloakHidden = player.IsCloakInvisible,
                        hoodUp = player.IsCloakHoodUp,
                    });
                }
                catch
                {
                    done.SetResult(new { success = false, error = "Could not change your appearance." });
                }
            }, (player, body, done));

            await c.Response.WriteAsJsonAsync(await done.Task);
            taskCompletionSource.SetResult();
        }
    }
}
