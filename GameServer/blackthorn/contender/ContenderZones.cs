using System.Linq;
using DOL.GS.Keeps;

namespace DOL.GS
{
    /// <summary>
    /// Hunting zone boundaries, portal safe zones and the out-of-bounds checks built on them.
    /// </summary>
    public static class ContenderZones
    {
        // Zone-based boundaries
        // Hibernia: Emain Macha (214) and Breifine (212)
        internal const ushort ZONE_EMAIN_MACHA = 214;
        internal const ushort ZONE_BREIFINE = 212;

        // Albion: Pennine Mountains (14) and Hadrian's Wall (15)
        internal const ushort ZONE_PENNINE = 14;
        internal const ushort ZONE_HADRIANS_WALL = 15;

        // Midgard: Jamtland Mountains (113) and Odin's Gate (115)
        internal const ushort ZONE_JAMTLAND = 113;
        internal const ushort ZONE_ODINS_GATE = 115;

        // Zone boundaries in game units (OffsetX/Y * 8192)
        // Hibernia zones:
        // Emain Macha: OffsetX=51, OffsetY=35, Width=8, Height=8
        internal const int EMAIN_MIN_X = 417792;  // 51 * 8192
        internal const int EMAIN_MAX_X = 483328;  // 59 * 8192
        internal const int EMAIN_MIN_Y = 286720;  // 35 * 8192
        internal const int EMAIN_MAX_Y = 352256;  // 43 * 8192

        // Breifine: OffsetX=47, OffsetY=43, Width=8, Height=8
        internal const int BREIFINE_MIN_X = 385146;  // Adjusted west boundary (moved ~634 units east)
        internal const int BREIFINE_MAX_X = 450048;  // 55 * 8192
        internal const int BREIFINE_MIN_Y = 352256;  // 43 * 8192
        internal const int BREIFINE_MAX_Y = 417792;  // 51 * 8192

        // Albion zones:
        // Pennine Mountains: OffsetX=69, OffsetY=43, Width=8, Height=8
        internal const int PENNINE_MIN_X = 565248;  // 69 * 8192
        internal const int PENNINE_MAX_X = 630784;  // 77 * 8192
        internal const int PENNINE_MIN_Y = 352256;  // 43 * 8192
        internal const int PENNINE_MAX_Y = 417792;  // 51 * 8192

        // Hadrian's Wall: OffsetX=73, OffsetY=35, Width=8, Height=8
        internal const int HADRIANS_MIN_X = 598016;  // 73 * 8192
        internal const int HADRIANS_MAX_X = 663552;  // 81 * 8192
        internal const int HADRIANS_MIN_Y = 286720;  // 35 * 8192
        internal const int HADRIANS_MAX_Y = 352256;  // 43 * 8192

        // Midgard zones:
        // Jamtland Mountains: OffsetX=80, OffsetY=74, Width=8, Height=8
        internal const int JAMTLAND_MIN_X = 655360;  // 80 * 8192
        internal const int JAMTLAND_MAX_X = 720896;  // 88 * 8192
        internal const int JAMTLAND_MIN_Y = 606208;  // 74 * 8192
        internal const int JAMTLAND_MAX_Y = 671744;  // 82 * 8192

        // Odin's Gate: OffsetX=72, OffsetY=70, Width=8, Height=8
        internal const int ODINS_MIN_X = 589824;  // 72 * 8192
        internal const int ODINS_MAX_X = 655360;  // 80 * 8192
        internal const int ODINS_MIN_Y = 573440;  // 70 * 8192
        internal const int ODINS_MAX_Y = 638976;  // 78 * 8192

        // Portal Zone-In Locations (where players port into enemy frontiers via necklace/medallion)
        // These are 3000-unit radius safe zones that don't trigger timeout until player leaves and re-enters
        private const int PORTAL_ZONE_RADIUS = 3000;

        // Albion players porting to enemy realms
        private static readonly Point3D PORTAL_ODIN_FROM_ALB = new Point3D(596364, 631509, 5971);  // Region 240
        private static readonly Point3D PORTAL_EMAIN_FROM_ALB = new Point3D(475835, 343661, 4080);  // Region 241

        // Midgard players porting to enemy realms
        private static readonly Point3D PORTAL_HADRIAN_FROM_MID = new Point3D(655200, 293217, 4879);  // Region 239
        private static readonly Point3D PORTAL_EMAIN_FROM_MID = new Point3D(474107, 295199, 3871);  // Region 241

        // Hibernia players porting to enemy realms
        private static readonly Point3D PORTAL_ODIN_FROM_HIB = new Point3D(596055, 581400, 6031);  // Region 240
        private static readonly Point3D PORTAL_HADRIAN_FROM_HIB = new Point3D(605743, 293676, 4839);  // Region 239

