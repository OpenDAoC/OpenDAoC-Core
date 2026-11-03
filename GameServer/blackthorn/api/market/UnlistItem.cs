using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/market/unlist", "Unlist item from market")]
    public class UnlistItem : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
        {
            await base.HandleRequest(c, completion);
            if (Player == null) return;
            using var reader = new StreamReader(c.Request.Body);
            UnlistItemDto dto = JsonConvert.DeserializeObject<UnlistItemDto>(await reader.ReadToEndAsync());
            if (dto == null || string.IsNullOrEmpty(dto.objectId) || !CharacterModeRules.CanUseSharedEconomy(Player, true))
            { await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid listing request" }); return; }
            TaskCompletionSource<object> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, id, result) = state;
                try
                {
                    bool unlisted = PlayerMarketService.Unlist(player, id, out string error);
                    result.SetResult(new { success = unlisted, error });
                }
                catch (System.Exception ex) { result.SetException(ex); }
            }, (Player, dto.objectId, result));
            await c.Response.WriteAsJsonAsync(await result.Task);
            completion.TrySetResult();
        }
    }
    public class UnlistItemDto { public string objectId { get; set; } }
}
