 
using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
using DOL.GS.API;
using log4net;
using DOL.Network;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Caching.Memory;
using Blackthorn.GS;

namespace DOL.GS.Commands
{
    [Cmd(
        "&genquests",
        ePrivLevel.Admin,
        "genquests.",
        "genquests"
        )]
    public class GenQuestsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);


        private static IMemoryCache _cache = null;
        static T cache<T>(string key, Func<T> func)
        {
            var doo = _cache.Get<T>(key);
            if (doo != null) return doo;
            var res = func();
            _cache.Set(key, res);
            return res;
        }
        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Account.Name != "gesh") return;

            client.Player.Say($"Generating");

            if (_cache == null)
            {
                _cache = new MemoryCache(new MemoryCacheOptions());
            }

           /* var doo = cache<DbMob>("ooo", () => GameServer.Database.SelectObject<DbMob>(DB.Column("Name").IsEqualTo("clicking beetle")));

            client.Player.Say($"Mob {doo.Name}");*/
          

            GameNPC joshi = client.Player.CurrentRegion.Objects.Where(A => A is GameNPC).Select(a => a as GameNPC).Where(a => a.Name == "joshi").FirstOrDefault();

            if (joshi == null)
            {
                client.Player.Say($"Joshi not found :(");
            } else
            {
                client.Player.Say($"Joshi foundd");
            }
            QuestGenTimer.TryGenerate();


        }
    }

}