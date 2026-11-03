using System;
using System.Collections.Generic;
using DOL.GS.Scripts;

namespace DOL.GS
{
    /// <summary>The obtainable zone tomes shared by /tome and the Items Database.</summary>
    public static class ZoneTomeCatalog
    {
        public static List<Zone> GetZones(eRealm realm)
        {
            var zones = new List<Zone>();
            foreach (Zone zone in WorldMgr.Zones.Values)
            {
                if (!ExplorationProgressService.IsTomeZone(zone)
                    || !zone.InGame || !BTUtils.IsRegionInGame(zone.ZoneRegion.ID)
                    || zone.ZoneRegion.IsHousing
                    || string.IsNullOrWhiteSpace(zone.Description) || zone.Description == "default"
                    || !ExplorationProgressService.IsNamedTomeZoneForRealm(zone, realm)
                    || StartDbCache.GetItemTemplate($"zonetome_{zone.ID}") == null)
                    continue;

                zones.Add(zone);
            }

            zones.Sort((left, right) =>
            {
                int comparison = StringComparer.OrdinalIgnoreCase.Compare(left.Description, right.Description);
                return comparison != 0 ? comparison : left.ID.CompareTo(right.ID);
            });
            return zones;
        }
    }
}
