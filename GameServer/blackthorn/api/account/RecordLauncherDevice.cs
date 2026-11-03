using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    /// <summary>
    /// Records launcher device metadata after authentication. This is deliberately
    /// separate from /login so authentication never waits on device/loyalty writes.
    /// </summary>
    [APIRoute(APIMethod.POST, "/session/device", "Records launcher device metadata")]
    public sealed class RecordLauncherDevice : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (string.IsNullOrWhiteSpace(AccountName))
            {
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            LauncherDeviceRequest request = JsonConvert.DeserializeObject<LauncherDeviceRequest>(await reader.ReadToEndAsync());
            if (!string.IsNullOrWhiteSpace(request?.hwid))
            {
                RealmStandingDeviceService.RecordDevice(
                    AccountName,
                    request.hwid,
                    LoginRouteHandler.GetIpAddress(c),
                    request.version,
                    request.os);
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true
            });
            taskCompletionSource.SetResult();
        }
    }

    public sealed class LauncherDeviceRequest
    {
        public string hwid { get; set; }
        public string version { get; set; }
        public string os { get; set; }
    }
}
