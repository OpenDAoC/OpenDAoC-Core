using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DOL.GS.PacketHandler;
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

        public static bool AlbPrimaryActive = true;
        public static bool AlbSecondaryActive = true;
        public static bool MidPrimaryActive = true;
        public static bool MidSecondaryActive = true;
        public static bool HibPrimaryActive = true;
        public static bool HibSecondaryActive = true;
        
        public static long NextTick => lastPortalCheckTick + Properties.FRONTIER_PORTAL_CHECK_INTERVAL * 60000;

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

            //get the average enemy counts for each realm
            var albEnemies = GetWeightedEnemyCount(eRealm.Albion);
            var hibEnemies = GetWeightedEnemyCount(eRealm.Hibernia);
            var midEnemies = GetWeightedEnemyCount(eRealm.Midgard);

            //handle primary port checks
            if(AlbSecondaryActive)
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
                BroadcastPortalChange(AlbPrimaryActive ? "Albion has reactivated the portal to Hadrian's Wall!" : "Albion has lost access to Hadrian's Wall!", eRealm.Albion);
            }
            if(albSecondaryCache != AlbSecondaryActive)
            {
                //broadcast some kind of change message here
                BroadcastPortalChange(AlbSecondaryActive ? "Albion has reactivated the portal to Pennine Mountains!" : "Albion has lost access to Pennine Mountains!", eRealm.Albion);
            }
            if(hibPrimaryCache != HibPrimaryActive)
            {
                //broadcast some kind of change message here
                BroadcastPortalChange(HibPrimaryActive ? "Hibernia has reactivated the portal to Emain Macha!" : "Hibernia has lost access to Emain Macha!", eRealm.Hibernia);
            }
            if(hibSecondaryCache != HibSecondaryActive)
            {
                //broadcast some kind of change message here
                BroadcastPortalChange(HibSecondaryActive ? "Hibernia has reactivated the portal to Breifine!" : "Hibernia has lost access to Breifine!", eRealm.Hibernia);
            }
            if(midPrimaryCache != MidPrimaryActive)
            {
                //broadcast some kind of change message here
                BroadcastPortalChange(MidPrimaryActive ? "Midgard has reactivated the portal to Odin's Gate!" : "Midgard has lost access to Odin's Gate!", eRealm.Midgard);
            }
            if(midSecondaryCache != MidSecondaryActive)
            {
                //broadcast some kind of change message here
                BroadcastPortalChange(MidSecondaryActive ? "Midgard has reactivated the portal to Jamtland Mountains!" : "Midgard has lost access to Jamtland Mountains!", eRealm.Midgard);
            }
        }

        private static void BroadcastPortalChange(string message, eRealm realm)
        {
            foreach (var gamePlayer in ClientService.GetPlayers()
                         .Where(a => a.Realm == realm))
                gamePlayer.Out.SendMessage(message, eChatType.CT_ScreenCenterSmaller_And_CT_System, eChatLoc.CL_SystemWindow);
            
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