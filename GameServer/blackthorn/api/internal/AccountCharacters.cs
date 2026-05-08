using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/internal/account-characters", "internal account characters")]
    public class AccountCharactersRouteHandler : InGameRouteHandler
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
            dynamic request = JsonConvert.DeserializeObject<ExpandoObject>(body);
            string username = request.username;

            if (string.IsNullOrWhiteSpace(username))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Enter a username"
                });
                return;
            }

            username = username.Trim().ToLowerInvariant();

            if (log.IsWarnEnabled)
                log.WarnFormat("[DBTRACE_CONTEXT] Internal account characters: FindObjectByKey<DbAccount>; DbAccount relations autoload DOLCharacters. account={0}", username);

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

            if (log.IsWarnEnabled)
                log.WarnFormat("[DBTRACE_CONTEXT] Internal account characters: SelectObjects<DbCoreCharacter> by AccountName for account character list. account={0}", username);

            List<object> characters = GameServer.Database
                .SelectObjects<DbCoreCharacter>(DB.Column("AccountName").IsEqualTo(username))
                .OrderByDescending(character => character.LastPlayed)
                .ThenBy(character => character.Name)
                .Select(character => new
                {
                    id = character.ObjectId,
                    name = character.Name,
                    level = character.Level,
                    realm = character.Realm,
                    classId = character.Class,
                    lastPlayed = character.LastPlayed
                })
                .Cast<object>()
                .ToList();

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                characters
            });
        }
    }
}
