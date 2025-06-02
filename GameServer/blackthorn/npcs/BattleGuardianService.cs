using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Utils;
using ECS.Debug;

namespace Blackthorn.GS
{
    /// <summary>
    /// Service responsible for managing Battle Guardian NPCs
    /// </summary>
    public static class BattleGuardianService
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private const string SERVICE_NAME = nameof(BattleGuardianService);
        
        // Configuration properties
        private const string BATTLE_GUARDIAN_ENABLED = "battle_guardian_enabled";
        private const string BATTLE_GUARDIAN_MAX_COUNT = "battle_guardian_max_count";
        private const string BATTLE_GUARDIAN_ALLOWED_REGIONS = "battle_guardian_allowed_regions";
        
        // Default values
        private const int DEFAULT_MAX_GUARDIANS = 5;
        private const int MAX_SPAWN_COUNT = 10;
        
        // Active guardians list
        private static readonly List<BattleGuardianNPC> activeGuardians = new List<BattleGuardianNPC>();
        
        // Service state
        private static long _nextSpawnTick = 0;
        private static readonly int SPAWN_INTERVAL_TICKS = 60000; // 1 minute
        
        /// <summary>
        /// Initialize the Battle Guardian service
        /// </summary>
        public static void Initialize()
        { 
            
            // Initialize the next spawn tick
            _nextSpawnTick = GameLoop.GameLoopTime;
            
            if (log.IsInfoEnabled)
                log.Info("BattleGuardianService initialized");
        }
        
