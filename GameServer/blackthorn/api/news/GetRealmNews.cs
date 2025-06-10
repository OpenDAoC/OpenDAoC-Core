using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/news/realm/{realm}", "Get news by realm", runOnGameLoop: true)]
    public class GetRealmNews : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly News _news;
        
        public GetRealmNews()
        {
            _news = new News();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string realm = c.Request.RouteValues["realm"]?.ToString();
            var realmNews = _news.GetRealmNews(realm);
            await c.Response.WriteAsJsonAsync(realmNews);
        }
    }
}