        /// <summary>
        /// Checks if a player is within the allowed hunting zones
        /// </summary>
        internal static bool IsPlayerInValidZone(GamePlayer player)
        {
            if (player.CurrentZone == null)
                return false;

            var zoneId = player.CurrentZone.ID;

            // Hibernia zones
            if (zoneId == ZONE_EMAIN_MACHA || zoneId == ZONE_BREIFINE)
                return true;

            // Albion zones
            if (zoneId == ZONE_PENNINE || zoneId == ZONE_HADRIANS_WALL)
                return true;

            // Midgard zones
            if (zoneId == ZONE_JAMTLAND || zoneId == ZONE_ODINS_GATE)
                return true;

            return false;
        }

        /// <summary>
        /// Checks if player is within a portal zone-in area (3000 unit radius from portal locations).
        /// These are safe zones where players port in via necklace/medallion system.
        /// </summary>
        internal static bool IsInPortalZone(GamePlayer player)
        {
            if (player == null || player.CurrentRegionID == 0)
                return false;

            // Check realm-specific portal locations based on which frontier the player is in
            switch (player.CurrentRegionID)
            {
                case 239: // Albion frontier
                    // Midgard players port to Hadrian from Mid portal
                    if (player.Realm == eRealm.Midgard && player.GetDistanceTo(PORTAL_HADRIAN_FROM_MID) < PORTAL_ZONE_RADIUS)
                        return true;
                    // Hibernia players port to Hadrian from Hib portal
                    if (player.Realm == eRealm.Hibernia && player.GetDistanceTo(PORTAL_HADRIAN_FROM_HIB) < PORTAL_ZONE_RADIUS)
                        return true;
                    break;

                case 240: // Midgard frontier
                    // Albion players port to Odin from Alb portal
                    if (player.Realm == eRealm.Albion && player.GetDistanceTo(PORTAL_ODIN_FROM_ALB) < PORTAL_ZONE_RADIUS)
                        return true;
                    // Hibernia players port to Odin from Hib portal
                    if (player.Realm == eRealm.Hibernia && player.GetDistanceTo(PORTAL_ODIN_FROM_HIB) < PORTAL_ZONE_RADIUS)
                        return true;
                    break;

                case 241: // Hibernia frontier
                    // Albion players port to Emain from Alb portal
                    if (player.Realm == eRealm.Albion && player.GetDistanceTo(PORTAL_EMAIN_FROM_ALB) < PORTAL_ZONE_RADIUS)
                        return true;
                    // Midgard players port to Emain from Mid portal
                    if (player.Realm == eRealm.Midgard && player.GetDistanceTo(PORTAL_EMAIN_FROM_MID) < PORTAL_ZONE_RADIUS)
                        return true;
                    break;
            }

            return false;
        }

        internal static bool IsPlayerOutOfBounds(GamePlayer player)
        {
            if (player.CurrentZone == null || player.ObjectState != GameObject.eObjectState.Active)
                return false;

            // Darkness Falls is always out of bounds (Critical violation)
            if (player.CurrentZone.ID == 249)
                return true;

            // If no active Taskmaster, gracefully handle shutdown (don't mark as out of bounds)
            // This is handled separately in the Tick() method
            if (!TaskmasterService.IsTaskmasterActive || TaskmasterService.ActiveTaskmasterBt == null)
                return false;

            // Check if player is in valid hunting zones for their realm
            if (!IsPlayerInValidZone(player))
                return true;

            // Friendly keep protection is out of bounds even within valid hunting zones.
            if (IsNearFriendlyKeep(player))
                return true;

            // Check if player is near a friendly guard NPC (Severe violation - guard camping)
            if (IsNearFriendlyGuard(player))
                return true;

            // Check if player is in a portal zone (Severe violation - portal camping)
            // Note: This will be filtered out in Tick() for players who haven't left the portal zone yet
            if (IsInPortalZone(player))
                return true;

            return false;
        }

        internal static bool IsNearFriendlyGuard(GamePlayer player)
        {
            if (player.Realm == eRealm.None)
                return false;

            foreach (GameNPC npc in player.GetNPCsInRadius(1000))
            {
                if (npc.Realm == player.Realm && (npc is GameGuard || npc is GameSupplyCampGuard))
                    return true;
            }

            return false;
        }

        internal static bool IsNearFriendlyKeep(GamePlayer player)
        {
            if (player.Realm == eRealm.None)
                return false;

            foreach (AbstractGameKeep keep in GameServer.KeepManager.Keeps.Values)
            {
                if (keep.Region == player.CurrentRegionID && keep.Realm == player.Realm
                    && player.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) < 3000)
                    return true;
            }

            return false;
        }

        internal static string GetValidZoneNamesForRegion(ushort regionId)
        {
            return regionId switch
            {
                239 => "Pennine Mountains or Hadrian's Wall",  // Albion frontier
                240 => "Jamtland Mountains or Odin's Gate",    // Midgard frontier
                241 => "Emain Macha or Breifine",              // Hibernia frontier
                _ => "valid hunting zones"
            };
        }
    }
}
