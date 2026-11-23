using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    internal static class BuybackRouteHelper
    {
        public static async Task<object> RunOnGameLoop(BTPlayer player, Func<BTPlayer, object> work)
        {
            TaskCompletionSource<object> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, work, done) = state;
                try
                {
                    done.SetResult(work(player));
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            }, (player, work, done));
            return await done.Task;
        }

        public static object NotOpen() => new { success = false, error = "You are not talking to a merchant." };
    }

    [APIRoute(APIMethod.GET, "/merchant/buyback/current", "The open Buyback window's merchant and the items the player can buy back")]
    public class GetCurrentBuyback : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || Player == null)
                return;

            object result = await BuybackRouteHelper.RunOnGameLoop(Player, player =>
            {
                GameMerchant merchant = BTUIBuybackWindow.GetMerchant(player);
                if (merchant == null)
                    return BuybackRouteHelper.NotOpen();
                return new { success = true, data = BTUIBuybackWindow.BuildData(player, merchant) };
            });

            await c.Response.WriteAsJsonAsync(result);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/merchant/buyback/buy", "Buy back one item the player sold, from the merchant whose Buyback window is open")]
    public class BuyBackItem : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            BuyBackItemDto dto = JsonConvert.DeserializeObject<BuyBackItemDto>(await reader.ReadToEndAsync());

            object result = await BuybackRouteHelper.RunOnGameLoop(Player, player =>
            {
                GameMerchant merchant = BTUIBuybackWindow.GetMerchant(player);
                if (merchant == null)
                    return BuybackRouteHelper.NotOpen();

                if (!merchant.TryBuyback(player, dto?.buybackId, out string error))
                    return new { success = false, error, data = BTUIBuybackWindow.BuildData(player, merchant) };

                return new { success = true, data = BTUIBuybackWindow.BuildData(player, merchant) };
            });

            await c.Response.WriteAsJsonAsync(result);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/merchant/buyback/close", "The player closed the Buyback window")]
    public class CloseBuyback : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || Player == null)
                return;

            await BuybackRouteHelper.RunOnGameLoop(Player, player =>
            {
                BTUIBuybackWindow.Close(player, closeWindow: false);
                return null;
            });

            await c.Response.WriteAsJsonAsync(new { success = true });
            taskCompletionSource.SetResult();
        }
    }

    internal class BuyBackItemDto
    {
        public string buybackId { get; set; }
    }
}
