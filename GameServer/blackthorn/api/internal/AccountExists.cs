using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/internal/account-exists", "Check whether an account exists")]
    public class AccountExistsRouteHandler : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (c.Request.Headers["BTAPI_KEY"] != ServerProperties.Properties.BTAPI_KEY)
            {
                await c.Response.WriteAsJsonAsync(new { success = false });
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            AccountExistsRequest request = JsonConvert.DeserializeObject<AccountExistsRequest>(await reader.ReadToEndAsync());
            string username = LoginRouteHandler.NormalizeAccountName(request?.Username);

            if (username == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Enter a username"
                });
                return;
            }

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(username, false);
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                exists = account != null
            });
        }

        private sealed class AccountExistsRequest
        {
            [JsonProperty("username")]
            public string Username { get; set; }
        }
    }
}
