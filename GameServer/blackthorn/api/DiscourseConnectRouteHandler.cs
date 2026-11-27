using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.ServerProperties;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/discourse/connect", "DiscourseConnect login provider")]
    [APIRoute(APIMethod.POST, "/discourse/connect", "DiscourseConnect login provider")]
    public class DiscourseConnectRouteHandler : IAPIRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            try
            {
                if (!TryGetConfiguredSecret(out string secret))
                {
                    await WritePlainError(c, StatusCodes.Status503ServiceUnavailable, "Forum login is not configured.");
                    return;
                }

                string sso = c.Request.Query["sso"].FirstOrDefault();
                string sig = c.Request.Query["sig"].FirstOrDefault();

                if (string.Equals(c.Request.Method, "POST", StringComparison.OrdinalIgnoreCase)
                    && c.Request.HasFormContentType)
                {
                    IFormCollection form = await c.Request.ReadFormAsync();
                    sso = FirstNonEmpty(form["sso"].FirstOrDefault(), sso);
                    sig = FirstNonEmpty(form["sig"].FirstOrDefault(), sig);
                }

                if (!TryValidateDiscourseRequest(sso, sig, secret, out Dictionary<string, string> requestPayload, out string validationError))
                {
                    log.Warn($"Invalid DiscourseConnect request: {validationError}");
                    await WritePlainError(c, StatusCodes.Status400BadRequest, "Invalid forum login request.");
                    return;
                }

                DbAccount account = await ResolveAccountAsync(c);
                if (account == null && string.Equals(c.Request.Method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    account = await ResolvePostedCredentialsAsync(c);
                    if (account == null)
                    {
                        await WriteLoginForm(c, sso, sig, "Wrong username or password.");
                        return;
                    }
                }

                if (account == null)
                {
                    await WriteLoginForm(c, sso, sig, null);
                    return;
                }

                if (AccountRecoveryService.RequiresVerifiedEmail(account))
                {
                    await WriteLoginForm(c, sso, sig, "Set and verify your Blackthorn game account email before logging into the forum.", true);
                    return;
                }

                string displayName = account.DisplayName?.Trim();
                if (string.IsNullOrWhiteSpace(displayName))
                {
                    await WriteLoginForm(c, sso, sig, "Set your Blackthorn display name before logging into the forum.", true);
                    return;
                }

                string nonce = requestPayload.TryGetValue("nonce", out string payloadNonce) ? payloadNonce : string.Empty;
                if (string.IsNullOrWhiteSpace(nonce))
                {
                    await WritePlainError(c, StatusCodes.Status400BadRequest, "Invalid forum login request.");
                    return;
                }

                string returnUrl = requestPayload.TryGetValue("return_sso_url", out string payloadReturnUrl)
                    ? payloadReturnUrl
                    : BuildForumUrl("/session/sso_login");

                if (!IsAllowedDiscourseReturnUrl(returnUrl))
                {
                    log.Warn($"Rejected DiscourseConnect return_sso_url: {returnUrl}");
                    await WritePlainError(c, StatusCodes.Status400BadRequest, "Invalid forum return URL.");
                    return;
                }

                Dictionary<string, string> responseValues = new Dictionary<string, string>
                {
                    ["nonce"] = nonce,
                    ["external_id"] = account.Name.Trim().ToLowerInvariant(),
                    ["email"] = account.Mail.Trim(),
                    ["username"] = BuildDiscourseUsername(displayName),
                    ["name"] = displayName,
                    ["blackthorn_staff"] = account.PrivLevel > 5 ? "true" : "false",
                    ["require_activation"] = "false"
                };

                // The forum group follows the same realm oath membership as the in-game channel. The Discourse
                // group names are the forum's own configuration, so they keep their
                // existing spelling even though the server side concept is now realm standing.
                if (RealmStandingBonusMgr.TryGetBonusRealm(account.Name, EStandingBonus.StandingChannel, out eRealm standingRealm, out _)
                    && TryGetStandingGroup(standingRealm, out string standingGroup))
                {
                    responseValues["add_groups"] = $"loyalist,{standingGroup}";
                }

                string responsePayload = BuildQueryString(responseValues);

                string responseSso = Convert.ToBase64String(Encoding.UTF8.GetBytes(responsePayload));
                string responseSig = ComputeHmacHex(responseSso, secret);
                string redirectUrl = AppendQuery(returnUrl, new Dictionary<string, string>
                {
                    ["sso"] = responseSso,
                    ["sig"] = responseSig
                });

                c.Response.Redirect(redirectUrl);
            }
            catch (Exception ex)
            {
                log.Error("Error processing DiscourseConnect request", ex);
                if (!c.Response.HasStarted)
                {
                    await WritePlainError(c, StatusCodes.Status500InternalServerError, "Forum login failed.");
                }
            }
        }

        private static bool TryGetConfiguredSecret(out string secret)
        {
            secret = Properties.DISCOURSE_CONNECT_SECRET?.Trim();
            return !string.IsNullOrWhiteSpace(secret);
        }

        private static bool TryGetStandingGroup(eRealm realm, out string group)
        {
            group = realm switch
            {
                eRealm.Albion => "loyalist-alb",
                eRealm.Midgard => "loyalist-mid",
                eRealm.Hibernia => "loyalist-hib",
                _ => null
            };

            return group != null;
        }

        private static async Task<DbAccount> ResolveAccountAsync(HttpContext c)
        {
            string token = FirstNonEmpty(
                c.Request.Headers["BT"].FirstOrDefault(),
                c.Request.Query["bt"].FirstOrDefault(),
                c.Request.Query["access_token"].FirstOrDefault());

            if (string.IsNullOrWhiteSpace(token) || !BlackthornWebSocket.TryGetCurrentTokenClaims(token, out BlackthornJwtClaims claims))
            {
                return null;
            }

            return await Task.FromResult(GameServer.Database.FindObjectByKey<DbAccount>(claims.AccountName));
        }

        private static async Task<DbAccount> ResolvePostedCredentialsAsync(HttpContext c)
        {
            if (!c.Request.HasFormContentType)
            {
                return null;
            }

            IFormCollection form = await c.Request.ReadFormAsync();
            string username = LoginRouteHandler.NormalizeAccountName(form["username"].FirstOrDefault());
            string password = form["password"].FirstOrDefault();

            if (!LoginRouteHandler.TryValidateCredentials(username, password, out _))
            {
                return null;
            }

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(username);
            if (account == null || !string.Equals(LoginRequestHandler.CryptPassword(password), account.Password, StringComparison.Ordinal))
            {
                return null;
            }

            return account;
        }

        private static bool TryValidateDiscourseRequest(
            string sso,
            string sig,
            string secret,
            out Dictionary<string, string> payload,
            out string error)
        {
            payload = null;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(sso) || string.IsNullOrWhiteSpace(sig))
            {
                error = "Missing sso or sig.";
                return false;
            }

            string expectedSig = ComputeHmacHex(sso, secret);
            if (!FixedTimeEqualsHex(expectedSig, sig))
            {
                error = "Signature mismatch.";
                return false;
            }

            try
            {
                string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(sso));
                payload = ParseQueryString(decoded);
            }
            catch (Exception ex)
            {
                error = $"Unable to decode sso payload: {ex.Message}";
                return false;
            }

            return true;
        }

        private static string ComputeHmacHex(string value, string secret)
        {
            using HMACSHA256 hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            byte[] hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(value));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static bool FixedTimeEqualsHex(string expectedHex, string actualHex)
        {
            if (string.IsNullOrWhiteSpace(expectedHex) || string.IsNullOrWhiteSpace(actualHex))
            {
                return false;
            }

            try
            {
                byte[] expected = Convert.FromHexString(expectedHex);
                byte[] actual = Convert.FromHexString(actualHex);
                return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
            }
            catch
            {
                return false;
            }
        }

        private static Dictionary<string, string> ParseQueryString(string query)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] pieces = part.Split('=', 2);
                string key = Uri.UnescapeDataString(pieces[0].Replace("+", " "));
                string value = pieces.Length > 1 ? Uri.UnescapeDataString(pieces[1].Replace("+", " ")) : string.Empty;
                values[key] = value;
            }

            return values;
        }

        private static string BuildQueryString(Dictionary<string, string> values)
        {
            return string.Join("&", values.Select(pair =>
                $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value ?? string.Empty)}"));
        }

        private static string AppendQuery(string url, Dictionary<string, string> values)
        {
            char separator = url.Contains('?') ? '&' : '?';
            return $"{url}{separator}{BuildQueryString(values)}";
        }

        private static bool IsAllowedDiscourseReturnUrl(string returnUrl)
        {
            if (!TryCreateSafeHttpReturnUri(returnUrl, out Uri returnUri))
            {
                return false;
            }

            // Preserve DiscourseConnect's existing same-origin callback behavior.
            if (TryCreateSafeHttpReturnUri(Properties.DISCOURSE_FORUM_URL, out Uri forumUri)
                && string.Equals(returnUri.Scheme, forumUri.Scheme, StringComparison.OrdinalIgnoreCase)
                && string.Equals(returnUri.Host, forumUri.Host, StringComparison.OrdinalIgnoreCase)
                && returnUri.Port == forumUri.Port)
            {
                return true;
            }

            // Other forum software must use an explicitly configured, exact callback URL.
            return (Properties.FORUM_SSO_RETURN_URLS ?? string.Empty)
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(configuredUrl => TryCreateSafeHttpReturnUri(configuredUrl, out Uri allowedUri)
                    && string.Equals(returnUri.Scheme, allowedUri.Scheme, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(returnUri.Host, allowedUri.Host, StringComparison.OrdinalIgnoreCase)
                    && returnUri.Port == allowedUri.Port
                    && string.Equals(returnUri.GetComponents(UriComponents.PathAndQuery, UriFormat.UriEscaped),
                        allowedUri.GetComponents(UriComponents.PathAndQuery, UriFormat.UriEscaped),
                        StringComparison.Ordinal));
        }

        private static bool TryCreateSafeHttpReturnUri(string value, out Uri uri)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
                || !string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Fragment))
            {
                uri = null;
                return false;
            }

            return true;
        }

        private static string BuildForumUrl(string path)
        {
            string baseUrl = string.IsNullOrWhiteSpace(Properties.DISCOURSE_FORUM_URL)
                ? "https://forum.blackthorn-daoc.com"
                : Properties.DISCOURSE_FORUM_URL.TrimEnd('/');
            return $"{baseUrl}{path}";
        }

        private static string BuildDiscourseUsername(string displayName)
        {
            string username = new string(displayName.Trim().Select(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_').ToArray());
            username = username.Trim('_', '-');
            return string.IsNullOrWhiteSpace(username) ? displayName.Trim() : username;
        }

        private static string FirstNonEmpty(params string[] values)
        {
            return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        }

        private static async Task WriteLoginForm(HttpContext c, string sso, string sig, string error, bool showAccountLink = false)
        {
            c.Response.StatusCode = StatusCodes.Status200OK;
            c.Response.ContentType = "text/html; charset=utf-8";
            string escapedError = BuildLoginFormError(error, showAccountLink);

            await c.Response.WriteAsync($@"<!doctype html>
<html lang=""en"">
<head>
  <meta charset=""utf-8"">
  <meta name=""viewport"" content=""width=device-width, initial-scale=1"">
  <title>Blackthorn Forum Login</title>
  <style>
    body {{ margin: 0; min-height: 100vh; display: grid; place-items: center; background: #111827; color: #f9fafb; font-family: system-ui, -apple-system, BlinkMacSystemFont, ""Segoe UI"", sans-serif; }}
    main {{ width: min(420px, calc(100vw - 32px)); }}
    h1 {{ font-size: 1.6rem; margin: 0 0 .5rem; }}
    .intro {{ margin: 0 0 1rem; color: #d1d5db; line-height: 1.45; }}
    label {{ display: block; margin: .8rem 0 .3rem; color: #d1d5db; }}
    input {{ width: 100%; box-sizing: border-box; padding: .75rem; border: 1px solid #374151; border-radius: 6px; background: #030712; color: #f9fafb; font: inherit; }}
    button {{ margin-top: 1rem; width: 100%; padding: .8rem; border: 0; border-radius: 6px; background: #b45309; color: white; font: inherit; font-weight: 700; cursor: pointer; }}
    .error {{ padding: .7rem; border: 1px solid #dc2626; border-radius: 6px; background: #450a0a; color: #fecaca; line-height: 1.45; }}
    .error a {{ color: #fed7aa; font-weight: 700; }}
  </style>
</head>
<body>
  <main>
    <h1>Blackthorn Forum Login</h1>
    <p class=""intro"">Use your Blackthorn game account name and password. These are the same credentials you use to log in to the game, not separate forum credentials.</p>
    {escapedError}
    <form method=""post"">
      <input type=""hidden"" name=""sso"" value=""{System.Net.WebUtility.HtmlEncode(sso)}"">
      <input type=""hidden"" name=""sig"" value=""{System.Net.WebUtility.HtmlEncode(sig)}"">
      <label for=""username"">Game account name</label>
      <input id=""username"" name=""username"" autocomplete=""username"" required autofocus>
      <label for=""password"">Game account password</label>
      <input id=""password"" name=""password"" type=""password"" autocomplete=""current-password"" required>
      <button type=""submit"">Log in to forum</button>
    </form>
  </main>
</body>
</html>");
        }

        private static string BuildLoginFormError(string error, bool showAccountLink)
        {
            if (string.IsNullOrWhiteSpace(error))
            {
                return string.Empty;
            }

            string escapedError = System.Net.WebUtility.HtmlEncode(error);
            if (!showAccountLink)
            {
                return $"<p class=\"error\">{escapedError}</p>";
            }

            return $@"<p class=""error"">{escapedError} <a href=""https://blackthorn-daoc.com/account"">Open your Blackthorn account page</a> to update your settings, then try again.</p>";
        }

        private static async Task WritePlainError(HttpContext c, int statusCode, string message)
        {
            c.Response.StatusCode = statusCode;
            c.Response.ContentType = "text/plain; charset=utf-8";
            await c.Response.WriteAsync(message);
        }
    }
}
