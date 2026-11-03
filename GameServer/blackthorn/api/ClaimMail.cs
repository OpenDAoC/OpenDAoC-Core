using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/mail/claim", "Claim mail item")]
    public class ClaimMail : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
        {
            await base.HandleRequest(c, completion);
            if (Player == null) return;
            using var reader = new StreamReader(c.Request.Body);
            ClaimMailDto dto = JsonConvert.DeserializeObject<ClaimMailDto>(await reader.ReadToEndAsync());
            if (dto == null || string.IsNullOrEmpty(dto.objectId) || !CharacterModeRules.CanUseSharedEconomy(Player, true))
            { await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid mail request" }); return; }
            TaskCompletionSource<object> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, id, result) = state;
                try
                {
                    bool claimed = PlayerMarketService.Claim(player, GameServer.Database.FindObjectByKey<DBMail>(id), out string error);
                    result.SetResult(new { success = claimed, error });
                }
                catch (System.Exception ex) { result.SetException(ex); }
            }, (Player, dto.objectId, result));
            await c.Response.WriteAsJsonAsync(await result.Task);
            completion.TrySetResult();
        }
    }
    public class ClaimMailDto { public string objectId { get; set; } }
}
