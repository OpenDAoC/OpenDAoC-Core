using BlackthornLauncher;
using DOL.Database;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.ServerProperties;
using JWT.Builder;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS.API.Routes
{
    /// <summary>
    /// Handles the /login API route
    /// </summary>
    [APIRoute(APIMethod.POST, "/login", "Authenticates a user and returns a JWT token", runOnGameLoop: false)]
    public class LoginRouteHandler : IAPIRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Handles the login request
        /// </summary>
        public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            try
            {
                
                if (!string.IsNullOrEmpty(ServerProperties.Properties.LAUNCHER_ERROR))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = ServerProperties.Properties.LAUNCHER_ERROR
                    });
                    return;
                }
                string ipAddress = c.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',').FirstOrDefault()?.Trim()
                    ?? c.Request.Headers["X-Real-IP"].FirstOrDefault()
                    ?? c.Connection.RemoteIpAddress?.ToString()
                    ?? "unknown";

                using var reader = new StreamReader(c.Request.Body);
                var body = await reader.ReadToEndAsync();
                // As well as a bound model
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
                    creatingCharacter = request.creatingCharacter;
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
                
                // If accessToken is provided, validate it
                if (!string.IsNullOrEmpty(accessToken))
                {
                    try
                    {
                        var json = JwtBuilder.Create()
                            .WithAlgorithm(ApiHost.algorithm)
                            .MustVerifySignature()
                            .Decode<IDictionary<string, object>>(accessToken);
                        
                        username = json["account"].ToString().ToLower();
                        
                        // Find account by username
                        DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(username);
                        if (account != null && account.AccessToken == accessToken)
                        {
                            // Valid access token - proceed with login
                            var newToken = JwtBuilder.Create()
                                .WithAlgorithm(ApiHost.algorithm)
                                .AddClaim("exp", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds())
                                .AddClaim("account", username)
                                .AddClaim("version", version)
                                .Encode();
                            
                            BlackthornWebSocket.AccountTokens.AddOrUpdate(username.ToLower(), newToken, (key, oldValue) =>
                            {
                                if (!string.IsNullOrEmpty(oldValue) && oldValue != newToken)
                                {
                                    log.Debug($"Cleaning up old token for {username} during access token login");
                                    BlackthornWebSocket.TokenXAccount.TryRemove(oldValue, out _);
                                    BlackthornWebSocket.TokenXPlayer.TryRemove(oldValue, out _);
                                    if (BTWebSocketServer.AllOpenSockets.TryRemove(oldValue, out var oldSocket))
                                    {
                                        try
                                        {
                                            if (oldSocket != null && oldSocket.State == System.Net.WebSockets.WebSocketState.Open)
                                            {
                                                oldSocket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure,
                                                    "New login supersedes this connection",
                                                    System.Threading.CancellationToken.None).Wait(1000);
                                            }
                                            oldSocket?.Dispose();
                                        }
                                        catch (Exception ex)
                                        {
                                            log.Error($"Error disposing old WebSocket during access token login: {ex.Message}");
                                        }
                                    }
                                }
                                return newToken;
                            });
                            BlackthornWebSocket.TokenXAccount.AddOrUpdate(newToken, username, (key, oldValue) => username);
                             
                            number = rand.Next(1000, 9999);
                            BTCache.Set($"{username.ToLower()}_otp", () => number.ToString(), 180);
                            Launcher.UpdateAccountVersion(username, Launcher.ParseVersion(version));
                            log.Info($"[LauncherVersion] AccessToken path: stored version '{version}' -> {Launcher.ParseVersion(version)} for {username}");

                            log.Info($"API Login Attempt - Access token login successful for {username}");
                            await c.Response.WriteAsJsonAsync(new
                            {
                                success = true,
                                token = newToken,
                                accessToken = accessToken,
                                username = username,
                                accountHome = AccountFriendService.GetAccountHome(username),
                                otp = number
                            });
                            return;
                        }
                        else
                        {
                            log.Info($"API Login Attempt - Invalid access token for {username}");
                            await c.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = "Invalid access token"
                            });
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Info($"API Login Attempt - Access token validation failed: {ex.Message}");
                        await c.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "Invalid access token"
                        });
                        return;
                    }
                }
                
                // Normal username/password login
                username = request.username;
                username = username.ToLower();
                password = request.password;
                 
                const int MINIMUM_VERSION = 8002; // equivalent to version 0.8.2
                if (string.IsNullOrEmpty(version))
                {
                    version = "0.0.0";
                }

                int numberVersion = Launcher.ParseVersion(version);
                if (numberVersion < MINIMUM_VERSION)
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
                var token = JwtBuilder.Create()
                     .WithAlgorithm(ApiHost.algorithm)
                     .AddClaim("exp", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds())
                     .AddClaim("account", username)
                     .AddClaim("version", version)
                     .AddClaim("privLevel", playerAccount != null ? playerAccount.PrivLevel : 1)
                     .Encode();

                Launcher.UpdateAccountVersion(username, numberVersion);
                log.Info($"[LauncherVersion] Password path: stored version '{version}' -> {numberVersion} for {username}");

                BlackthornWebSocket.AccountTokens.AddOrUpdate(username.ToLower(), token, (key, oldValue) =>
                {
                    // Clean up the old token from other dictionaries when replacing with new token
                    if (!string.IsNullOrEmpty(oldValue) && oldValue != token)
                    {
                        log.Debug($"Cleaning up old token for {username} during login (old token being replaced)");

                        // Remove old token from reverse lookup dictionaries
                        BlackthornWebSocket.TokenXAccount.TryRemove(oldValue, out _);
                        BlackthornWebSocket.TokenXPlayer.TryRemove(oldValue, out _);

                        // Close and remove old WebSocket connection
                        if (BTWebSocketServer.AllOpenSockets.TryRemove(oldValue, out var oldSocket))
                        {
                            try
                            {
                                if (oldSocket != null && oldSocket.State == System.Net.WebSockets.WebSocketState.Open)
                                {
                                    oldSocket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure,
                                        "New login supersedes this connection",
                                        System.Threading.CancellationToken.None).Wait(1000);
                                }
                                oldSocket?.Dispose();
                            }
                            catch (Exception ex)
                            {
                                log.Error($"Error disposing old WebSocket during login: {ex.Message}");
                            }
                        }
                    }
                    return token;
                });
                BlackthornWebSocket.TokenXAccount.AddOrUpdate(token, username, (key, oldValue) => username);
                 
                number = rand.Next(1000, 9999);

                BTCache.Set($"{username.ToLower()}_otp", () => number.ToString(), 180);
                if (Properties.STAFF_LOGIN && (playerAccount == null || (playerAccount.PrivLevel == 1 && playerAccount.DiscordID != "BlackthornSimulator")))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"The server is currently closed for players! Beta will launch on the 19th of September."
                    });
                    return;
                }
                if (playerAccount != null)
                {
                    
                }
                if (playerAccount == null)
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
                            await c.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = $"You are making accounts too fast. Please contact support if you believe this is an error."
                            });
                        }

                        totalAccount++;
                    }

                    if (totalAccount >= Properties.TOTAL_ACCOUNTS_ALLOWED_SAMEIP)
                    {
                        if (log.IsWarnEnabled)
                            log.Warn($"Account creation: too many accounts created from same ip - {username}:{ipAddress}");

                        await c.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = $"You have made over {Properties.TOTAL_ACCOUNTS_ALLOWED_SAMEIP} accounts from this IP address. Please contact support if you believe this is an error."
                        });

                        return;
                    }
                    /*
                    if (Properties.TIME_BETWEEN_ACCOUNT_CREATION > 0)
                    {
                        timeSpan = DateTime.Now - _lastAccountCreateTime;

                        if (timeSpan.TotalMinutes < Properties.TIME_BETWEEN_ACCOUNT_CREATION)
                        {
                            if (log.IsWarnEnabled)
                                log.Warn($"Account creation: time between account creation too small - {username}:{ipAddress}");

                            await c.Response.WriteAsJsonAsync(new
                            {
                                success = false
                            });
                            return;
                        }
                    }

                    _lastAccountCreateTime = DateTime.Now;*/

                    playerAccount = new DbAccount();
                    playerAccount.Name = username;
                    playerAccount.Password = LoginRequestHandler.CryptPassword(password);
                    playerAccount.Realm = 0;
                    playerAccount.CreationDate = DateTime.Now;
                    playerAccount.LastLogin = DateTime.Now;
                    playerAccount.LastLoginIP = ipAddress;
                    playerAccount.LastClientVersion = 1.ToString();
                    playerAccount.Language = Properties.SERV_LANGUAGE;
                    playerAccount.PrivLevel = 1;

                    if (log.IsInfoEnabled)
                        log.Info("New account created: " + username);

                    GameServer.Database.AddObject(playerAccount);


                    log.Info($"API Login Attempt - New account {username}");
                    
                    // Create access token for new account
                    var newAccessToken = JwtBuilder.Create()
                        .WithAlgorithm(ApiHost.algorithm)
                        .AddClaim("exp", DateTimeOffset.UtcNow.AddYears(10).ToUnixTimeSeconds())
                        .AddClaim("account", username)
                        .Encode();
                    
                    playerAccount.AccessToken = newAccessToken;
                    GameServer.Database.SaveObject(playerAccount);
                    
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = true,
                        newAcccount = true,
                        token,
                        accessToken = newAccessToken,
                        accountHome = AccountFriendService.GetAccountHome(playerAccount.Name),
                        otp = number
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


                // Create or update access token for existing account
                var existingAccessToken = JwtBuilder.Create()
                    .WithAlgorithm(ApiHost.algorithm)
                    .AddClaim("exp", DateTimeOffset.UtcNow.AddYears(10).ToUnixTimeSeconds())
                    .AddClaim("account", username)
                    .Encode();
                
                playerAccount.AccessToken = existingAccessToken;
                GameServer.Database.SaveObject(playerAccount);

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    token,
                    accessToken = existingAccessToken,
                    accountHome = AccountFriendService.GetAccountHome(playerAccount.Name),
                    createdCharacter = charCreationCharacter?.Name,
                    createdCharacterRealm = charCreationCharacter?.Realm,
                    otp = number,
                    privLevel = playerAccount.PrivLevel,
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
    }
}
