using System;
using DOL.Events;
using DOL.GS;
using DOL.Logging;

namespace DOL.GS.Scripts
{
    /// <summary>
    /// Initializes and spawns the Thidranki XP Relic
    /// </summary>
    public static class ThidrankirelicXPSpawner
    {
        private static readonly Logger log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod()?.DeclaringType);
        private const bool SPAWN_ENABLED = false;

        private const ushort THIDRANKI_REGION = OldThidranki.RegionId;
        // Global locs
        private const int RELIC_X = 549089;
        private const int RELIC_Y = 620851;
        private const int RELIC_Z = 5304;
        private const ushort RELIC_HEADING = 0;

        [GameServerStartedEvent]
        public static void OnServerStart(DOLEvent e, object sender, EventArgs args)
        {
            if (!SPAWN_ENABLED)
                return;

            try
            {
                // Get the Thidranki region
                Region region = WorldMgr.GetRegion(THIDRANKI_REGION);
                if (region == null)
                {
                    log.Error($"Could not find region {THIDRANKI_REGION} for Thidranki XP Relic");
                    return;
                }

                // Create the relic instance
                ThidrankirelicXP relic = new()
                {
                    CurrentRegionID = THIDRANKI_REGION,
                    X = RELIC_X,
                    Y = RELIC_Y,
                    Z = RELIC_Z,
                    Heading = RELIC_HEADING
                };

                // Add the relic to the world
                relic.AddToWorld();

                log.Info($"Thidranki XP Relic spawned at Region {THIDRANKI_REGION} ({RELIC_X}, {RELIC_Y}, {RELIC_Z})");
            }
            catch (Exception ex)
            {
                log.Error($"Error spawning Thidranki XP Relic: {ex.Message}", ex);
            }
        }
    }
}
