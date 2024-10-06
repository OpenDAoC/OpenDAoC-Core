 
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
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

    
        
        public void OnCommand(GameClient client, string[] args)
        {
            if (client.Account.Name != "gesh") return;

            client.Player.Say($"Generating");

            

            GameNPC joshi = client.Player.CurrentRegion.Objects.Where(A => A is GameNPC).Select(a => a as GameNPC).Where(a => a.Name == "joshi").FirstOrDefault();

            if (joshi == null)
            {
                client.Player.Say($"Joshi not found :(");
            } else
            {
                client.Player.Say($"Joshi foundd");
            }
            DynamicQuestGenService.TryGenerate();


        }
    }

}