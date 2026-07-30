using DOL.GS.API;
using DOL.GS.API.Realtime;
using DOL.GS.API.Routes;
using DOL.Database;
using Microsoft.AspNetCore.Http;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/queue/enter", "Request admission to the game queue")]
    public class EnterQueue : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (string.IsNullOrWhiteSpace(AccountName))
                return;

            // Resolve the current privilege from the account instead of trusting
            // the privilege claim in a long-lived launcher token. Privilege
            // changes must take effect immediately for queue admission.
            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(AccountName);
            bool bypassQueue = LauncherQueueService.IsQueueBypassAccount(account);
            QueueStateUpdateMessage snapshot = LauncherQueueService.Instance.RequestAdmission(AccountName, c.Request.Headers["BT"], bypassQueue);

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                queue = snapshot
            });
        }
    }

    [APIRoute(APIMethod.POST, "/queue/leave", "Leave the game queue")]
    public class LeaveQueue : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (string.IsNullOrWhiteSpace(AccountName))
                return;

            QueueStateUpdateMessage snapshot = LauncherQueueService.Instance.Leave(AccountName);
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                queue = snapshot
            });
        }
    }
}
