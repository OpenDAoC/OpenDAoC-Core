using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/news/type/{type}", "Get news by type", runOnGameLoop: true)]
    public class GetTypeNews : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly News _news;
        
        public GetTypeNews()
        {
            _news = new News();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string type = c.Request.RouteValues["type"]?.ToString();
            var typeNews = _news.GetTypeNews(type);
            await c.Response.WriteAsJsonAsync(typeNews);
        }
    }
}
