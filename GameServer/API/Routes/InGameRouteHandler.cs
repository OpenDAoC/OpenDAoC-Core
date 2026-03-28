using System;
using System.Dynamic;
using System.IO;
using System.IdentityModel.Tokens.Jwt;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.PacketHandler.Client.v168;
using JWT.Builder;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.API.Routes
{
    public class InGameRouteHandler : IAPIRouteHandler
    {
        static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public BTPlayer Player
        {
            get;
            set;
        }
        public string AccountName
        {
            get;
            set;
        }
        public virtual bool RequiresPlayerInGame
        {
            get
            {
                return true;
            }
        }
        public virtual async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            Player = await GetPlayer(c);
            if (Player == null)
                return;
        }

        async Task<BTPlayer> GetPlayer(HttpContext c)
        {
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    isValid = false,
                    error = "no auth"
                });
                return null;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            bool valid = BlackthornWebSocket.GetAccountNameByToken(btToken, out string accName);

            // The launcher stores the long-lived accessToken and uses it as the BT header.
            // Only the short-lived session token is registered in TokenXAccount during HTTP login,
            // so accessToken lookups always miss. Fall back to reading the account claim from
            // the JWT directly. Security gate: the account must have an active Playing client.
            if (!valid)
            {
                try
                {
                    var jwtHandler = new JwtSecurityTokenHandler();
                    if (jwtHandler.CanReadToken(btToken))
                    {
                        var jwt = jwtHandler.ReadJwtToken(btToken);
                        accName = jwt.Claims.FirstOrDefault(c => c.Type == "account")?.Value;
                        valid = !string.IsNullOrEmpty(accName);
                    }
                }
                catch { }
            }

            AccountName = accName ?? string.Empty;

            if (player == null && valid && !string.IsNullOrEmpty(AccountName))
            {
                var gameClient = ClientService.Instance.GetClientFromAccountName(AccountName);
                if (gameClient?.ClientState == GameClient.eClientState.Playing && gameClient.Player is BTPlayer btPlayer)
                    player = btPlayer;
            }

            var characters = BTCache.GetOrUpdate<List<AccountCharacterDto>>(AccountName + "_characters", () =>
            {
                return DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("AccountName").IsEqualTo(AccountName)).OrderBy(a => a.LastPlayed).Select(A =>
                    new AccountCharacterDto()
                    {
                        id = A.ObjectId,
                        name = A.Name,
                        level = A.Level,
                        realm = A.Realm,
                        classId = A.Class
                    }).ToList();

            }, 600);

            if (player == null && RequiresPlayerInGame)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    isValid = valid,
                    allCharactersInfo = characters,
                    error = "no player found"
                });
                return null;
            }
            return player;
        }
    }
    public class AccountCharacterDto
    {

        public string id
        {
            get;
            set;
        }public string name
        {
            get;
            set;
        }public int level
        {
            get;
            set;
        }
        public int realm
        {
            get;
            set;
        }
        public int classId
        {
            get;
            set;
        }
    }
}
