using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.MapFog
{
    /// <summary>
    /// Carries what a character already uncovered over to the region fog, once (when they have no region
    /// rows yet): every region holding an exploration area they discovered starts revealed.
    /// </summary>
    public static class MapFogMigration
    {
        public static int RevealDiscoveredAreas(PlayerMapFog fog, IReadOnlySet<string> explored)
        {
            if (fog == null || explored == null || explored.Count == 0)
            {
                return 0;
            }

            int revealed = 0;
            foreach (ExplorationAreaControllerNPC area in ExplorationAreaControllerNPC.Areas.ToArray())
            {
                Zone zone = area?.CurrentZone;
                if (zone == null || zone.IsDungeon || !explored.Contains(area.InternalID))
                {
                    continue;
                }

                int regionId = MapRegions.RegionAt(zone.ID, area.X - zone.XOffset, area.Y - zone.YOffset, zone.Width, zone.Height);
                if (regionId != 0 && fog.Reveal(zone.ID, regionId))
                {
                    revealed++;
                }
            }

            return revealed;
        }
    }
}
