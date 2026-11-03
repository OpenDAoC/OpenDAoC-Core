using BlackthornLauncher;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using JWT.Builder;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace DOL.GS.API.Routes
{
    /// <summary>
    /// Handles the /login API route
    /// </summary>
    [APIRoute(APIMethod.POST, "/login", "Authenticates a user and returns a JWT token")]
    public class LoginRouteHandler : IAPIRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const int MinimumVersion = 8002;
        private const int LauncherOtpTtlSeconds = 3 * 60 * 60;
        private static readonly object[] _tokenLockStripes = Enumerable.Range(0, 64).Select(_ => new object()).ToArray();

        private static object GetTokenLock(string accountName)
        {
            uint hash = (uint)(accountName ?? string.Empty).GetHashCode(StringComparison.OrdinalIgnoreCase);
            return _tokenLockStripes[hash % (uint)_tokenLockStripes.Length];
        }

        /// <summary>
        /// Handles the login request
        /// </summary>
        public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            try
            {
                if (await TryWriteLauncherErrorAsync(c))
                {
                    return;
                }

                using var reader = new StreamReader(c.Request.Body);
                var body = await reader.ReadToEndAsync();
                dynamic request = JsonConvert.DeserializeObject<ExpandoObject>(body);
                string username = null;
                string password = null;
                string accessToken = null;
                int number;
                string version = "";

                bool creatingCharacter = false;
                try
                {
                    version = request.version;
                   // creatingCharacter = request.creatingCharacter;
                }
                catch (Exception e)
                {
                    log.Warn($"LoginRouteHandler: failed to read version/creatingCharacter from request body: {e.Message}. Body was: {body}");
                }
                Random rand = new Random();
                try
                {
                    accessToken = request.accessToken;
                }
                catch { }
                if (await TryHandleAccessTokenLoginAsync(c, accessToken, version, rand))
                {
                    return;
                }

                // Normal username/password login
                username = NormalizeAccountName(request.username);
                password = request.password;

                if (string.IsNullOrEmpty(version))
                {
                    version = "0.0.0";
                }

                int numberVersion = Launcher.ParseVersion(version);
                if (numberVersion < MinimumVersion)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"You need the latest launcher, download it at https://blackthorn-daoc.com/launcher"
                    });
                    return;
                }

                if (!TryValidateCredentials(username, password, out string validationError))
                {
                    log.Info($"API Login Attempt - validation failed for {username}: {validationError}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = validationError
                    });
                    return;
                }
                DbAccount playerAccount = GameServer.Database.FindObjectByKey<DbAccount>(username);

                Launcher.UpdateAccountVersion(username, numberVersion);
                log.Info($"[LauncherVersion] Password path: stored version '{version}' -> {numberVersion} for {username}");

                number = rand.Next(1000, 9999);

                BTCache.Set($"{username.ToLower()}_otp", () => number.ToString(), LauncherOtpTtlSeconds);

                if (playerAccount == null)
                {
                    log.Info($"API Login Attempt - Account not found {username}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "This account does not exist. Please register first."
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

                DbCoreCharacter charCreationCharacter = null;
                if (creatingCharacter)
                {
                    charCreationCharacter = new DbCoreCharacter()
                    {
                        Name = $"{System.Guid.NewGuid().ToString().Replace("-", "").Substring(0, 10)}",
                        AccountName = playerAccount.Name,
                        Realm = 1,
                        Race = (int)eRace.Briton,
                        CreationModel = 32,
                        CurrentModel = 32,
                        MaxSpeed = 0,
                        Dirty = true,
                        Level = 1,
                        AccountSlot = 100,
                        Gender = (int)eGender.Male,
                        CreationDate = DateTime.UtcNow,
                        Region = 1,
                        Xpos = 566021,
                        Ypos = 512041,
                        Zpos = 2337,
                    };
                    charCreationCharacter.AccountSlot = 0 + charCreationCharacter.Realm * 100;
                    GameServer.Database.AddObject(charCreationCharacter);
                }


                string existingAccessToken = GetOrCreateAccessToken(playerAccount, version, "during login");

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    token = existingAccessToken,
                    accessToken = existingAccessToken,
                    accountHome = AccountFriendService.GetAccountHome(playerAccount.Name),
                    createdCharacter = charCreationCharacter?.Name,
                    createdCharacterRealm = charCreationCharacter?.Realm,
                    otp = number,
                    privLevel = playerAccount.PrivLevel,
                    bypassStaffLogin = FeatureFlagService.IsEnabledForAccount(FeatureFlagKey.BypassStaffLogin, playerAccount),
                    ip = ServerProperties.Properties.GAME_IP
                });
            }
            catch (Exception ex)
            {
                log.Error("Error processing login request", ex);
                c.Response.StatusCode = 500;
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    message = "An error occurred while processing your request"
                });
            }
        }

        internal static bool TryValidateCredentials(string username, string password, out string error)
        {
            error = null;

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                error = "Enter a username & password";
                return false;
            }

            if (!IsValidAccountName(username))
            {
                error = "Account names can only contain letters and numbers.";
                return false;
            }

            if (password.Length > 20)
            {
                error = "Your password is too long for the game to handle!";
                return false;
            }

            List<char> invalidCharacters = new List<char>()
            {
                '@', '~', '%'
            };

            char invalidPasswordChar = password.ToCharArray().Where(a => invalidCharacters.Contains(a)).FirstOrDefault();
            if (invalidPasswordChar != default(char))
            {
                error = $"Your password contains an invalid character '{invalidPasswordChar}'";
                return false;
            }

            return true;
        }

        internal static bool IsValidAccountName(string username)
        {
            return !string.IsNullOrWhiteSpace(username) && username.All(char.IsLetterOrDigit);
        }

        internal static async Task<(bool Success, string Error)> CheckAccountCreationLimitsAsync(string username, string ipAddress)
        {
            TimeSpan timeSpan;
            int totalAccount = 0;
            var accountsFromSameIp = await DOLDB<DbAccount>.SelectObjectsAsync(DB.Column("LastLoginIP").IsEqualTo(ipAddress));

            foreach (DbAccount ac in accountsFromSameIp)
            {
                timeSpan = DateTime.Now - ac.CreationDate;

                if (timeSpan.TotalMinutes < Properties.TIME_BETWEEN_ACCOUNT_CREATION_SAMEIP)
                {
                    if (log.IsWarnEnabled)
                        log.Warn($"Account creation: too many from same IP within set minutes - {username}");

                    return (false, "You are making accounts too fast. Please contact support if you believe this is an error.");
                }

                totalAccount++;
            }

            if (totalAccount >= Properties.TOTAL_ACCOUNTS_ALLOWED_SAMEIP)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"Account creation: too many accounts created from same ip - {username}:{ipAddress}");

                return (false, $"You have made over {Properties.TOTAL_ACCOUNTS_ALLOWED_SAMEIP} accounts from this IP address. Please contact support if you believe this is an error.");
            }

            return (true, null);
        }

        internal static DbAccount CreateAccount(string username, string password, string ipAddress, string lastClientVersion)
        {
            DbAccount playerAccount = new DbAccount();
            playerAccount.Name = username;
            playerAccount.Password = LoginRequestHandler.CryptPassword(password);
            playerAccount.Realm = 0;
            playerAccount.CreationDate = DateTime.Now;
            playerAccount.LastLogin = DateTime.Now;
            playerAccount.LastLoginIP = ipAddress;
            playerAccount.LastClientVersion = lastClientVersion;
            playerAccount.Language = Properties.SERV_LANGUAGE;
            playerAccount.PrivLevel = 1;

            return playerAccount;
        }

        internal static string NormalizeAccountName(string username)
        {
            return string.IsNullOrWhiteSpace(username) ? null : username.Trim().ToLowerInvariant();
        }

        internal static async Task<bool> TryWriteLauncherErrorAsync(HttpContext context)
        {
            if (string.IsNullOrEmpty(ServerProperties.Properties.LAUNCHER_ERROR))
            {
                return false;
            }

            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                error = ServerProperties.Properties.LAUNCHER_ERROR
            });
            return true;
        }

        internal static string GetIpAddress(HttpContext context)
        {
            string ipAddress = null;

            // Only trust website-supplied client IP headers when the request
            // carries the server-only API key. Direct clients must use their
            // actual TCP peer address and cannot spoof LastLoginIP.
            if (HasValidApiKey(context))
            {
                ipAddress = GetFirstValidIp(context.Request.Headers["X-Blackthorn-Client-IP"].ToString())
                    ?? GetFirstValidIp(context.Request.Headers["X-Forwarded-For"].ToString())
                    ?? GetFirstValidIp(context.Request.Headers["X-Real-IP"].ToString());
            }

            ipAddress ??= context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            if (string.Equals(Environment.GetEnvironmentVariable("BLACKTHORN_DEBUG_CLIENT_IP"), "true", StringComparison.OrdinalIgnoreCase))
            {
                log.Info($"[client-ip] gameserver request: resolved='{ipAddress}', remote='{context.Connection.RemoteIpAddress}', x-blackthorn-client-ip='{context.Request.Headers["X-Blackthorn-Client-IP"].FirstOrDefault()}', x-forwarded-for='{context.Request.Headers["X-Forwarded-For"].FirstOrDefault()}', x-real-ip='{context.Request.Headers["X-Real-IP"].FirstOrDefault()}'");
            }

            return ipAddress;
        }

        private static bool HasValidApiKey(HttpContext context)
        {
            return context.Request.Headers.TryGetValue("BTAPI_KEY", out var btApiKey)
                && !string.IsNullOrEmpty(btApiKey)
                && string.Equals(btApiKey.ToString(), Properties.BTAPI_KEY, StringComparison.Ordinal);
        }

        private static string GetFirstValidIp(string headerValue)
        {
            if (string.IsNullOrWhiteSpace(headerValue))
            {
                return null;
            }

            foreach (string value in headerValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (IPAddress.TryParse(value, out IPAddress address))
                {
                    return address.ToString();
                }
            }

            return null;
        }

        private static async Task<bool> TryHandleAccessTokenLoginAsync(HttpContext context, string accessToken, string version, Random rand)
        {
            if (string.IsNullOrEmpty(accessToken))
            {
                return false;
            }

            if (!BlackthornJwtHelper.TryDecode(accessToken, out BlackthornJwtClaims accessClaims, out string accessTokenError))
            {
                log.Info($"API Login Attempt - Access token validation failed: {accessTokenError}");
                await WriteInvalidAccessTokenAsync(context);
                return true;
            }

            string username = accessClaims.AccountName;
            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(username);
            if (account == null || account.AccessToken != accessToken)
            {
                log.Info($"API Login Attempt - Invalid access token for {username}");
                await WriteInvalidAccessTokenAsync(context);
                return true;
            }

            // Access tokens are intentionally long-lived, but privilege changes
            // must not leave an old elevated claim active. Rotate the token before
            // returning it so queue and other privilege-sensitive routes see the
            // account's current privilege level.
            if (accessClaims.PrivLevel != (int)account.PrivLevel)
            {
                accessToken = RotateAccessToken(account, version, "privilege claim changed");
                log.Info($"API AccessToken refreshed for {username} because the privilege claim changed");
            }

            int number = rand.Next(1000, 9999);
            BTCache.Set($"{username.ToLower()}_otp", () => number.ToString(), LauncherOtpTtlSeconds);
            Launcher.UpdateAccountVersion(username, Launcher.ParseVersion(version));
            BlackthornWebSocket.CacheAccountToken(username, accessToken);
            log.Info($"[LauncherVersion] AccessToken path: stored version '{version}' -> {Launcher.ParseVersion(version)} for {username}");

            log.Info($"API Login Attempt - Access token login successful for {username}");
            await context.Response.WriteAsJsonAsync(new
            {
                success = true,
                token = accessToken,
                accessToken = accessToken,
                username = username,
                accountHome = AccountFriendService.GetAccountHome(username),
                otp = number,
                bypassStaffLogin = FeatureFlagService.IsEnabledForAccount(FeatureFlagKey.BypassStaffLogin, account),
                ip = ServerProperties.Properties.GAME_IP
            });
            return true;
        }

        private static async Task WriteInvalidAccessTokenAsync(HttpContext context)
        {
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                error = "Invalid access token"
            });
        }

        private static string CreateAccessToken(string username, string version, uint? privLevel)
        {
            var builder = JwtBuilder.Create()
                .WithAlgorithm(ApiHost.algorithm)
                .AddClaim("exp", DateTimeOffset.UtcNow.AddYears(10).ToUnixTimeSeconds())
                .AddClaim("iat", DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                .AddClaim("jti", Guid.NewGuid().ToString("N"))
                .AddClaim("account", username)
                .AddClaim("version", version);

            if (privLevel.HasValue)
            {
                builder.AddClaim("privLevel", privLevel.Value);
            }

            return builder.Encode();
        }

        private static string RotateAccessToken(DbAccount account, string version, string cleanupReason)
        {
            lock (GetTokenLock(account.Name))
            {
                string oldAccessToken = account.AccessToken;
                string newAccessToken = CreateAccessToken(account.Name, version, account.PrivLevel);

                account.AccessToken = newAccessToken;
                GameServer.Database.SaveObject(account);
                BlackthornWebSocket.CacheAccountToken(account.Name, newAccessToken);
                SyncConnectedClientAccessToken(account.Name, newAccessToken);

                if (!string.IsNullOrEmpty(oldAccessToken) && oldAccessToken != newAccessToken)
                {
                    log.Debug($"Cleaning up old token for {account.Name} {cleanupReason}");
                    CleanupSupersededToken(oldAccessToken, cleanupReason);
                }

                return newAccessToken;
            }
        }

        internal static string GetOrCreateAccessToken(DbAccount account, string version, string cleanupReason)
        {
            lock (GetTokenLock(account.Name))
            {
                string existingAccessToken = account.AccessToken;
                if (IsCurrentAccountAccessToken(account, existingAccessToken))
                {
                    SyncConnectedClientAccessToken(account.Name, existingAccessToken);
                    BlackthornWebSocket.CacheAccountToken(account.Name, existingAccessToken);
                    return existingAccessToken;
                }

                string newAccessToken = CreateAccessToken(account.Name, version, account.PrivLevel);

                account.AccessToken = newAccessToken;
                GameServer.Database.SaveObject(account);
                BlackthornWebSocket.CacheAccountToken(account.Name, newAccessToken);
                SyncConnectedClientAccessToken(account.Name, newAccessToken);

                if (!string.IsNullOrEmpty(existingAccessToken) && existingAccessToken != newAccessToken)
                {
                    log.Debug($"Cleaning up invalid old token for {account.Name} {cleanupReason}");
                    CleanupSupersededToken(existingAccessToken, cleanupReason);
                }

                return newAccessToken;
            }
        }

        private static bool IsCurrentAccountAccessToken(DbAccount account, string accessToken)
        {
            if (account == null || string.IsNullOrWhiteSpace(account.Name) || string.IsNullOrWhiteSpace(accessToken))
            {
                return false;
            }

            if (!BlackthornJwtHelper.TryDecode(accessToken, out BlackthornJwtClaims claims, out _))
            {
                return false;
            }

            return string.Equals(claims.AccountName, account.Name.Trim(), StringComparison.OrdinalIgnoreCase) &&
                claims.PrivLevel == (int)account.PrivLevel;
        }

        private static void SyncConnectedClientAccessToken(string accountName, string accessToken)
        {
            GameClient client = ClientService.Instance.GetClientFromAccountName(accountName);
            if (client?.Account != null)
            {
                client.Account.AccessToken = accessToken;
            }
        }

        private static void CleanupSupersededToken(string oldToken, string cleanupReason)
        {
            BlackthornWebSocket.TokenXPlayer.TryRemove(oldToken, out _);
            int aborted = DOL.GS.API.Realtime.LauncherHubConnectionStore.AbortConnectionsForToken(oldToken);

            log.Info($"Removed superseded launcher token mapping ({cleanupReason}), aborted {aborted} launcher connection(s)");
        }
    }

    [APIRoute(APIMethod.POST, "/account/create", "Creates a new account")]
    public class CreateAccountRouteHandler : IAPIRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            try
            {
                if (await LoginRouteHandler.TryWriteLauncherErrorAsync(c))
                {
                    return;
                }

                string ipAddress = LoginRouteHandler.GetIpAddress(c);

                using var reader = new StreamReader(c.Request.Body);
                var body = await reader.ReadToEndAsync();
                dynamic request = JsonConvert.DeserializeObject<ExpandoObject>(body);

                string username = LoginRouteHandler.NormalizeAccountName(request.username);
                string password = request.password;
                string version = "";
                string hwid = null;

                try
                {
                    version = request.version;
                }
                catch (Exception e)
                {
                    log.Warn($"CreateAccountRouteHandler: failed to read version from request body: {e.Message}. Body was: {body}");
                }

                try
                {
                    hwid = request.hwid;
                }
                catch
                {
                }

                if (string.IsNullOrEmpty(version))
                {
                    version = "0.0.0";
                }

                if (!LoginRouteHandler.TryValidateCredentials(username, password, out string validationError))
                {
                    log.Info($"API Account Create Attempt - validation failed for {username}: {validationError}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = validationError
                    });
                    return;
                }

                DbAccount existingAccount = GameServer.Database.FindObjectByKey<DbAccount>(username, false);
                if (existingAccount != null)
                {
                    log.Info($"API Account Create Attempt - account already exists {username}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "That username is already taken."
                    });
                    return;
                }

                // Accounts are always getting created via the homepage
                /*var limitCheck = await LoginRouteHandler.CheckAccountCreationLimitsAsync(username, ipAddress);
                if (!limitCheck.Success)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = limitCheck.Error
                    });
                    return;
                }*/

                DbAccount playerAccount = LoginRouteHandler.CreateAccount(username, password, ipAddress, "1");

                if (log.IsInfoEnabled)
                    log.Info("New account created via API: " + username);

                if (!GameServer.Database.AddObject(playerAccount))
                {
                    log.Warn($"API Account Create Attempt - AddObject failed for {username}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Unable to create account right now. Please try again."
                    });
                    return;
                }

                // Optional recruit-a-friend code from an invite link. A bad code never blocks signup.
                string recruitError = null;
                string recruitCode = null;
                try
                {
                    recruitCode = request.@ref;
                }
                catch
                {
                }

                if (!string.IsNullOrWhiteSpace(recruitCode))
                {
                    recruitError = RecruitAFriendService.Accept(playerAccount.Name, recruitCode, ipAddress);
                }

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    newAccount = true,
                    recruitLinked = !string.IsNullOrWhiteSpace(recruitCode) && recruitError == null,
                    recruitError
                });
            }
            catch (Exception ex)
            {
                log.Error("Error processing create account request", ex);
                c.Response.StatusCode = 500;
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    message = "An error occurred while processing your request"
                });
            }
        }
    }
}
