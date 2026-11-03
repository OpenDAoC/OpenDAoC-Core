using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.RateLimiting;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/admin/rate-limit-metrics", "View rate limiting metrics")]
    public class GetRateLimitMetrics : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly PasswordVerification _passwordVerification;
        
        public GetRateLimitMetrics()
        {
            _passwordVerification = new PasswordVerification();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string password = c.Request.Query["password"];
            if (!_passwordVerification.VerifyAPIPassword(password))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Unauthorized"
                });
                return;
            }
            
            var metrics = ApiRateLimitMeter.GetAllMetrics();
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                metrics = metrics.Values
            });
        }
    }
}