        /// <summary>
        /// Called by the GameLoop to update the service state
        /// </summary>
        public static void Tick()
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);
            
            try
            {
                if (IsEnabled())
                {
                    // Clean up dead guardians
                    CleanupDeadGuardians();
                    
                    // Check if it's time to spawn new guardians
                    long currentTick = GameLoop.GameLoopTime;
                    if (_nextSpawnTick <= currentTick)
                    {
                        int maxGuardians = GetMaxGuardians();
                        int currentCount = activeGuardians.Count;
                        
                        if (currentCount < maxGuardians)
                        {
                            SpawnGuardian();
                        }
                        
                        // Set next spawn tick
                        _nextSpawnTick = currentTick + SPAWN_INTERVAL_TICKS;
                    }
                }
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Error in BattleGuardianService.Tick: {e}");
            }
            
            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }
         
        
        /// <summary>
        /// Spawn a Battle Guardian on top of a random NPC in the region
        /// </summary>
        /// <param name="count">Number of guardians to spawn</param>
        /// <returns>Number of guardians successfully spawned</returns>
        public static int SpawnGuardian(int count = 1)
        {
            if (!IsEnabled())
                return 0;
                 
                
            // Limit count to reasonable value
            count = Math.Min(count, MAX_SPAWN_COUNT);
            
            // Get allowed regions
            List<int> allowedRegions = GetAllowedRegions();
            
            int spawned = 0;
            
            for (int i = 0; i < count; i++)
            {
                // Check if we've reached the maximum number of guardians
                if (activeGuardians.Count >= GetMaxGuardians())
                    break;
                    
                // Find a suitable region to spawn in
                Region targetRegion = null;
                
                if (allowedRegions.Count > 0)
                {
                    // Use only allowed regions
                    foreach (int regionId in allowedRegions)
                    {
                        Region region = WorldMgr.GetRegion((ushort)regionId);
                        if (region != null)
                        {
                            targetRegion = region;
                            break;
                        }
                    }
                }
                else
                {
                    // Use any region with players
                    foreach (Region region in WorldMgr.Regions.Values)
                    {
                        if (region != null && region.NumPlayers > 0)
                        {
                            targetRegion = region;
                            break;
                        }
                    }
                }
                
                if (targetRegion == null)
                    continue;
                
                // Find a random NPC in the region to spawn on top of
                GameNPC randomNPC = FindRandomNPC(targetRegion);
                if (randomNPC == null)
                    continue;
                
                // Create a new guardian
                BattleGuardianNPC guardian = new BattleGuardianNPC();
                BattleGuardianBrain brain = new BattleGuardianBrain();
                guardian.SetOwnBrain(brain);
                
                // Add to active list before spawning to ensure it's tracked
                activeGuardians.Add(guardian);
                
                // Add to world on top of the random NPC
                guardian.X = randomNPC.X;
                guardian.Y = randomNPC.Y;
                guardian.Level = randomNPC.Level;
                guardian.Z = randomNPC.Z;
                guardian.Realm = BTUtils.GetRealmFromRegionId(randomNPC.CurrentRegionID);
                guardian.CurrentRegion = targetRegion;
                guardian.AddToWorld();
                
                spawned++;
                
                if (log.IsInfoEnabled)
                    log.Info($"Spawned Battle Guardian {guardian.Name} (ID: {guardian.ObjectID}) on top of NPC {randomNPC.Name} in region {targetRegion.Name}");
            }
            
            return spawned;
        }
        

        
        /// <summary>
        /// Clean up dead guardians
        /// </summary>
        private static void CleanupDeadGuardians()
        {
            // Remove dead guardians from active list
            int removed = activeGuardians.RemoveAll(
                g => g == null || g.ObjectState != GameObject.eObjectState.Active || !g.IsAlive
            );
            
            if (removed > 0 && log.IsInfoEnabled)
                log.Info($"Removed {removed} dead Battle Guardians");
        }
        
        /// <summary>
        /// Add a guardian to the active list
        /// </summary>
        public static void AddGuardian(BattleGuardianNPC guardian)
        {
            if (guardian != null && !activeGuardians.Contains(guardian))
                activeGuardians.Add(guardian);
        }
        
        /// <summary>
        /// Remove a guardian from the active list
        /// </summary>
        public static void RemoveGuardian(BattleGuardianNPC guardian)
        {
            if (guardian != null)
                activeGuardians.Remove(guardian);
        }
        
        /// <summary>
        /// Get the list of active guardians
        /// </summary>
        public static List<BattleGuardianNPC> GetActiveGuardians()
        {
            CleanupDeadGuardians();
            return new List<BattleGuardianNPC>(activeGuardians);
        }
        
        /// <summary>
        /// Check if the Battle Guardian system is enabled
        /// </summary>
        public static bool IsEnabled()
        {
            return false;// ServerProperties.Properties.GetProperty(BATTLE_GUARDIAN_ENABLED, true);
        }
        
        /// <summary>
        /// Enable or disable the Battle Guardian system
        /// </summary>
        public static void SetEnabled(bool enabled)
        { 
            
            if (enabled)
            {
                // Reset the spawn timer when enabling
                _nextSpawnTick = GameLoop.GameLoopTime;
                
                if (log.IsInfoEnabled)
                    log.Info("Battle Guardian system enabled, spawn timer reset");
            }
        }
        
        /// <summary>
        /// Get the maximum number of active guardians
        /// </summary>
        public static int GetMaxGuardians()
        {
            return 30;
        }
        
        /// <summary>
        /// Get the list of allowed regions for guardian spawning
        /// </summary>
        public static List<int> GetAllowedRegions()
        {
            List<int> regions = new List<int>();
            return regions;
            /*
            
            string regionList = ServerProperties.Properties.GetProperty(BATTLE_GUARDIAN_ALLOWED_REGIONS, "");
            
            if (!string.IsNullOrEmpty(regionList))
            {
                string[] regionIds = regionList.Split(',');
                
                foreach (string regionId in regionIds)
                {
                    if (int.TryParse(regionId.Trim(), out int id))
                        regions.Add(id);
                }
            }
            
            return regions;*/
        }
        

        

        
        /// <summary>
        /// Find a random NPC in the given region
        /// </summary>
        /// <param name="region">The region to search in</param>
        /// <returns>A random NPC or null if none found</returns>
        private static GameNPC FindRandomNPC(Region region)
        {
            if (region == null)
                return null;
                
             
            GameNPC[] npcs = WorldMgr.GetNPCsFromRegion(region.ID);
            if (npcs == null || npcs.Length == 0)
                return null;
                
            // Filter out inappropriate NPCs
            List<GameNPC> suitableNPCs = new List<GameNPC>();
            foreach (GameNPC npc in npcs)
            {
                // Skip if it's not valid
                if (
                    npc == null || 
                    !npc.IsAlive || 
                    npc.ObjectState != GameObject.eObjectState.Active
                )
                    continue;
                    
                // Skip if it's a special type of NPC
                if (
                    npc is GameGuard
                    || npc is GameMerchant
                    || npc is GameTrainer
                    || npc is BattleGuardianNPC
                    || npc is NPCArea
                    || npc is ZonePointTarget
                    || npc is GameGuard
                )
                    continue;
                    
                // Skip if it's a pet or controlled NPC
                if (npc.Brain is IControlledBrain)
                    continue;
                    
                // Skip NPCs with players nearby (within 1000 units)
                if (npc.GetPlayersInRadius(1000).Count > 0)
                    continue;
                    
                suitableNPCs.Add(npc);
            }
            
            if (suitableNPCs.Count == 0)
                return null;
                
            // Return a random NPC
            int index = Util.Random(suitableNPCs.Count);
            return suitableNPCs[index];
        }
    }
}
