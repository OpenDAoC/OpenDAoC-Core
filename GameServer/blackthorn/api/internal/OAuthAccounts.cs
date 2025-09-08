using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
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
    [APIRoute(APIMethod.POST, "/internal/oauth-accounts", "internal oauth-accounts", runOnGameLoop: false)]
    public class OAuthAccountsRouteHandler : InGameRouteHandler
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
            string discordId = request.discordId;

            if (string.IsNullOrEmpty(discordId))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Enter a Discord ID",
                });
                return;
            }

            try
            {
                var accountsFromSettings = GameServer.Database.SelectObjects<DBAccountSettings>(DB.Column("DiscordID").IsEqualTo(discordId));

                // Create a list to store account information
                var accountList = new List<object>();

                // Process accounts from DBAccountSettings table that aren't already included
                foreach (var settings in accountsFromSettings)
                {
                    // Check if this account is already in our list from DbAccount
                    bool alreadyIncluded = accountList.Any(acc => ((dynamic)acc).accountName == settings.AccountName);
                    
                    if (!alreadyIncluded)
                    {
                        // Try to get the main account record
                        var account = GameServer.Database.FindObjectByKey<DbAccount>(settings.AccountName);
                        
                        if (account != null)
                        {
                            accountList.Add(new
                            {
                                accountName = account.Name,
                                discordId = settings.DiscordID,
                                discordUsername = settings.DiscordUsername,
                                lastLogin = account.LastLogin,
                            });
                        } 
                    }
                }

                log.Info($"Found {accountList.Count} accounts for Discord ID: {discordId}");

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    accounts = accountList,
                    count = accountList.Count
                });
            }
            catch (Exception ex)
            {
                log.Error($"Error retrieving accounts for Discord ID {discordId}: {ex.Message}");
                
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Failed to retrieve accounts"
                });
            }
        }
    }
}

