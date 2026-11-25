using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Dynamic;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/internal/reset-password", "internal reset-password")]
    public class ResetPasswordRouteHandler : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (c.Request.Headers["BTAPI_KEY"] != ServerProperties.Properties.BTAPI_KEY)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false
                });
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            // As well as a bound model
            dynamic request = JsonConvert.DeserializeObject<ExpandoObject>(body);
            string username = request.username;
            string password = request.password;

            if (string.IsNullOrEmpty(username))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Enter a username",
                });
                return;
            }

            if (string.IsNullOrEmpty(password))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Enter a password",
                });
                return;
            }

            if (password.Length < 4)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Your password must be at least 4 characters long!",
                });
                return;
            }

            if (password.Length > 20)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Your password is too long for the game to handle!",
                });
                return;
            }

            DbAccount playerAccount = GameServer.Database.FindObjectByKey<DbAccount>(username);
            if (playerAccount == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Account not found"
                });
                return;
            }

            try
            {
                if (!AccountRecoveryService.TrySaveResetPassword(playerAccount, password))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Failed to reset password"
                    });
                    return;
                }

                log.Info($"Password reset successful for account: {username}");

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    message = "Password reset successfully"
                });
            }
            catch (Exception ex)
            {
                log.Error($"Error resetting password for account {username}: {ex.Message}");
                
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Failed to reset password"
                });
            }
        }
    }
}
