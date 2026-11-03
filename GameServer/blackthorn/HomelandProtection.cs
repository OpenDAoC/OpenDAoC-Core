using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class HomelandProtection
    {
        public static bool ShouldDenyEntry(eRealm playerRealm, ushort regionId, bool isRvRZone, uint privilegeLevel = (uint)ePrivLevel.Player)
        {
            if (privilegeLevel >= (uint)ePrivLevel.GM || isRvRZone || playerRealm is < eRealm.Albion or > eRealm.Hibernia)
                return false;

            eRealm homelandRealm = regionId switch
            {
                239 => eRealm.Albion,
                240 => eRealm.Midgard,
                241 => eRealm.Hibernia,
                _ => eRealm.None
            };

            return homelandRealm != eRealm.None && homelandRealm != playerRealm;
        }

        public static bool CheckAccess(GamePlayer player, Zone targetZone, bool moveToBind = true)
        {
            if (player == null)
                return false;

            if (targetZone == null)
                return true;

            uint privilegeLevel = player.Client?.Account?.PrivLevel ?? (uint)ePrivLevel.Player;
            if (!ShouldDenyEntry(player.Realm, targetZone.ZoneRegion.ID, targetZone.IsRvR, privilegeLevel))
                return true;

            player.Out?.SendMessage(
                "You cannot enter another realm's homeland.",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);

            if (moveToBind)
                player.MoveToBind();
            else
                player.Out?.SendPlayerJump(false);

            return false;
        }
    }
}
