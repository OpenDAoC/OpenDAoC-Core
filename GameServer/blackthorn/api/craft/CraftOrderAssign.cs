using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>
    /// DEPRECATED — no longer in use by the launcher, and disabled as of the multi-bid rollout.
    ///
    /// This let a crafter claim an open order outright, with no bid and no escrow, which would
    /// now strand any bids already placed on it. Orders are assigned solely by the buyer
    /// accepting a bid: /craft/order/requestPrice then /craft/order/acceptPrice.
    ///
    /// Kept as a stub so existing clients get a clear error instead of a 404. Remove once no
    /// client calls it.
    /// </summary>
    [APIRoute(APIMethod.POST, "/craft/order/assign", "DEPRECATED - orders are assigned by accepting a bid")]
    public class CraftOrderAssign : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await c.Response.WriteAsJsonAsync(new
            {
                success = false,
                error = "Claiming orders directly is no longer supported. Submit a bid and wait for the buyer to accept it.",
            });
        }
    }
}
