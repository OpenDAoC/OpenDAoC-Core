using System;
using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/cancel-status-effect", "Cancel a positive effect on the player")]
    public class CancelStatusEffect : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            CancelStatusEffectDto dto = JsonConvert.DeserializeObject<CancelStatusEffectDto>(body);

            if (dto == null || (dto.id is not > 0 && dto.tooltipId is not > 0))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "id or tooltipId is required"
                });
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, dto, completionSource) = state;

                try
                {
                    ECSGameEffect effect = null;

                    // Prefer the id the launcher was pushed, which identifies one specific effect. A tooltip id is
                    // shared by every instance of the same spell, so it can only resolve to the last one mapped.
                    if (dto.id is > 0)
                        player.StatusEffectPublisher.TryGetEffect(dto.id.Value, out effect);
                    else
                        effect = player.effectListComponent.TryGetEffectByTooltipId(dto.tooltipId.Value);

                    if (effect == null)
                    {
                        completionSource.SetResult(new
                        {
                            success = false,
                            error = "effect not found"
                        });
                        return;
                    }

                    // Same call the client's cancel packet makes. It owns the rules: negative effects, immunities and
                    // effects that opt out of cancelling are refused here, and the player is told why in game.
                    bool canceled = effect.End(playerCanceled: true);

                    completionSource.SetResult(new
                    {
                        success = canceled,
                        error = canceled ? null : "that effect can't be cancelled"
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

    public class CancelStatusEffectDto
    {
        // The Id from the status effect push. Preferred.
        public int? id
        {
            get;
            set;
        }

        // The Tip from the status effect push, matching what the client's cancel packet sends.
        public int? tooltipId
        {
            get;
            set;
        }
    }
}
