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
        public int? AccountPrivLevel
        {
            get;
            private set;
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

            if (!BlackthornWebSocket.TryGetCurrentTokenClaims(btToken, out BlackthornJwtClaims claims))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    isValid = false,
                    error = "invalid auth"
                });
                return null;
            }

            AccountName = claims.AccountName;
            AccountPrivLevel = claims.PrivLevel;
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            bool valid = true;

            if (player == null && RequiresPlayerInGame)
            { 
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

                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    isValid = valid,
                    allCharactersInfo = characters,
                    error = "no player found" // DO NOT CHANGE THIS - USED BY LAUNCHER TO KNOW TO RE-FETCH. IsValid is true and only represents that the token is correct.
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
