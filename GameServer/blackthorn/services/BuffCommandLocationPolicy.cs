using DOL.GS.Keeps;

namespace DOL.GS
{
    /// <summary>Shared location restrictions for /buff and spec swapping.</summary>
    internal static class BuffCommandLocationPolicy
    {
        internal static bool IsAllowed(GamePlayer player, IKeepManager keepManager = null)
        {
            if ((ePrivLevel)player.Client.Account.PrivLevel > ePrivLevel.Player)
                return true;

            if (player.CurrentZone == null)
                return false;

            // Old Frontiers: portal keeps, border keeps and the named outposts.
            if (player.CurrentZone.IsOF)
            {
                if (IsNearPortalKeep(player, keepManager))
                    return true;

                foreach (IArea area in player.CurrentRegion.GetAreasOfSpot(player))
                {
                    if (area is not AbstractArea abstractArea)
                        continue;

                    switch (abstractArea.Description)
                    {
                        case "Castle Sauvage":
                        case "Snowdonia Fortress":
                        case "Svasud Faste":
                        case "Vindsaul Faste":
                        case "Druim Ligen":
                        case "Druim Cain":
                        case "Hibernia's Hadrian's Wall Outpost":
                        case "Hibernia's Odin's Gate Outpost":
                        case "Albion's Odin's Gate Outpost":
                        case "Albion's Emain Macha Outpost":
                        case "Midgard's Emain Macha Outpost":
                        case "Midgard's Hadrian's Wall Outpost":
                            return true;
                    }
                }

                return false;
            }

            // Darkness Falls: entrance areas only.
            if (player.CurrentRegion.ID == 249)
            {
                foreach (IArea area in player.CurrentRegion.GetAreasOfSpot(player))
                {
                    if (area is not AbstractArea abstractArea)
                        continue;

                    switch (abstractArea.Description)
                    {
                        case "Darkness Falls Albion Entrance":
                        case "Darkness Falls Midgard Entrance":
                        case "Darkness Falls Hibernia Entrance":
                            return true;
                    }
                }

                return false;
            }

            // Thidranki: portal keeps only.
            if (player.CurrentRegion.ID == OldThidranki.RegionId)
                return IsNearPortalKeep(player, keepManager);

            return true;
        }

        private static bool IsNearPortalKeep(GamePlayer player, IKeepManager keepManager)
        {
            foreach (IArea area in player.CurrentRegion.GetAreasOfSpot(player))
            {
                if (area is KeepArea keepArea && keepArea.Keep != null && keepArea.Keep.IsPortalKeep)
                    return true;
            }

            // Match /buff's existing radius, including immediately outside the keep.
            AbstractGameKeep keep = (keepManager ?? GameServer.KeepManager)
                .GetClosestKeepToSpot(player.CurrentRegionID, player, 2500);
            return keep != null && keep.IsPortalKeep;
        }
    }
}
