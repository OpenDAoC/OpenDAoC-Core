using BlackthornLauncher;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.ServerProperties;
using JWT.Builder;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Dynamic;
using System.IO;
using System.Linq;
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
        private static readonly ConcurrentDictionary<string, object> AccountTokenLocks =
            new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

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

                string ipAddress = GetIpAddress(c);

                using var reader = new StreamReader(c.Request.Body);
                var body = await reader.ReadToEndAsync();
                dynamic request = JsonConvert.DeserializeObject<ExpandoObject>(body);
                string username = null;
                string password = null;
                string accessToken = null;
                string hwid = null;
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
                try
                {
                    hwid = request.hwid;
                }
                catch { }

                if (await TryHandleAccessTokenLoginAsync(c, accessToken, version, hwid, ipAddress, rand))
                {
                    return;
                }

                // Normal username/password login
                username = request.username;
                username = username.ToLower();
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
                DbAccount playerAccount = GameServer.Database.FindObjectByKey<DbAccount>(username);

                Launcher.UpdateAccountVersion(username, numberVersion);
                log.Info($"[LauncherVersion] Password path: stored version '{version}' -> {numberVersion} for {username}");

                number = rand.Next(1000, 9999);

                BTCache.Set($"{username.ToLower()}_otp", () => number.ToString(), LauncherOtpTtlSeconds);
                if (Properties.STAFF_LOGIN && (playerAccount == null || (playerAccount.PrivLevel == 1 && playerAccount.DiscordID != "BlackthornSimulator")))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"The server is currently closed for players! Beta will launch on the 19th of September."
                    });
                    return;
                }

                if (playerAccount == null)
                {
                    // Disabled: launcher login should no longer auto-create accounts.
                    // TimeSpan timeSpan;
                    // int totalAccount = 0;
                    // var accountsFromSameIp = await DOLDB<DbAccount>.SelectObjectsAsync(DB.Column("LastLoginIP").IsEqualTo(ipAddress));
                    //
                    // foreach (DbAccount ac in accountsFromSameIp)
                    // {
                    //     timeSpan = DateTime.Now - ac.CreationDate;
                    //
                    //     if (timeSpan.TotalMinutes < Properties.TIME_BETWEEN_ACCOUNT_CREATION_SAMEIP)
                    //     {
                    //         if (log.IsWarnEnabled)
                    //             log.Warn($"Account creation: too many from same IP within set minutes - {username}");
                    //         await c.Response.WriteAsJsonAsync(new
                    //         {
                    //             success = false,
                    //             error = $"You are making accounts too fast. Please contact support if you believe this is an error."
                    //         });
                    //     }
                    //
                    //     totalAccount++;
                    // }
                    //
                    // if (totalAccount >= Properties.TOTAL_ACCOUNTS_ALLOWED_SAMEIP)
                    // {
                    //     if (log.IsWarnEnabled)
                    //         log.Warn($"Account creation: too many accounts created from same ip - {username}:{ipAddress}");
                    //
                    //     await c.Response.WriteAsJsonAsync(new
                    //     {
                    //         success = false,
                    //         error = $"You have made over {Properties.TOTAL_ACCOUNTS_ALLOWED_SAMEIP} accounts from this IP address. Please contact support if you believe this is an error."
                    //     });
                    //
                    //     return;
                    // }
                    //
                    // if (Properties.TIME_BETWEEN_ACCOUNT_CREATION > 0)
                    // {
                    //     timeSpan = DateTime.Now - _lastAccountCreateTime;
                    //
                    //     if (timeSpan.TotalMinutes < Properties.TIME_BETWEEN_ACCOUNT_CREATION)
                    //     {
                    //         if (log.IsWarnEnabled)
                    //             log.Warn($"Account creation: time between account creation too small - {username}:{ipAddress}");
                    //
                    //         await c.Response.WriteAsJsonAsync(new
                    //         {
                    //             success = false
                    //         });
                    //         return;
                    //     }
                    // }
                    //
                    // _lastAccountCreateTime = DateTime.Now;
                    //
                    // playerAccount = new DbAccount();
                    // playerAccount.Name = username;
                    // playerAccount.Password = LoginRequestHandler.CryptPassword(password);
                    // playerAccount.Realm = 0;
                    // playerAccount.CreationDate = DateTime.Now;
                    // playerAccount.LastLogin = DateTime.Now;
                    // playerAccount.LastLoginIP = ipAddress;
                    // playerAccount.LastClientVersion = 1.ToString();
                    // playerAccount.Language = Properties.SERV_LANGUAGE;
                    // playerAccount.PrivLevel = 1;
                    //
                    // if (log.IsInfoEnabled)
                    //     log.Info("New account created: " + username);
                    //
                    // GameServer.Database.AddObject(playerAccount);
                    // RealmLoyaltyService.RecordDevice(playerAccount.Name, hwid, ipAddress, version);
                    //
                    // log.Info($"API Login Attempt - New account {username}");
                    //
                    // string newAccessToken = RotateAccessToken(playerAccount, version, "during account creation");
                    //
                    // await c.Response.WriteAsJsonAsync(new
                    // {
                    //     success = true,
                    //     newAcccount = true,
                    //     token = newAccessToken,
                    //     accessToken = newAccessToken,
                    //     accountHome = AccountFriendService.GetAccountHome(playerAccount.Name),
                    //     otp = number,
                    //     queue = LauncherQueueService.Instance.GetSnapshot(playerAccount.Name, newAccessToken)
                    // });
                    // return;

                    log.Info($"API Login Attempt - Account not found {username}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Wrong username or password."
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
                RealmLoyaltyService.RecordDevice(playerAccount.Name, hwid, ipAddress, version);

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
                    ip = ServerProperties.Properties.GAME_IP,
                    queue = LauncherQueueService.Instance.GetSnapshot(playerAccount.Name, existingAccessToken)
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
            return context.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',').FirstOrDefault()?.Trim()
                ?? context.Request.Headers["X-Real-IP"].FirstOrDefault()
                ?? context.Connection.RemoteIpAddress?.ToString()
                ?? "unknown";
        }

        private static async Task<bool> TryHandleAccessTokenLoginAsync(HttpContext context, string accessToken, string version, string hwid, string ipAddress, Random rand)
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

            int number = rand.Next(1000, 9999);
            BTCache.Set($"{username.ToLower()}_otp", () => number.ToString(), LauncherOtpTtlSeconds);
            Launcher.UpdateAccountVersion(username, Launcher.ParseVersion(version));
            RealmLoyaltyService.RecordDevice(username, hwid, ipAddress, version);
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
                queue = LauncherQueueService.Instance.GetSnapshot(username, accessToken)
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
            object tokenLock = AccountTokenLocks.GetOrAdd(account.Name ?? string.Empty, _ => new object());
            lock (tokenLock)
            {
                string oldAccessToken = account.AccessToken;
                string newAccessToken = CreateAccessToken(account.Name, version, account.PrivLevel);

                account.AccessToken = newAccessToken;
                GameServer.Database.SaveObject(account);
                SyncConnectedClientAccessToken(account.Name, newAccessToken);

                if (!string.IsNullOrEmpty(oldAccessToken) && oldAccessToken != newAccessToken)
                {
                    log.Debug($"Cleaning up old token for {account.Name} {cleanupReason}");
                    CleanupSupersededToken(oldAccessToken, cleanupReason);
                }

                return newAccessToken;
            }
        }

        private static string GetOrCreateAccessToken(DbAccount account, string version, string cleanupReason)
        {
            object tokenLock = AccountTokenLocks.GetOrAdd(account.Name ?? string.Empty, _ => new object());
            lock (tokenLock)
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

            return string.Equals(claims.AccountName, account.Name.Trim(), StringComparison.OrdinalIgnoreCase);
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

            log.Info($"Removed superseded launcher token mapping ({cleanupReason})");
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

                string username = request.username;
                username = username?.ToLower();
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

                int numberVersion = Launcher.ParseVersion(version);
                if (numberVersion < 8002)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "You need the latest launcher, download it at https://blackthorn-daoc.com/launcher"
                    });
                    return;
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

                DbAccount existingAccount = GameServer.Database.FindObjectByKey<DbAccount>(username);
                if (existingAccount != null)
                {
                    log.Info($"API Account Create Attempt - account already exists {username}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "That account name is already taken."
                    });
                    return;
                }

                if (Properties.STAFF_LOGIN)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "The server is currently closed for players! Beta will launch on the 19th of September."
                    });
                    return;
                }

                var limitCheck = await LoginRouteHandler.CheckAccountCreationLimitsAsync(username, ipAddress);
                if (!limitCheck.Success)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = limitCheck.Error
                    });
                    return;
                }

                DbAccount playerAccount = LoginRouteHandler.CreateAccount(username, password, ipAddress, "1");

                if (log.IsInfoEnabled)
                    log.Info("New account created via API: " + username);

                GameServer.Database.AddObject(playerAccount);
                RealmLoyaltyService.RecordDevice(playerAccount.Name, hwid, ipAddress, version);
                Launcher.UpdateAccountVersion(username, numberVersion);

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    newAccount = true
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
