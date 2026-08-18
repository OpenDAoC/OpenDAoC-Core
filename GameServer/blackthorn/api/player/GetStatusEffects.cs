using System;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Realtime;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/status-effects", "Get the buffs and debuffs currently on the player")]
    public class GetStatusEffects : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, completionSource) = state;

                try
                {
                    // Built on the game loop because it walks the live effect list. Also resyncs the push tracking,
                    // so the deltas that follow continue from this response's sequence number.
                    StatusEffectsUpdateMessage snapshot = player.StatusEffectPublisher.BuildSnapshot();

                    completionSource.SetResult(new
                    {
                        success = true,
                        seq = snapshot.Seq,
                        effects = snapshot.Effects
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }
    }
}
