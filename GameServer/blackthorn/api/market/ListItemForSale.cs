using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/market/list", "List an item for sale on the market")]
    public class ListItemForSale : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
        {
            await base.HandleRequest(c, completion);
            if (Player == null) return;
            using var reader = new StreamReader(c.Request.Body);
            BuyItemDto dto = JsonConvert.DeserializeObject<BuyItemDto>(await reader.ReadToEndAsync());
            if (dto == null || string.IsNullOrEmpty(dto.objectId) || dto.price <= 0)
            { await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid item or price" }); return; }
            TaskCompletionSource<object> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, dto, result) = state;
                try
                {
                    bool listed = PlayerMarketService.List(player, dto.objectId, dto.price, out string error);
                    result.SetResult(new { success = listed, error });
                }
                catch (System.Exception ex) { result.SetException(ex); }
            }, (Player, dto, result));
            await c.Response.WriteAsJsonAsync(await result.Task);
            completion.TrySetResult();
        }
    }
}
