using System;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/wiki", "Search the public Blackthorn wiki and read pages")]
    public class WikiRoute : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
        {
            try
            {
                await base.HandleRequest(c, completion);
                if (c.Response.HasStarted || string.IsNullOrWhiteSpace(AccountName))
                    return;
                string id = c.Request.Query["page"].ToString();
                if (id.Length > 0)
                {
                    var page = WikiService.GetPage(id, AccountName);
                    if (page == null)
                    {
                        c.Response.StatusCode = 404;
                        await c.Response.WriteAsJsonAsync(new { error = "Page unavailable. Return to search and try again." });
                    }
                    else
                        await c.Response.WriteAsJsonAsync(page);
                }
                else
                    await c.Response.WriteAsJsonAsync(WikiService.Search(c.Request.Query["q"].ToString()));
            }
            finally
            {
                completion.TrySetResult();
            }
        }
    }
}
