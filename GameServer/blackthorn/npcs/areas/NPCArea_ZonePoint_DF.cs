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
            if (player.InCombat)
            {
                
               // player.Out.SendMessage($"Your realm does not own enough keeps.{alternative}", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                return;
            }
            eRealm realm;
            if (!IsAllowedToJump(this, player, out realm))
            {
                string alternative = "";
                if (player.Level >= 10 && player.Level <= 35)
                {
                    alternative = player.Level >= 10 && player.Level <= 35 && GameServer.KeepManager.ThidrankiCK?.Realm == player.Realm ? "\nHowever, your realm owns Thidranki CK, a portal on top of the keep will zone you to Thidranki!" : "";
                }
                player.Out.SendMessage($"This portal is too magical for a realm with such a lowly number of keeps owned.{alternative}", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                return;
            }
            base.OnEnterArea(player);
        }
        public static string RealmToName(eRealm realm)
        {
            switch (realm)
            {
                case eRealm.None: return "None";
                case eRealm.Albion: return "Albion";
                case eRealm.Midgard: return "Midgard";
                case eRealm.Hibernia: return "Hibernia";
                case eRealm.Door: return "Door";
                default: return string.Empty;
            }
        }
        public bool IsAllowedToJump(NPCArea_ZonePoint_DF targetPoint, GamePlayer player, out eRealm ownerRealm)
        {
            if (player.Client.Account.PrivLevel > 1)
            {
             //   return true;
            }
            ownerRealm = BTCache.GetOrUpdate($"DF_OWNER_REALM", () =>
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

            if (GameServer.Instance.Configuration.ServerType != EGameServerType.GST_Normal)
                return true;
            if (DOL.GS.ServerProperties.Properties.ALLOW_ALL_REALMS_DF)
                return true;

            
            return (player.Realm == ownerRealm);
        }
    }
}