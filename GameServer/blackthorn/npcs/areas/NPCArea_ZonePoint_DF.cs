using DOL;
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
    public class NPCArea_ZonePoint_DF : NPCArea_ZonePoint
    {
        public override string DisplayMessage => string.Empty;
        public override int RespawnInterval { get => 11; set => base.RespawnInterval = value; }
        public override void OnEnterArea(BTPlayer player)
        {
            DOL.GS.ServerProperties.Properties.ALLOW_ALL_REALMS_DF
            if (player.InCombat)
            {
                string alternative = player.Level >= 10 && player.Level <= 35 && GameServer.KeepManager.ThidrankiCK?.Realm == player.Realm ? "\nHowever, your realm owns Thidranki CK, a portal on top of the keep will zone you to Thidranki!";
                player.Out.SendMessage($"Your realm does not own enough keeps.{alternative}", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                return;
            }
            if (GameServer.KeepManager.ThidrankiCK?.Realm != player.Realm)
            {
                player.Out.SendMessage($"This portal is too magical for you...", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                return;
            }
            base.OnEnterArea(player);
        }
        public bool IsAllowedToJump(NPCArea_ZonePoint_DF targetPoint, GamePlayer player)
        {
            if (player.Client.Account.PrivLevel > 1)
            {
                return true;
            }
            if (GameServer.Instance.Configuration.ServerType != EGameServerType.GST_Normal)
                return true;
            if (DOL.GS.ServerProperties.Properties.ALLOW_ALL_REALMS_DF)
                return true;

            var realmOwner = BTCache.GetOrUpdate($"DF_OWNER_REALM", () =>
            {
                int albcount = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Albion);
                int midcount = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Midgard);
                int hibcount = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Hibernia);

                if (albcount > midcount && albcount > hibcount)
                {
                    return eRealm.Albion;
                }
                if (midcount > albcount && midcount > hibcount)
                {
                    return eRealm.Midgard;
                }
                if (hibcount > midcount && hibcount > albcount)
                {
                    return eRealm.Hibernia;
                }
                return eRealm.None;
            }, 60);
            return (player.Realm == realmOwner);
        }
    }
}