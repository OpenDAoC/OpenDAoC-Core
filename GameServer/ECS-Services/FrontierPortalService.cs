using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DOL.GS.ServerProperties;
using ECS.Debug;
using log4net;

namespace DOL.GS
{
    public class FrontierPortalService
    {
        private const string SERVICE_NAME = nameof(FrontierPortalService);
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private static long lastPlayerCountTick;
        private static long lastPortalCheckTick;

        public static Dictionary<int, Dictionary<long, Dictionary<eRealm, int>>> PortalPlayerCounts = new();

        public static bool AlbPrimaryActive;
        public static bool AlbSecondaryActive;
        public static bool MidPrimaryActive;
        public static bool MidSecondaryActive;
        public static bool HibPrimaryActive;
        public static bool HibSecondaryActive;

        public static void Tick()
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);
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

            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }

        private static void UpdateEnemyCounts()
        {
            var list = WorldMgr.Zones.Values.Where(zone => zone.IsRvR && !zone.IsBG).ToList();

            //make sure we have keys for each. if we do it inside the Parallel we get concurrent collection modifications which is bad
            foreach (var zone in list)
            {
                if (PortalPlayerCounts.ContainsKey(zone.ID) == false)
                    PortalPlayerCounts.Add(zone.ID, new Dictionary<long, Dictionary<eRealm, int>>());
            }

            Parallel.For(0, list.Count, i =>
            {
                var zone = list[i];
                if (zone == null)
                    return;
                try
                {
                    foreach (var realm in new[] {eRealm.Albion, eRealm.Midgard, eRealm.Hibernia})
                    {
                        var enemyCount = zone.GetMaxLevelEnemyCount(realm);

                        if (!PortalPlayerCounts[zone.ID].ContainsKey(GameLoop.GameLoopTime)) PortalPlayerCounts[zone.ID][GameLoop.GameLoopTime] = new Dictionary<eRealm, int>();

                        PortalPlayerCounts[zone.ID][GameLoop.GameLoopTime][realm] = enemyCount;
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

            //handle primary port checks
            var albPrimary = GetAverageEnemyCount(15, eRealm.Albion) + GetAverageEnemyCount(178, eRealm.Albion); //hadrian's wall ids
            var hibPrimary = GetAverageEnemyCount(171, eRealm.Hibernia) + GetAverageEnemyCount(214, eRealm.Hibernia); //emain macha ids
            var midPrimary = GetAverageEnemyCount(115, eRealm.Midgard) + GetAverageEnemyCount(167, eRealm.Midgard); //odin's gate ids

            if (albPrimary > primaryThreshold)
                AlbPrimaryActive = false;
            else
                AlbPrimaryActive = true;

            if (hibPrimary > primaryThreshold)
                HibPrimaryActive = false;
            else
                HibPrimaryActive = true;

            if (midPrimary > primaryThreshold)
                MidPrimaryActive = false;
            else
                MidPrimaryActive = true;


            //handle secondary port checks
            var albSecondary = GetAverageEnemyCount(15, eRealm.Albion) + GetAverageEnemyCount(178, eRealm.Albion) //hadrian's wall ids
                                                                       + GetAverageEnemyCount(14, eRealm.Albion) + GetAverageEnemyCount(177, eRealm.Albion); //pennine ids

            var hibSecondary = GetAverageEnemyCount(171, eRealm.Hibernia) + GetAverageEnemyCount(214, eRealm.Hibernia) //emain macha ids 
                                                                          + GetAverageEnemyCount(172, eRealm.Hibernia) + GetAverageEnemyCount(212, eRealm.Hibernia); //breifine ids

            var midSecondary = GetAverageEnemyCount(115, eRealm.Midgard) + GetAverageEnemyCount(167, eRealm.Midgard) //odin's gate ids
                                                                         + GetAverageEnemyCount(113, eRealm.Midgard) + GetAverageEnemyCount(168, eRealm.Midgard); //jamtland ids

            if (albSecondary > secondaryThreshold)
                AlbSecondaryActive = false;
            else
                AlbSecondaryActive = true;

            if (hibSecondary > secondaryThreshold)
                HibSecondaryActive = false;
            else
                HibSecondaryActive = true;

            if (midSecondary > secondaryThreshold)
                MidSecondaryActive = false;
            else
                MidSecondaryActive = true;

            //clear the counts to begin the next tracking cycle
            foreach (var zone in list)
            {
                if (zone is null) continue;
                if (PortalPlayerCounts.ContainsKey(zone.ID)) PortalPlayerCounts[zone.ID].Clear();
            }

            //broadcast any relevant changes
            if (albPrimaryCache != AlbPrimaryActive)
            {
                //broadcast some kind of change message here
            }
            if(albSecondaryCache != AlbSecondaryActive)
            {
                //broadcast some kind of change message here
            }
            if(hibPrimaryCache != HibPrimaryActive)
            {
                //broadcast some kind of change message here
            }
            if(hibSecondaryCache != HibSecondaryActive)
            {
                //broadcast some kind of change message here
            }
            if(midPrimaryCache != MidPrimaryActive)
            {
                //broadcast some kind of change message here
            }
            if(midSecondaryCache != MidSecondaryActive)
            {
                //broadcast some kind of change message here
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
                if (!countPairing.Value.TryGetValue(realm, out var value)) continue;
                total += value;
                count++;
            }

            return (int) Math.Round(total / count);
        }
    }
}