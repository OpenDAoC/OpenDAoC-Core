using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/account/killspam", "Get account-wide frontier kill messages")]
    public class GetKillSpamSettings : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (!c.Response.HasStarted && !string.IsNullOrWhiteSpace(AccountName))
                await c.Response.WriteAsJsonAsync(new { success = true, mode = KillSpamSettingsService.Name(KillSpamSettingsService.GetMode(AccountName)) });
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/account/killspam", "Set account-wide frontier kill messages")]
    public class SetKillSpamSettings : InGameRouteHandler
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

            KillSpamSettingsDto dto = null;
            try
            {
                using var reader = new StreamReader(c.Request.Body);
                dto = JsonConvert.DeserializeObject<KillSpamSettingsDto>(await reader.ReadToEndAsync());
            }
            catch (JsonException) { }

            if (!KillSpamSettingsService.TryParse(dto?.mode, out KillSpamMode mode))
            {
                c.Response.StatusCode = StatusCodes.Status400BadRequest;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Choose global, pvp, zone, or off." });
            }
            else
            {
                bool success = KillSpamSettingsService.TrySetMode(AccountName, mode, out string error);
                await c.Response.WriteAsJsonAsync(new { success, mode = KillSpamSettingsService.Name(KillSpamSettingsService.GetMode(AccountName)), error });
            }
            taskCompletionSource.SetResult();
        }
    }

    public class KillSpamSettingsDto
    {
        public string mode { get; set; }
    }
}
