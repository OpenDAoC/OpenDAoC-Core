using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.Logging;
using Microsoft.AspNetCore.Http;
using System;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>
    /// "Play Now" on the browser client: makes a throwaway account with a generated name and password and picks a free
    /// character name, so the page can log straight in and create its first character. Same per-IP limits as a
    /// login-created account.
    /// </summary>
    [APIRoute(APIMethod.POST, "/account/quick-play", "Creates a generated account for the browser client's Play Now")]
    public class QuickPlayAccount : IAPIRouteHandler
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private const string AccountChars = "abcdefghijkmnpqrstuvwxyz23456789";
        private const string PasswordChars = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        private static readonly string[] NameStarts = { "Bor", "Dur", "Grim", "Thor", "Ulf", "Bjor", "Hald", "Sven", "Rag", "Ein", "Gunn", "Brok", "Orm", "Ketil", "Frod" };
        private static readonly string[] NameEnds = { "in", "ar", "ri", "dor", "ulf", "grim", "nar", "ek", "vald", "mund", "bur", "li", "rik", "stein" };

        public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (await LoginRouteHandler.TryWriteLauncherErrorAsync(c))
                return;

            string ipAddress = LoginRouteHandler.GetIpAddress(c);
            string account = null;

            for (int i = 0; i < 10 && account == null; i++)
            {
                string candidate = "play" + Random(AccountChars, 10);
                if (GameServer.Database.FindObjectByKey<DbAccount>(candidate, false) == null)
                    account = candidate;
            }

            if (account == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Unable to create an account right now. Please try again." });
                return;
            }

            var limitCheck = await LoginRouteHandler.CheckAccountCreationLimitsAsync(account, ipAddress);
            if (!limitCheck.Success)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = limitCheck.Error });
                return;
            }

            string password = Random(PasswordChars, 16);
            DbAccount playerAccount = LoginRouteHandler.CreateAccount(account, password, ipAddress, "1");

            if (!GameServer.Database.AddObject(playerAccount))
            {
                log.Warn($"Quick play - AddObject failed for {account}");
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Unable to create an account right now. Please try again." });
                return;
            }

            if (log.IsInfoEnabled)
                log.Info($"Quick play account created: {account} ({ipAddress})");

            await c.Response.WriteAsJsonAsync(new { success = true, account, password, characterName = FreeCharacterName() });
        }

        // a Norse-sounding name nobody has; the client falls back to its own name check if this one is taken meanwhile
        private static string FreeCharacterName()
        {
            for (int i = 0; i < 40; i++)
            {
                string name = NameStarts[RandomNumberGenerator.GetInt32(NameStarts.Length)] + NameEnds[RandomNumberGenerator.GetInt32(NameEnds.Length)];
                if (i >= 10)
                    name += Random("abcdefghijklmnopqrstuvwxyz", 2);

                if (GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column("Name").IsEqualTo(name)) == null)
                    return name;
            }

            return "Dwarf" + Random("abcdefghijklmnopqrstuvwxyz", 6);
        }

        private static string Random(string chars, int length)
        {
            char[] result = new char[length];
            for (int i = 0; i < length; i++)
                result[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
            return new string(result);
        }
    }
}
