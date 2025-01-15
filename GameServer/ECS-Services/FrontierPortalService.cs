using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using log4net;

namespace DOL.GS
{
    public class FrontierPortalService
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private const string SERVICE_NAME = nameof(FrontierPortalService);
        private static long lastPlayerCountTick = 0;
        private static long lastPortalCheckTick = 0;
        
        public static Dictionary<int, Dictionary<long, Dictionary<eRealm, int>>> PortalPlayerCounts = new();
        
        public static bool AlbPrimaryActive = false;
        public static bool AlbSecondaryActive = false;
        public static bool MidPrimaryActive = false;
        public static bool MidSecondaryActive = false;
        public static bool HibPrimaryActive = false;
        public static bool HibSecondaryActive = false;

        public static void Tick()
        {
            //log.Info($"Player check interval is {PLAYER_CHECK_INTERVAL} and portal check interval is {PORTAL_CHECK_INTERVAL} | Last player count tick is {lastPlayerCountTick} and last portal check tick is {lastPortalCheckTick} | Current game loop time is {GameLoop.GameLoopTime}");
            //log.Info($"Time until player check is {lastPlayerCountTick + PLAYER_CHECK_INTERVAL - GameLoop.GameLoopTime} and time until portal check is {lastPortalCheckTick + PORTAL_CHECK_INTERVAL - GameLoop.GameLoopTime}");
            if (lastPlayerCountTick + (Properties.FRONTIER_ROLLING_AVERAGE_WINDOW * 60000) < GameLoop.GameLoopTime)
            {
                UpdateEnemyCounts();
                lastPlayerCountTick = GameLoop.GameLoopTime;
            }
            
            if (lastPortalCheckTick + (Properties.FRONTIER_PORTAL_CHECK_INTERVAL * 60000) < GameLoop.GameLoopTime)
            {
                CheckPortals();
                lastPortalCheckTick = GameLoop.GameLoopTime;
            }
        }

        private static void UpdateEnemyCounts()
        {
            List<Zone> list = WorldMgr.Zones.Values.Where(zone => zone.IsRvR && !zone.IsBG).ToList();
            
            //make sure we have keys for each. if we do it inside the Parallel we get concurrent collection modifications which is bad
            foreach (var zone in list)
            {
                if(PortalPlayerCounts.ContainsKey(zone.ID) == false)
                    PortalPlayerCounts.Add(zone.ID, new Dictionary<long, Dictionary<eRealm, int>>());
            }
            
            Parallel.For(0, list.Count, i =>
            {
                Zone zone = list[i];
                if(zone == null)
                    return;
                try
                {
                    foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                    {
                        var enemyCount = zone.GetMaxLevelEnemyCount(realm);
                        //log.Info($"Getting enemy count for {zone.Description} | Realm: {realm} | Count: {enemyCount}");   
                        
                        if (!PortalPlayerCounts[zone.ID].ContainsKey(GameLoop.GameLoopTime))
                        {
                            PortalPlayerCounts[zone.ID][GameLoop.GameLoopTime] = new Dictionary<eRealm, int>();
                        }
                        
                        //log.Info($"Enemy count for {zone.Description} | Realm: {realm} | Count: {enemyCount}");
                        PortalPlayerCounts[zone.ID][GameLoop.GameLoopTime][realm] = enemyCount;

                        if (zone.ID is 172 or 212)
                        {
                            foreach (var pair in PortalPlayerCounts[zone.ID][GameLoop.GameLoopTime])
                            {
                                log.Info($"Enemy counts for {zone.Description} | Realm: {pair.Key} | Count: {pair.Value}");
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    log.Error($"Something went wrong with PlayerCount | {zone.Description}", e);
                }
            });
        }

        private static void CheckPortals()
        {
            List<Zone> list = WorldMgr.Zones.Values.Where(zone => zone.IsRvR && !zone.IsBG).ToList();

            var albPrimaryCache = AlbPrimaryActive;
            var hibPrimaryCache = HibPrimaryActive;
            var midPrimaryCache = MidPrimaryActive;
            var albSecondaryCache = AlbSecondaryActive;
            var hibSecondaryCache = HibSecondaryActive;
            var midSecondaryCache = MidSecondaryActive;
            
            var primaryThreshold = Properties.FRONTIER_PRIMARY_PORT_THRESHOLD;
            var secondaryThreshold = Properties.FRONTIER_SECONDARY_PORT_THRESHOLD;
            
            var albPrimary = GetAverageEnemyCount(15, eRealm.Albion) + GetAverageEnemyCount(178, eRealm.Albion); //hadrian's wall ids
            var hibPrimary = GetAverageEnemyCount(171, eRealm.Hibernia) + GetAverageEnemyCount(214, eRealm.Hibernia); //emain macha ids
            var midPrimary = GetAverageEnemyCount(115, eRealm.Midgard) + GetAverageEnemyCount(167, eRealm.Midgard); //odin's gate ids
            
            if(albPrimary > primaryThreshold)
                AlbPrimaryActive = false;
            else
                AlbPrimaryActive = true;
            
            if(hibPrimary > primaryThreshold)
                HibPrimaryActive = false;
            else
                HibPrimaryActive = true;
            
            if(midPrimary > primaryThreshold)
                MidPrimaryActive = false;
            else
                MidPrimaryActive = true;
            
            var albSecondary = GetAverageEnemyCount(15, eRealm.Albion) + GetAverageEnemyCount(178, eRealm.Albion) //hadrian's wall ids
                                + GetAverageEnemyCount(14, eRealm.Albion) + GetAverageEnemyCount(177, eRealm.Albion); //pennine ids
                
            var hibSecondary = GetAverageEnemyCount(171, eRealm.Hibernia) + GetAverageEnemyCount(214, eRealm.Hibernia) //emain macha ids 
                                + GetAverageEnemyCount(172, eRealm.Hibernia) + GetAverageEnemyCount(212, eRealm.Hibernia); //breifine ids
                
            var midSecondary = GetAverageEnemyCount(115, eRealm.Midgard) + GetAverageEnemyCount(167, eRealm.Midgard) //odin's gate ids
                                + GetAverageEnemyCount(113, eRealm.Midgard) + GetAverageEnemyCount(168, eRealm.Midgard); //jamtland ids
                                                                           
            if(albSecondary > secondaryThreshold)
                AlbSecondaryActive = false;
            else 
                AlbSecondaryActive = true;
            
            if(hibSecondary > secondaryThreshold)
                HibSecondaryActive = false;
            else 
                HibSecondaryActive = true;
            
            if(midSecondary > secondaryThreshold)
                MidSecondaryActive = false;
            else
                MidSecondaryActive = true;
            
            foreach (var zone in list)
            {
                if (zone is null) continue;
                if(PortalPlayerCounts.ContainsKey(zone.ID)) PortalPlayerCounts[zone.ID].Clear();
            }
        }
        
        private static int GetAverageEnemyCount(int zoneId, eRealm realm)
        {
            if (!PortalPlayerCounts.ContainsKey(zoneId))
                return 0;
            
            if (!PortalPlayerCounts[zoneId].Any())
                return 0;
            
            var total = 0.0;
            var count = 0;
            foreach (var countPairing in PortalPlayerCounts[zoneId])
            {
                if (countPairing.Value.ContainsKey(realm))
                {
                    total += countPairing.Value[realm];
                    count++;
                }
            }

            return (int)Math.Round(total/count);
        }
    }
}