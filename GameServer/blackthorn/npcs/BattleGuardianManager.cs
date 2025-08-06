using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace Blackthorn.GS
{
    /// <summary>
    /// Legacy Manager for Battle Guardian NPCs - delegates to BattleGuardianService
    /// This class is kept for backward compatibility
    /// </summary>
    public static class BattleGuardianManager
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
        /// <summary>
        /// Initialize the Battle Guardian manager
        /// This now delegates to BattleGuardianService
        /// </summary>
        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            // This is now handled by BattleGuardianService
            // No need to do anything here, kept for compatibility
            
            if (log.IsInfoEnabled)
                log.Info("BattleGuardianManager initialized (delegating to BattleGuardianService)");
        }
          

        /// <summary>
        /// Spawn a new Battle Guardian - delegates to BattleGuardianService
        /// </summary>
        /// <param name="count">Number of guardians to spawn</param>
        /// <returns>Number of guardians successfully spawned</returns>
        public static int SpawnGuardian(int count = 1)
        {
            return BattleGuardianService.SpawnGuardian(count);
        }

        /// <summary>
        /// Gets the list of active Battle Guardians
        /// </summary>
        public static List<BattleGuardianNPC> GetActiveGuardians()
        {
            return BattleGuardianService.GetActiveGuardians();
        }
        
        /// <summary>
        /// Handles the /battleguardian command - removed as part of simplification
        /// </summary>
        public static bool OnBattleGuardianCommand(GameClient client, string[] args)
        {
            if (client == null || client.Player == null)
                return false;
                
            // Command handling removed as part of simplification
            client.Out.SendMessage("Battle Guardian commands have been removed. The system now runs automatically.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }
        
        // All command-related methods have been removed as part of simplification

        // All command-related methods have been removed as part of simplification

        /// <summary>
        /// Finds a strategic Point3D location where there are attackable NPCs within 1000 range
        /// but we are at least 500 range away from any attackable NPC
        /// </summary>
        /// <param name="centerPoint">The center point to search around</param>
        /// <param name="regionId">The region ID to search in</param>
        /// <param name="attacker">The potential attacker to use for IsAllowedToAttack checks</param>
        /// <returns>A strategic Point3D location, or null if none found</returns>
        public static Point3D FindStrategicPosition(Point3D centerPoint, ushort regionId, GameLiving attacker)
        {
            if (centerPoint == null || attacker == null)
                return null;

            // Get all NPCs within a reasonable search radius (1500 units to cover the 1000 range requirement)
            var npcsInArea = WorldMgr.GetNPCsCloseToSpot(regionId, centerPoint, 1500);
            if (npcsInArea == null || npcsInArea.Count == 0)
                return null;

            // Filter for attackable NPCs
            List<GameNPC> attackableNPCs = new List<GameNPC>();
            foreach (GameNPC npc in npcsInArea)
            {
                if (npc != null && npc.IsAlive && 
                    npc.ObjectState == GameObject.eObjectState.Active &&
                    GameServer.ServerRules.IsAllowedToAttack(attacker, npc, true))
                {
                    attackableNPCs.Add(npc);
                }
            }

            if (attackableNPCs.Count == 0)
                return null;

            // Generate potential strategic positions in a circle around the center point
            // We'll check positions at various distances and angles
            int maxAttempts = 32; // Number of positions to try
            int searchRadius = 300; // How far from center to search for strategic positions

            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                // Generate a position in a circle around the center point
                double angle = (2.0 * Math.PI * attempt) / maxAttempts;
                int distance = Util.Random(100, searchRadius); // Random distance from center
                
                int x = centerPoint.X + (int)(Math.Cos(angle) * distance);
                int y = centerPoint.Y + (int)(Math.Sin(angle) * distance);
                int z = centerPoint.Z; // Keep same Z level for simplicity
                
                Point3D candidatePosition = new Point3D(x, y, z);

                // Check if this position meets our criteria
                if (IsStrategicPosition(candidatePosition, attackableNPCs))
                {
                    if (log.IsDebugEnabled)
                        log.Debug($"Found strategic position at {candidatePosition} with {attackableNPCs.Count} attackable NPCs in area");
                    return candidatePosition;
                }
            }

            if (log.IsDebugEnabled)
                log.Debug($"No strategic position found around {centerPoint} with {attackableNPCs.Count} attackable NPCs in area");
            
            return null;
        }

        /// <summary>
        /// Checks if a position meets the strategic criteria:
        /// - Has attackable NPCs within 1000 range
        /// - Is at least 500 range away from any attackable NPC
        /// </summary>
        /// <param name="position">The position to check</param>
        /// <param name="attackableNPCs">List of attackable NPCs to check against</param>
        /// <returns>True if the position meets strategic criteria</returns>
        private static bool IsStrategicPosition(Point3D position, List<GameNPC> attackableNPCs)
        {
            bool hasTargetsInRange = false;
            bool tooCloseToEnemies = false;

            foreach (GameNPC npc in attackableNPCs)
            {
                if (npc == null) continue;

                int distance = position.GetDistanceTo(npc);

                // Check if we have targets within 1000 range
                if (distance <= 1000)
                {
                    hasTargetsInRange = true;
                }

                // Check if we're too close (less than 500 range) to any attackable NPC
                if (distance < 500)
                {
                    tooCloseToEnemies = true;
                    break; // No need to continue checking if we're already too close
                }
            }

            // Position is strategic if we have targets in range but aren't too close to any
            return hasTargetsInRange && !tooCloseToEnemies;
        }

        /// <summary>
        /// Finds a strategic position near active Battle Guardians
        /// </summary>
        /// <param name="attacker">The potential attacker to use for IsAllowedToAttack checks</param>
        /// <returns>A strategic Point3D location, or null if none found</returns>
        public static Point3D FindStrategicPositionNearGuardians(GameLiving attacker)
        {
            var activeGuardians = GetActiveGuardians();
            if (activeGuardians == null || activeGuardians.Count == 0)
                return null;

            // Try to find strategic positions near each guardian
            foreach (var guardian in activeGuardians)
            {
                if (guardian?.CurrentRegion == null) continue;
                
                Point3D strategicPos = FindStrategicPosition(
                    new Point3D(guardian.X, guardian.Y, guardian.Z), 
                    guardian.CurrentRegionID, 
                    attacker
                );
                
                if (strategicPos != null)
                    return strategicPos;
            }

            return null;
        }
    }
}
