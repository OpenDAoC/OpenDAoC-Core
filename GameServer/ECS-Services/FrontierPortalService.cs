using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Blackthorn.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public sealed class FrontierPortalService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static long lastPlayerCountTick;
        private static long lastPortalCheckTick;

        public static Dictionary<int, Dictionary<long, Dictionary<eRealm, int>>> PortalPlayerCounts = new();

        public static bool AlbPrimaryActive = true;
        public static bool AlbSecondaryActive = true;
        public static bool MidPrimaryActive = true;
        public static bool MidSecondaryActive = true;
        public static bool HibPrimaryActive = true;
        public static bool HibSecondaryActive = true;

        private static readonly HashSet<int> AlbPrimaryZoneIds = new() { 15, 178 };
        private static readonly HashSet<int> AlbSecondaryZoneIds = new() { 14, 177 };
        private static readonly HashSet<int> MidPrimaryZoneIds = new() { 115, 167 };
        private static readonly HashSet<int> MidSecondaryZoneIds = new() { 113, 168 };
        private static readonly HashSet<int> HibPrimaryZoneIds = new() { 171, 214 };
        private static readonly HashSet<int> HibSecondaryZoneIds = new() { 172, 212 };
        
        public static readonly GameLocation MidPrimaryLocation = new ("Midgard Primary Portal Area", 240, 658190, 634791, 8618, 1870);
        public static readonly GameLocation MidSecondaryLocation = new ("Midgard Secondary Portal Area", 240, 718557 , 667638, 8501  , 1608 );

        public static readonly GameLocation AlbPrimaryLocation = new ("Albion Primary Portal Area", 239, 622106 , 349930 , 6239 , 1618 );
        public static readonly GameLocation AlbSecondaryLocation = new ("Albion Secondary Portal Area", 239, 612691 , 409739, 6577 , 1361 ); 

        public static readonly GameLocation HibPrimaryLocation =  new ("Hibernia Primary Portal Area", 241 ,426765 , 348149 , 6748 , 2597 );
        public static readonly GameLocation HibSecondaryLocation = new ("Hibernia Secondary Portal Area", 241 ,386292  , 385905  , 5799 , 2339 );

        public static List<GameLocation> AllLocations = new List<GameLocation> { MidPrimaryLocation, MidSecondaryLocation, AlbPrimaryLocation, AlbSecondaryLocation, HibPrimaryLocation, HibSecondaryLocation };

        static Lock mapMarkersLock = new Lock();
        static List<BTUIMapMarker> m_LocationMapMarkers = null;
        public static List<BTUIMapMarker> LocationMapMarkers
        {
            get
            {
                if (m_LocationMapMarkers == null)
                {
                    lock (mapMarkersLock)
                    {
                        m_LocationMapMarkers = new List<BTUIMapMarker>();
                        foreach (var location in AllLocations)
                        {
                            var zone = WorldMgr.GetRegion(location.RegionID).GetZone(location.X, location.Y);
                            if (zone == null)
                            {
                                log.Error($"LocationMapMarkers - missing zone for {location.Name}, {location.X}");
                                continue;
                            }
                            m_LocationMapMarkers.Add(new BTUIMapMarker()
                            {
                                id = location.Name,
                                name = location.Name,
                                x = location.X - zone.XOffset,
                                y=  location.Y - zone.YOffset,
                                z = location.Z,
                                type = EMapMarkerType.PortCamp.GetStringValue(),
                                zoneId = zone.ID
                            });
                        }
                    }
                }
                return m_LocationMapMarkers;
            }
        }
        /* old locations
        public static readonly GameLocation MidPrimaryLocation = new ("Midgard Primary Portal Area", 240, 654504, 623124, 7764, 1529);
        public static readonly GameLocation AlbPrimaryLocation = new ("Albion Primary Portal Area", 239, 604013, 353126, 5040, 2746);
        public static readonly GameLocation HibPrimaryLocation =  new ("Hibernia Primary Portal Area", 241 ,426159, 341332, 2406, 2509);
        public static readonly GameLocation MidSecondaryLocation = new ("Midgard Secondary Portal Area", 240, 722015, 637425 , 6011 , 758);
        public static readonly GameLocation AlbSecondaryLocation = new ("Albion Secondary Portal Area", 239, 600667, 417122, 5072, 2175); 
        public static readonly GameLocation HibSecondaryLocation = new ("Hibernia Secondary Portal Area", 241 ,385623 , 365220 , 3608, 3632);
        */
        
        public static long NextTick => lastPortalCheckTick + Properties.FRONTIER_PORTAL_CHECK_INTERVAL * 60000;

        public static FrontierPortalService Instance { get; }

        static FrontierPortalService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            try
            {
                if (lastPlayerCountTick + Properties.FRONTIER_ROLLING_AVERAGE_WINDOW * 60000 < GameLoop.GameLoopTime)
                {
                    UpdateEnemyCounts();
                    lastPlayerCountTick = GameLoop.GameLoopTime;
                }

                if (lastPortalCheckTick + Properties.FRONTIER_PORTAL_CHECK_INTERVAL * 60000 < GameLoop.GameLoopTime)
                {
                    CheckPortals();
                    lastPortalCheckTick = GameLoop.GameLoopTime;
                }
            }
            catch (Exception e)
            {
                log.Error($"Error in {ServiceName}", e);
            }
        }

        private static void UpdateEnemyCounts()
        {
            // Get all frontier players in one pass
            var frontierPlayers = ClientService.Instance.GetPlayers()
                .Where(p =>
                {
                    var region = p.CurrentRegion;
                    var zone = p.CurrentZone;

                    return region?.ID is 239 or 240 or 241
                        && zone?.IsOF == true
                        && p.LevelToUse == 50;
                });

            // Group players by zone
            var playersByZone = new Dictionary<int, List<GamePlayer>>();
            foreach (var player in frontierPlayers)
            {
                int zoneId = player.CurrentZone.ID;
                if (!playersByZone.TryGetValue(zoneId, out var zoneList))
                {
                    zoneList = new List<GamePlayer>();
                    playersByZone[zoneId] = zoneList;
                }
                zoneList.Add(player);
            }

            // Initialize dictionary and count enemies in single pass
            foreach (var (zoneId, players) in playersByZone)
            {
                // Initialize dictionary structure
                if (!PortalPlayerCounts.TryGetValue(zoneId, out var zoneCounts))
                {
                    zoneCounts = new Dictionary<long, Dictionary<eRealm, int>>();
                    PortalPlayerCounts[zoneId] = zoneCounts;
                }

                if (!zoneCounts.TryGetValue(GameLoop.GameLoopTime, out var realmCounts))
                {
                    realmCounts = new Dictionary<eRealm, int>();
                    zoneCounts[GameLoop.GameLoopTime] = realmCounts;
                }

                // Count enemies for each realm in single pass through players
                int albEnemies = 0, midEnemies = 0, hibEnemies = 0;
                foreach (var player in players)
                {
                    if (player.Realm != eRealm.Albion) albEnemies++;
                    if (player.Realm != eRealm.Midgard) midEnemies++;
                    if (player.Realm != eRealm.Hibernia) hibEnemies++;
                }

                realmCounts[eRealm.Albion] = albEnemies;
                realmCounts[eRealm.Midgard] = midEnemies;
                realmCounts[eRealm.Hibernia] = hibEnemies;
            }
        }
        
        private static int GetWeightedEnemyCount(eRealm realm)
        {
            var primaryScalar = 0.5;
            var secondaryScalar = 1.0;
            var tertiaryScalar = 2.0;

            var primaryCount = 0;
            var secondaryCount = 0;
            var tertiaryCounts = 0;
            
            switch (realm)
            {
                case eRealm.Albion:
                    primaryCount = GetAverageEnemyCount(15, eRealm.Albion) + GetAverageEnemyCount(178, eRealm.Albion); //hadrian's wall ids
                    secondaryCount = GetAverageEnemyCount(14, eRealm.Albion) + GetAverageEnemyCount(177, eRealm.Albion); //pennine ids
                    tertiaryCounts = GetAverageEnemyCount(12, eRealm.Albion) + GetAverageEnemyCount(175, eRealm.Albion) //snowdonia ids
                                    + GetAverageEnemyCount(11, eRealm.Albion) + GetAverageEnemyCount(176, eRealm.Albion); //sauvage ids
                    break;
                case eRealm.Hibernia:
                    primaryCount = GetAverageEnemyCount(171, eRealm.Hibernia) + GetAverageEnemyCount(214, eRealm.Hibernia); //emain macha ids
                    secondaryCount = GetAverageEnemyCount(172, eRealm.Hibernia) + GetAverageEnemyCount(212, eRealm.Hibernia); //breifine ids
                    tertiaryCounts = GetAverageEnemyCount(173, eRealm.Hibernia) + GetAverageEnemyCount(211, eRealm.Hibernia) //crauchon gorge ids
                                    + GetAverageEnemyCount(174, eRealm.Hibernia) + GetAverageEnemyCount(210, eRealm.Hibernia); //mount collory ids
                    break;
                case eRealm.Midgard:
                    primaryCount = GetAverageEnemyCount(115, eRealm.Midgard) + GetAverageEnemyCount(167, eRealm.Midgard); //odin's gate ids
                    secondaryCount = GetAverageEnemyCount(113, eRealm.Midgard) + GetAverageEnemyCount(168, eRealm.Midgard); //jamtland ids
                    tertiaryCounts = GetAverageEnemyCount(111, eRealm.Midgard) + GetAverageEnemyCount(170, eRealm.Midgard) //uppland ids
                                    + GetAverageEnemyCount(112, eRealm.Midgard) + GetAverageEnemyCount(169, eRealm.Midgard); //yggdra forest ids
                    break;
            }
            
            return (int) Math.Round(primaryCount * primaryScalar + secondaryCount * secondaryScalar + tertiaryCounts * tertiaryScalar);
        }

        private static void CheckPortals()
        { 
            var list = WorldMgr.Zones.Values.Where(zone => zone.IsRvR && !zone.IsBG).ToList();

            //cache the before values so we know what changed at the end
            var albPrimaryCache = AlbPrimaryActive;
            var hibPrimaryCache = HibPrimaryActive;
            var midPrimaryCache = MidPrimaryActive;
            var albSecondaryCache = AlbSecondaryActive;
            var hibSecondaryCache = HibSecondaryActive;
            var midSecondaryCache = MidSecondaryActive;

            var primaryThreshold = Properties.FRONTIER_PRIMARY_PORT_THRESHOLD;
            var secondaryThreshold = Properties.FRONTIER_SECONDARY_PORT_THRESHOLD;
            var BPBonus = Properties.FRONTIER_DYNAMIC_ZONE_BPBONUS;

            //get the average enemy counts for each realm
            var albEnemies = GetWeightedEnemyCount(eRealm.Albion);
            var hibEnemies = GetWeightedEnemyCount(eRealm.Hibernia);
            var midEnemies = GetWeightedEnemyCount(eRealm.Midgard);
             
            //handle primary port checks
            if (AlbSecondaryActive)
                AlbPrimaryActive = albEnemies <= primaryThreshold;
            
            if(HibSecondaryActive)
                HibPrimaryActive = hibEnemies <= primaryThreshold;

            if (MidSecondaryActive)
                MidPrimaryActive = midEnemies <= primaryThreshold;

            //only disable the secondary ports if the primary is disabled and was already disabled before this pass
            if (albEnemies > secondaryThreshold && !albPrimaryCache && !AlbPrimaryActive)
                AlbSecondaryActive = false;
            else
                AlbSecondaryActive = true;

            if (hibEnemies > secondaryThreshold && !hibPrimaryCache && !HibPrimaryActive)
                HibSecondaryActive = false;
            else
                HibSecondaryActive = true;

            if (midEnemies > secondaryThreshold && !midPrimaryCache && !MidPrimaryActive)
                MidSecondaryActive = false;
            else
                MidSecondaryActive = true;
             
            AlbSecondaryActive = albEnemies <= secondaryThreshold || albPrimaryCache || AlbPrimaryActive;
            HibSecondaryActive = hibEnemies <= secondaryThreshold || hibPrimaryCache || HibPrimaryActive;
            MidSecondaryActive = midEnemies <= secondaryThreshold || midPrimaryCache || MidPrimaryActive;

            //clear the counts to begin the next tracking cycle
            foreach (var zone in list)
            {
                if (zone is null) continue;
                if (PortalPlayerCounts.ContainsKey(zone.ID))
                {
                    PortalPlayerCounts[zone.ID]?.Clear();
                }
                
                zone.BonusBountypoints = IsPrimaryZone(zone) || IsSecondaryZone(zone) ? BPBonus : 0;
            }
            
            //broadcast any relevant changes
            BroadcastPortalChange(albPrimaryCache, AlbPrimaryActive, "Albion has reactivated the portal to Hadrian's Wall!", "Albion has lost portal access to Hadrian's Wall!", eRealm.Albion);
            BroadcastPortalChange(albSecondaryCache, AlbSecondaryActive, "Albion has reactivated the portal to Pennine Mountains!", "Albion has lost portal access to Pennine Mountains!", eRealm.Albion);
            BroadcastPortalChange(hibPrimaryCache, HibPrimaryActive, "Hibernia has reactivated the portal to Emain Macha!", "Hibernia has lost portal access to Emain Macha!", eRealm.Hibernia);
            BroadcastPortalChange(hibSecondaryCache, HibSecondaryActive, "Hibernia has reactivated the portal to Breifine!", "Hibernia has lost portal access to Breifine!", eRealm.Hibernia);
            BroadcastPortalChange(midPrimaryCache, MidPrimaryActive, "Midgard has reactivated the portal to Odin's Gate!", "Midgard has lost portal access to Odin's Gate!", eRealm.Midgard);
            BroadcastPortalChange(midSecondaryCache, MidSecondaryActive, "Midgard has reactivated the portal to Jamtland Mountains!", "Midgard has lost portal access to Jamtland Mountains!", eRealm.Midgard);
            ResourceGatheringSpawner.ReconcileKeepReforgeFrontierResources();
        }

        private static void BroadcastPortalChange(bool oldStatus, bool newStatus, string activatedMessage, string deactivatedMessage, eRealm realm)
        {
            if (oldStatus == newStatus) return;

            var message = newStatus ? activatedMessage : deactivatedMessage;
            var primaryLocation = GetPrimaryLocation(realm);
            foreach (var player in ClientService.Instance.GetPlayers().Where(p =>
            {
                if (p.Realm == realm)
                    return true;

                var region = p.CurrentRegion;
                var zone = p.CurrentZone;

                return primaryLocation != null
                    && region?.ID == primaryLocation.RegionID
                    && zone?.IsRvR == true
                    && !zone.IsBG;
            }))
                player.Out.SendMessage(message, eChatType.CT_ScreenCenterSmaller_And_CT_System, eChatLoc.CL_SystemWindow);
            
        }
        
        private static GameLocation GetPrimaryLocation(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => AlbPrimaryLocation,
                eRealm.Hibernia => HibPrimaryLocation,
                eRealm.Midgard => MidPrimaryLocation,
                _ => null
            };
        }

        public static bool IsPrimaryZone(Zone zone)
        {
            if (zone == null)
                return false;

            int zoneId = zone.ID;
            return (AlbPrimaryZoneIds.Contains(zoneId) && AlbPrimaryActive)
                || (HibPrimaryZoneIds.Contains(zoneId) && HibPrimaryActive)
                || (MidPrimaryZoneIds.Contains(zoneId) && MidPrimaryActive);
        }

        public static bool IsSecondaryZone(Zone zone)
        {
            if (zone == null)
                return false;

            int zoneId = zone.ID;
            return ((AlbPrimaryZoneIds.Contains(zoneId) || AlbSecondaryZoneIds.Contains(zoneId)) && AlbSecondaryActive)
                || ((HibPrimaryZoneIds.Contains(zoneId) || HibSecondaryZoneIds.Contains(zoneId)) && HibSecondaryActive)
                || ((MidPrimaryZoneIds.Contains(zoneId) || MidSecondaryZoneIds.Contains(zoneId)) && MidSecondaryActive);
        }

        public static bool IsPortalGuardActiveZone(int zoneId, eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => (AlbPrimaryZoneIds.Contains(zoneId) && AlbPrimaryActive)
                    || (AlbSecondaryZoneIds.Contains(zoneId) && AlbSecondaryActive && !AlbPrimaryActive),
                eRealm.Hibernia => (HibPrimaryZoneIds.Contains(zoneId) && HibPrimaryActive)
                    || (HibSecondaryZoneIds.Contains(zoneId) && HibSecondaryActive && !HibPrimaryActive),
                eRealm.Midgard => (MidPrimaryZoneIds.Contains(zoneId) && MidPrimaryActive)
                    || (MidSecondaryZoneIds.Contains(zoneId) && MidSecondaryActive && !MidPrimaryActive),
                _ => false,
            };
        }
        
        private static int GetAverageEnemyCount(int zoneId, eRealm realm)
        {
            if (!PortalPlayerCounts.TryGetValue(zoneId, out var counts) || !counts.Any())
                return 0;

            var total = counts.Values.Sum(realmCounts => realmCounts.TryGetValue(realm, out var count) ? count : 0);
            return (int)Math.Round(total / (double)counts.Count);
        }
        
        public static bool WarpToPrimaryPortal(GamePlayer player)
        {
            switch (player.Realm)
            {
                case eRealm.Albion:
                    return player.MoveTo(AlbPrimaryLocation);
                case eRealm.Hibernia:
                    return player.MoveTo(HibPrimaryLocation);
                case eRealm.Midgard:
                    return player.MoveTo(MidPrimaryLocation);
            }

            return false;
        }
        
        public static bool WarpToSecondaryPortal(GamePlayer player)
        {
            switch (player.Realm)
            {
                case eRealm.Albion:
                    return player.MoveTo(AlbSecondaryLocation);
                case eRealm.Hibernia:
                    return player.MoveTo(HibSecondaryLocation);
                
                case eRealm.Midgard:
                    return player.MoveTo(MidSecondaryLocation);
            }

            return false;
        }
    }
}
