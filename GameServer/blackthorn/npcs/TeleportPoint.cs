using System;
using System.Collections;
using System.Collections.Specialized;
using DOL.Database;
using DOL.GS.Movement;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using DOL.Language;
using System.Linq;
using System.Collections.Generic;
namespace DOL.GS
{ 
    public class TeleportPoint : GameNPC
    {
        public override bool Interact(GamePlayer player)
        {
            if (player.Client.Account.PrivLevel >= (int)ePrivLevel.GM)
            {
                SayTo(player, $"This teleport point is only visibile to you!");
            }
            return base.Interact(player);
        }
        public override IList GetExamineMessages(GamePlayer player)
        {
            List<string> list = new List<string>();

            if (player.Client.Account.PrivLevel >= (int)ePrivLevel.GM)
            {
                list.Add($"This is only visible to you!");
            }
            return list;
        }
        public override bool IsVisibleTo(GameObject checkObject)
        {
            if (checkObject is GamePlayer p)
            {
                if (p.Client.Account.PrivLevel >= (int)ePrivLevel.GM) return true;
            }
            return false;
        }
    }
}