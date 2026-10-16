using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    // Lightweight poll for the /enhance window: incoming requests awaiting this player's approval and
    // outgoing requests this player is waiting on. Kept separate from get-players so the window can
    // poll it frequently without rebuilding every nearby player's enhancement previews.
    [APIRoute(APIMethod.GET, "/enhance/requests", "Get pending enhancement requests")]
    public class EnhanceRequests : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string btToken = c.Request.Headers["BT"];
            BTPlayer player = string.IsNullOrEmpty(btToken) ? null : BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no player found" });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            // Pruning expired requests reads live inventory state, so run it on the game loop.
            GameLoopService.Instance.Post(static state =>
            {
                var (player, completionSource) = state;

                try
                {
                    completionSource.SetResult(new
                    {
                        success = true,
                        pendingRequests = EnhancementRequestDto.ForTarget(player),
                        outgoingRequests = EnhancementRequestDto.ForEnhancer(player)
                    });
                }
                catch (System.Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (player, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }
}
