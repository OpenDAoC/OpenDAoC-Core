using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler.Client.v168;
using JWT.Builder;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/internal/login", "internal log in", runOnGameLoop: false )]
    public class InternalLoginRouteHandler : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            Console.WriteLine($"HandleRequest 1");

            if (c.Request.Headers["BTAPI_KEY"] != ServerProperties.Properties.BTAPI_KEY)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false
                });
                return;

            }
            Console.WriteLine($"HandleRequest 2");

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            // As well as a bound model
            dynamic request = JsonConvert.DeserializeObject<ExpandoObject>(body);
            string username = request.username;
            username = username.ToLower();
            string password = request.password;
            string version = "";

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                log.Info($"API Login Attempt - invalid fields {username}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Enter a username & password",
                });
                return;

            }
            if (password.Length > 20)
            {
                log.Info($"API Login Attempt - password too long");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Your password is too long for the game to handle!",
                });
                return;
            }
            List<char> invalidCharacters = new List<char>()
            {
                '@', '~', '%'
            };
            char invalidPasswordChar = password.ToCharArray().Where(a => invalidCharacters.Contains(a)).FirstOrDefault();
            if (invalidPasswordChar != default(char))
            {
                log.Info($"API Login Attempt - invalid character {invalidPasswordChar}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Your password contains an invalid character '{invalidPasswordChar}'"
                });
                return;
            } 
            var token = JwtBuilder.Create()
                 .WithAlgorithm(ApiHost.algorithm)
                 .AddClaim("exp", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds())
                 .AddClaim("account", username)
                 .AddClaim("username", username)
                 .AddClaim("version", version)
                 .Encode();
            DbAccount playerAccount = GameServer.Database.FindObjectByKey<DbAccount>(username);
            if (playerAccount == null)
            {
                log.Info($"API Login Attempt - New account {username}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    newAcccount = true,
                    token
                });
                return;
            }
            else if (!LoginRequestHandler.CryptPassword(password).Equals(playerAccount.Password))
            {
                log.Info($"API Login Attempt - Invalid password {username}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Your password is incorrect",
                });
                return;
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                token
            });
        }
    }
}
