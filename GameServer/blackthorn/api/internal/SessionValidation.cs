using DOL.Database;
using DOL.GS.API;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>
    /// Validates an already-issued launcher token without invoking the public
    /// password-login flow. This endpoint is for trusted homepage services;
    /// public clients must continue to use /login.
    /// </summary>
    [APIRoute(APIMethod.POST, "/internal/session/validate", "Validates an existing homepage session")]
    public sealed class SessionValidationRouteHandler : IAPIRouteHandler
    {
        public async Task HandleRequest(HttpContext context, TaskCompletionSource taskCompletionSource)
        {
            if (!HasValidApiKey(context))
            {
                await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized");
                return;
            }

            SessionValidationRequest request;
            try
            {
                using var reader = new StreamReader(context.Request.Body);
                request = JsonConvert.DeserializeObject<SessionValidationRequest>(await reader.ReadToEndAsync());
            }
            catch (Exception)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "Invalid request body");
                return;
            }

            string token = request?.AccessToken?.Trim();
            if (string.IsNullOrEmpty(token) ||
                !BlackthornJwtHelper.TryDecode(token, out BlackthornJwtClaims claims, out _))
            {
                await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "Invalid access token");
                return;
            }

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(claims.AccountName);
            if (account == null ||
                !TokensEqual(account.AccessToken, token) ||
                claims.PrivLevel != (int)account.PrivLevel)
            {
                await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "Invalid access token");
                return;
            }

            object accountHome = null;
            try
            {
                accountHome = AccountFriendService.GetAccountHome(account.Name);
            }
            catch (Exception)
            {
                // Session validity is independent from presentation enrichment.
                // A temporary account-home projection failure must not turn a
                // valid login into a false authentication failure.
            }

            DBAccountSettings accountSettings = null;
            try
            {
                accountSettings = GameServer.Database.SelectObject<DBAccountSettings>(
                    DB.Column("AccountName").IsEqualTo(account.Name));
            }
            catch (Exception)
            {
                // Optional account metadata must not make token validation fail.
            }

            await context.Response.WriteAsJsonAsync(new
            {
                success = true,
                account = account.Name,
                username = account.Name,
                accessToken = token,
                privLevel = account.PrivLevel,
                bypassStaffLogin = FeatureFlagService.IsEnabledForAccount(FeatureFlagKey.BypassStaffLogin, account),
                discordId = accountSettings?.DiscordID,
                discordUsername = accountSettings?.DiscordUsername,
                accountHome
            });
        }

        private static bool HasValidApiKey(HttpContext context)
        {
            return context.Request.Headers.TryGetValue("BTAPI_KEY", out var apiKey) &&
                !string.IsNullOrEmpty(apiKey) &&
                string.Equals(apiKey.ToString(), ServerProperties.Properties.BTAPI_KEY, StringComparison.Ordinal);
        }

        private static bool TokensEqual(string expected, string actual)
        {
            if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(actual))
            {
                return false;
            }

            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected),
                Encoding.UTF8.GetBytes(actual));
        }

        private static async Task WriteErrorAsync(HttpContext context, int statusCode, string error)
        {
            context.Response.StatusCode = statusCode;
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                error
            });
        }

        private sealed class SessionValidationRequest
        {
            [JsonProperty("accessToken")]
            public string AccessToken { get; set; }
        }
    }
}
