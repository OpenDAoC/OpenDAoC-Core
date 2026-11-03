using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class NPCArea_ZonePoint_ThidCK : NPCArea_ZonePoint
    {
        public override string DisplayMessage => string.Empty;
        public override int RespawnInterval { get => 11; set => base.RespawnInterval = value; }
        public override void OnEnterArea(BTPlayer player)
        {
            if (player.InCombat)
            {

                player.Out.SendMessage($"This portal rejects your negative energy.", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                return;
            }
            if (GameServer.KeepManager.ThidrankiCK?.Realm != player.Realm)
            {
                player.Out.SendMessage($"This portal is too magical for you...", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                return;
            }
            base.OnEnterArea(player);
        }

    }
}