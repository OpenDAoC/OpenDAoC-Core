using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using JWT;
using JWT.Algorithms;
using JWT.Exceptions;
using JWT.Serializers;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>
    /// Request model for Discord linking
    /// </summary>
    public class LinkDiscordRequest
    {
        public string SessionToken { get; set; }
        public string DiscordId { get; set; }
        public string DiscordUsername { get; set; }
        public string DiscordDiscriminator { get; set; }
        public string DiscordAvatar { get; set; }
    }

    /// <summary>
    /// Handles Discord account linking for authenticated users
    /// </summary>
    [APIRoute(APIMethod.POST, "/internal/link-discord", "Link Discord account to user account", runOnGameLoop: false)]
    public class InternalLinkDiscordRouteHandler : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            try
            {
                // Validate API key
                if (c.Request.Headers["BTAPI_KEY"] != ServerProperties.Properties.BTAPI_KEY)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "Invalid API key"
                    });
                    c.Response.StatusCode = 401;
                    return;
                }

                // Read request body
                using var reader = new StreamReader(c.Request.Body);
                var body = await reader.ReadToEndAsync();
                
                if (string.IsNullOrEmpty(body))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "Invalid request data"
                    });
                    c.Response.StatusCode = 400;
                    return;
                }

                dynamic requestData = JsonConvert.DeserializeObject<ExpandoObject>(body);
                
                // Extract and validate request fields
                string sessionToken = requestData?.sessionToken;
                string discordId = requestData?.discordId;
                string discordUsername = requestData?.discordUsername;
                string discordDiscriminator = requestData?.discordDiscriminator;
                string discordAvatar = requestData?.discordAvatar;

                if (string.IsNullOrEmpty(sessionToken) || string.IsNullOrEmpty(discordId) || 
                    string.IsNullOrEmpty(discordUsername) || string.IsNullOrEmpty(discordDiscriminator))
                {
                    log.Info("Discord Link Attempt - missing required fields");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "Invalid request data"
                    });
                    c.Response.StatusCode = 400;
                    return;
                }

                // Validate Discord ID format (should be 17-19 digits)
                if (!System.Text.RegularExpressions.Regex.IsMatch(discordId, @"^\d{17,19}$"))
                {
                    log.Info($"Discord Link Attempt - invalid Discord ID format: {discordId}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "Invalid Discord ID format"
                    });
                    c.Response.StatusCode = 400;
                    return;
                }

                // Validate Discord username length
                if (discordUsername.Length > 32)
                {
                    log.Info($"Discord Link Attempt - Discord username too long: {discordUsername}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "Discord username too long"
                    });
                    c.Response.StatusCode = 400;
                    return;
                }

                // Validate Discord discriminator format
                if (!System.Text.RegularExpressions.Regex.IsMatch(discordDiscriminator, @"^\d{4}$"))
                {
                    log.Info($"Discord Link Attempt - invalid Discord discriminator: {discordDiscriminator}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "Invalid Discord discriminator format"
                    });
                    c.Response.StatusCode = 400;
                    return;
                }

                // Validate JWT token and get account name
                string accountName = ValidateTokenAndGetAccount(sessionToken);
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Info("Discord Link Attempt - invalid or expired session token");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "Invalid or expired session token"
                    });
                    c.Response.StatusCode = 401;
                    return;
                }

                // Get user account
                DbAccount userAccount = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
                if (userAccount == null)
                {
                    log.Info($"Discord Link Attempt - account not found: {accountName}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "User not found"
                    });
                    c.Response.StatusCode = 404;
                    return;
                }

                // Check if account already has Discord linked
                if (!string.IsNullOrEmpty(userAccount.DiscordID))
                {
                    log.Info($"Discord Link Attempt - account {accountName} already has Discord linked");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "Discord account is already linked to this user"
                    });
                    c.Response.StatusCode = 409;
                    return;
                }

                // Check if Discord ID is already linked to another account
                var existingAccount = GameServer.Database.SelectObjects<DbAccount>(DB.Column("DiscordID").IsEqualTo(discordId)).FirstOrDefault();
                if (existingAccount != null)
                {
                    log.Info($"Discord Link Attempt - Discord ID {discordId} already linked to account {existingAccount.Name}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "This Discord account is already linked to another user"
                    });
                    c.Response.StatusCode = 409;
                    return;
                }

                // Update account with Discord information
                userAccount.DiscordID = discordId;
                GameServer.Database.SaveObject(userAccount);

                // Also update or create account settings with additional Discord info
                var accountSettings = GameServer.Database.FindObjectByKey<DBAccountSettings>(accountName);
                if (accountSettings == null)
                {
                    accountSettings = new DBAccountSettings
                    {
                        AccountName = accountName,
                        CreatedAt = DateTime.Now
                    };
                }

                accountSettings.DiscordID = discordId;
                accountSettings.DiscordUsername = discordUsername;

                if (accountSettings.ObjectId == null)
                {
                    GameServer.Database.AddObject(accountSettings);
                }
                else
                {
                    GameServer.Database.SaveObject(accountSettings);
                }

                log.Info($"Discord account {discordId} ({discordUsername}#{discordDiscriminator}) successfully linked to account {accountName}");

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    message = "Discord account linked successfully"
                });
                c.Response.StatusCode = 200;
            }
            catch (Exception ex)
            {
                log.Error($"Error in Discord link request: {ex.Message}", ex);
                await c.Response.WriteAsJsonAsync(new
                {
                    error = "Internal server error"
                });
                c.Response.StatusCode = 500;
            }
        }

        /// <summary>
        /// Validates JWT token and extracts account name
        /// </summary>
        /// <param name="token">JWT token to validate</param>
        /// <returns>Account name if valid, null otherwise</returns>
        private string ValidateTokenAndGetAccount(string token)
        {
            try
            {
                IJsonSerializer serializer = new JsonNetSerializer();
                IDateTimeProvider provider = new UtcDateTimeProvider();
                IJwtValidator validator = new JwtValidator(serializer, provider);
                IBase64UrlEncoder urlEncoder = new JwtBase64UrlEncoder();
                IJwtDecoder decoder = new JwtDecoder(serializer, validator, urlEncoder, ApiHost.algorithm);

                var json = decoder.Decode(token);
                dynamic obj = JsonConvert.DeserializeObject<dynamic>(json);

                string account = obj?.account;
                return account?.ToLower();
            }
            catch (TokenNotYetValidException)
            {
                log.Debug("JWT Token is not valid yet");
                return null;
            }
            catch (TokenExpiredException)
            {
                log.Debug("JWT Token has expired");
                return null;
            }
            catch (SignatureVerificationException)
            {
                log.Debug("JWT Token has invalid signature");
                return null;
            }
            catch (Exception ex)
            {
                log.Error($"Error validating JWT token: {ex.Message}");
                return null;
            }
        }
    }
}
