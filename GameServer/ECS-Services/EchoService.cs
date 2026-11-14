using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Commands;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.Logging;
using log4net;
using OpenDAoC.Pathing;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using static Blackthorn.GS.EchoCampNPC;

namespace DOL.GS
{
    public enum EchoCampType : byte
    {
        PowerOverMana = 1,
        DamageAdd = 2,
        HealOverTime = 3,
        //DirectDamageProc = 4,
        //LifedrainProc = 5,
    }

    /// <summary>
    /// Visual/atmospheric effect applied to all mobs in an echo camp.
    /// Exactly one is chosen randomly per camp at spawn time.
    /// </summary>
    public enum EchoCampEffect : byte
    {
        Ghost = 0,       // GHOST flag — mobs appear translucent
        SpellEffect = 1, // Looping spell effect aura (id 3422) pulsed every 6 s
        GiantSize = 2,   // Mobs rendered at double their normal size
    }

    public sealed class EchoService : GameServiceBase
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public static EchoService Instance { get; }

        // Configuration
        private const int CAMP_RADIUS = 1800;
        private const byte MINIMUM_ECHO_LEVEL = 10;
        // Echo camps are intentionally disabled until their lifecycle/state handling is revisited.
        // Keep this independent of the persisted server property so an existing True value cannot
        // reactivate the feature during deployment.
        private const bool ECHO_CAMPS_ENABLED = false;
        // Mob counts are now determined by GetMobCountForLevel method based on camp level
        private const int MAX_ECHOED_CAMPS_PER_ZONE = 1;
        private const int ROTATION_INTERVAL_MS = 5 * 60 * 1000; // 5 minutes - check if camps need spawning
        private const int BROADCAST_INTERVAL_MS = 2 * 60 * 1000; // 2 minutes - periodic broadcast interval
        public static readonly int BROADCAST_RADIUS = 40000; // Broadcast radius for camp messages

        // Distance thresholds for varied messages
        private const int VERY_CLOSE_DISTANCE = 5000;   // Within 5000 units
        private const int CLOSE_DISTANCE = 15000;        // Within 15000 units
        private const int VERY_FAR_DISTANCE = 30000;     // Beyond 30000 units

        // Hybrid lifespan system
        private const int CAMP_BASE_LIFESPAN_MS = 30 * 60 * 1000; // 30 minutes base lifespan
        private const int CAMP_MAX_LIFESPAN_MS = 45 * 60 * 1000; // 45 minutes maximum with extensions
        private const int CAMP_COMBAT_EXTENSION_MS = 5 * 60 * 1000; // 5 minutes extension when combat is active
        private const int CAMP_COMPLETED_GRACE_PERIOD_MS = 30 * 1000; // 30 seconds after last player interaction when completed

        // State
        private readonly Dictionary<ushort, List<EchoCamp>> _zoneCamps = new Dictionary<ushort, List<EchoCamp>>();
        private readonly Dictionary<ushort, List<EchoCamp>> _echoedCamps = new Dictionary<ushort, List<EchoCamp>>();

        // Map markers for echoed camps (for UI / debugging)
        private readonly object _echoCampMapMarkersLock = new();
        private readonly List<BTUIMapMarker> _echoCampMapMarkers = new();
        private long _lastRotationTick = 0;
        private long _lastBroadcastTick = 0;
        private bool _initialized = false;
        private readonly List<(ushort zoneId, EchoCamp camp, bool broadcastFading)> _campsToRemove = new();

        // Public accessor for debug commands
        public Dictionary<ushort, List<EchoCamp>> EchoedCamps => _echoedCamps;
        public Dictionary<ushort, List<EchoCamp>> ZoneCamps => _zoneCamps;
        public bool IsEnabled => ECHO_CAMPS_ENABLED && ServerProperties.Properties.FEATURE_ECHOES;
        public List<BTUIMapMarker> EchoCampMapMarkers
        {
            get
            {
                lock (_echoCampMapMarkersLock)
                {
                    // Snapshot so callers can enumerate safely and can't mutate internal list
                    return _echoCampMapMarkers.ToList();
                }
            }
        }

        static EchoService()
        {
            Instance = new();
        }

        private static long _lastTick = 0;
        private const int INTERVAL_MS = 60000;
        public override void Tick()
        {
            if (!IsEnabled)
            {
                return;
            }

            // Initialize on first tick
            if (!_initialized)
            {
                log.Info("ExplorationManager: Initializing...");

                // CRITICAL FIX: Scan for camps before starting rotation
                ScanForCamps();

                _lastRotationTick = GameLoop.GameLoopTime;
                _lastBroadcastTick = GameLoop.GameLoopTime;
                _initialized = true;
                log.Info("ExplorationManager: Initialized.");
                return;
            }
            long currentTime = GameLoop.GameLoopTime;

            // tick every 60 seconds instead of every tick
            if (currentTime - _lastTick >= INTERVAL_MS)
            {
                // Check for inactive camps that need cleanup
                CheckInactiveCamps();

                // Check if it's time for periodic broadcasts
                if (_lastBroadcastTick + BROADCAST_INTERVAL_MS <= GameLoop.GameLoopTime)
                {
                    BroadcastAllActiveCamps();
                    _lastBroadcastTick = GameLoop.GameLoopTime;
                }

                // Check if it's time to spawn new camps
                if (_lastRotationTick + ROTATION_INTERVAL_MS <= GameLoop.GameLoopTime)
                {
                    RotateEchoedCamps();
                    _lastRotationTick = GameLoop.GameLoopTime;
                }
                _lastTick = currentTime;
            }
        }


        private void CheckInactiveCamps()
        {
            long currentTime = GameLoop.GameLoopTime;
            _campsToRemove.Clear();

            foreach (var kvp in _echoedCamps)
            {
                ushort zoneId = kvp.Key;
                var camps = kvp.Value;

                foreach (var camp in camps)
                {
                    // Clean up camps whose Lost Soul never spawned or is already gone.
                    if (camp.NPC == null || camp.NPC.ObjectState != GameObject.eObjectState.Active)
                    {
                        _campsToRemove.Add((zoneId, camp, false));
                        continue;
                    }

                    long timeSinceSpawn = currentTime - camp.SpawnTime;
                    long timeSinceActivity = currentTime - camp.LastActivityTime;

                    // Handle completed camps differently
                    if (camp.IsCleared())
                    {
                        // If camp is completed and marked for removal, check the grace period
                        if (camp.CompletedAndAwaitingRemoval)
                        {
                            if (timeSinceActivity >= CAMP_COMPLETED_GRACE_PERIOD_MS)
                            {
                                log.Info($"ExplorationManager: Completed camp '{camp.Name}' in zone {zoneId} grace period expired (30s after last interaction). Despawning...");
                                _campsToRemove.Add((zoneId, camp, false));
                            }
                        }
                        continue; // Don't apply lifespan checks to completed camps
                    }

                    // Check if any players are actively fighting the camp
                    bool combatActive = IsCampInActiveCombat(camp);

                    if (combatActive)
                    {
                        // Extend the lifespan if combat is active (but don't exceed max)
                        if (camp.SpawnTime + CAMP_MAX_LIFESPAN_MS > currentTime)
                        {
                            camp.LastActivityTime = currentTime; // Keep extending while in combat
                            // Log only once per minute to avoid spam
                            if (camp.LastLoggedExtension == 0 || (currentTime - camp.LastLoggedExtension) >= 60000)
                            {
                                log.Debug($"ExplorationManager: Camp '{camp.Name}' has active combat, extending lifespan.");
                                camp.LastLoggedExtension = currentTime;
                            }
                        }
                    }

                    // Calculate effective lifespan
                    // Base lifespan is 30 minutes, but can be extended by combat up to 45 minutes max
                    long baseExpiry = camp.SpawnTime + CAMP_BASE_LIFESPAN_MS;
                    long maxExpiry = camp.SpawnTime + CAMP_MAX_LIFESPAN_MS;
                    long combatExtendedExpiry = camp.LastActivityTime + CAMP_COMBAT_EXTENSION_MS;

                    // The camp expires at the earlier of: max lifespan OR (last activity + extension)
                    long effectiveExpiry = Math.Min(maxExpiry, Math.Max(baseExpiry, combatExtendedExpiry));

                    if (currentTime >= effectiveExpiry)
                    {
                        // Check if any players are nearby before despawning
                        var nearbyPlayers = camp.NPC.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE);

                        if (nearbyPlayers.Count == 0 || !combatActive)
                        {
                            long lifespanMinutes = timeSinceSpawn / 1000 / 60;
                            log.Info($"ExplorationManager: Camp '{camp.Name}' in zone {zoneId} has reached end of lifespan ({lifespanMinutes} minutes). Despawning...");
                            _campsToRemove.Add((zoneId, camp, true));
                        }
                        else
                        {
                            // Players are actively fighting, give a bit more time
                            log.Debug($"ExplorationManager: Camp '{camp.Name}' exceeded lifespan but has {nearbyPlayers.Count} players in active combat. Extending slightly.");
                            camp.UpdateActivityTime();
                        }
                    }
                }
            }

            foreach (var (zoneId, camp, broadcastFading) in _campsToRemove)
            {
                DespawnCamp(zoneId, camp, broadcastFading);
            }
        }

        private bool IsCampInActiveCombat(EchoCamp camp)
        {
            // Check if any camp members are currently in combat
            foreach (var mob in camp.Members)
            {
                if (mob != null && mob.IsAlive && mob.InCombat)
                {
                    return true;
                }
            }
            return false;
        }

        private static (int min, int max) GetMobCountForLevel(int level)
        {
            if (level < 10)
            {
                return (4, 8);
            }
            else if (level < 20)
            {
                return (6, 12);
            }
            else
            {
                return (8, 16);
            }
        }

        public void DespawnCamp(ushort zoneId, EchoCamp camp, bool broadcastFading = true)
        {
            // Broadcast to zone that camp is fading away (only for expired camps, not cleared camps)
            if (broadcastFading)
            {
                try
                {
                    BroadcastCampFading(zoneId, camp);
                }
                catch (Exception ex)
                {
                    log.Error($"ExplorationManager: Error broadcasting camp fading for zone {zoneId}: {ex.Message}");
                }
            }

            // Clean up visual mob before removing NPC
            if (camp.NPC?.VisualMob != null && camp.NPC.VisualMob.ObjectState == GameObject.eObjectState.Active)
            {
                camp.NPC.VisualMob.RemoveFromWorld();
                camp.NPC.VisualMob = null;
            }

            // Restore all mob state to pre-camp values.
            // OriginalMobState is stored on the camp (not TempProperties) so it survives mob deaths.
            foreach (var mob in camp.Members)
            {
                if (mob == null) continue;

                RestoreCampMobState(camp, mob);

                // Clearing a camp stops the existing member respawn timers during the
                // grace period. Once the camp is gone, restart any timer that is still
                // missing so those source mobs do not remain permanently dead.
                if (!mob.IsAlive && !mob.IsRespawning)
                    mob.StartRespawn();
            }

            // Remove the Lost Soul NPC
            if (camp.NPC != null && camp.NPC.ObjectState == GameObject.eObjectState.Active)
            {
                camp.NPC.RemoveFromWorld();
                camp.NPC.Delete();
            }

            // Remove the ritualistic center object
            if (camp.CenterObject != null && camp.CenterObject.ObjectState == GameObject.eObjectState.Active)
            {
                camp.CenterObject.RemoveFromWorld();
                camp.CenterObject = null;
            }

            // Remove from echoed camps list
            if (_echoedCamps.ContainsKey(zoneId))
            {
                _echoedCamps[zoneId].Remove(camp);
                log.Info($"ExplorationManager: Removed inactive camp '{camp.Name}' from zone {zoneId}. {_echoedCamps[zoneId].Count} camps remaining in zone.");
            }

            RemoveEchoCampMapMarker(zoneId, camp);
        }

        public void ScanForCamps()
        {
            if (!IsEnabled)
                return;

            // FIXED: Remove duplicate logging
            log.Info("ExplorationManager: Scanning for monster camps...");
            _zoneCamps.Clear();

            // Iterate over all regions and zones
            foreach (var region in WorldMgr.GetAllRegions())
            {
                foreach (var zone in region.Zones)
                {
                    if (zone.IsDungeon) continue;
                    if (zone.IsBG) continue;
                    if (zone.IsOF) continue;
                    var mobs = zone.GetNPCsOfZone(eRealm.None); // Get all mobs regardless of realm? Or maybe specific realms? Assuming all for now.

                    // Filter out non-monsters if necessary (e.g. merchants, guards might be excluded?)
                    // For now, we'll assume any GameNPC that isn't a pet/summon is fair game.
                    // But we should probably filter by Brain type or something to ensure they are "monsters".
                    // LootList usually checks if it's a monster.

                    var validMobs = mobs.Where
                    (
                         m => m.Realm == eRealm.None &&
                         m.Level >= MINIMUM_ECHO_LEVEL &&
                         m.Level <= 50 &&  // Cap camps at level 50
                         m is GameKeepGuard == false &&
                         m is GameGuard == false &&
                         m.IsNamed == false &&
                         string.IsNullOrEmpty(m.PathID) && // Exclude patrol mobs — wrong-Z orbit walk puts them in the mesh
                         !m.Flags.HasFlag(GameNPC.eFlags.PEACE) &&
                         !m.Flags.HasFlag(GameNPC.eFlags.CANTTARGET) &&
                         !m.Flags.HasFlag(GameNPC.eFlags.DONTSHOWNAME) &&
                         !m.Flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS) &&
                         m.Brain is not IControlledBrain)
                    .ToList();

                    var camps = IdentifyCamps(validMobs);
                    if (camps.Count > 0)
                    {
                        _zoneCamps[zone.ID] = camps;
                        log.Debug($"ExplorationManager: Found {camps.Count} camps in Zone {zone.ID} ({zone.Description}).");
                    }
                    else
                    {
                        log.Info($"ExplorationManager: 0 camps in {zone.Description}");
                    }
                }
            }
            log.Info($"ExplorationManager: Scan complete. Found camps in {_zoneCamps.Count} zones.");
        }

        private List<EchoCamp> IdentifyCamps(List<GameNPC> mobs)
        {
            var camps = new List<EchoCamp>();
            var remaining = mobs.ToList();

            while (remaining.Count > 0)
            {
                var center = remaining[0];

                // Collect mobs within CAMP_RADIUS that are within ±3 levels of the center mob
                var neighbors = remaining
                    .Where(m => m.IsWithinRadius(center, CAMP_RADIUS) && Math.Abs(m.Level - center.Level) <= 3)
                    .ToList();

                // Determine min/max mob count from the average level of the cluster
                int avgLevel = (int)neighbors.Average(m => m.Level);
                var (minMobs, maxMobs) = GetMobCountForLevel(avgLevel);

                // Trim to max size
                if (neighbors.Count > maxMobs)
                    neighbors = neighbors.Take(maxMobs).ToList();

                if (neighbors.Count >= minMobs)
                {
                    // Camp name = most common mob name in the cluster
                    string campName = neighbors
                        .GroupBy(m => m.Name)
                        .OrderByDescending(g => g.Count())
                        .First().Key;

                    var campTypes = Enum.GetValues(typeof(EchoCampType));
                    var randomType = (EchoCampType)campTypes.GetValue(Util.Random(0, campTypes.Length - 1));

                    var camp = new EchoCamp(campName, neighbors, randomType);
                    camps.Add(camp);
                    log.Debug($"ExplorationManager: Identified spatial camp of {neighbors.Count} mobs (avg level {avgLevel}) around '{campName}' at ({center.X}, {center.Y}, {center.Z})");

                    foreach (var member in neighbors)
                        remaining.Remove(member);
                }
                else
                {
                    // Not enough mobs nearby — skip center and try the next
                    remaining.Remove(center);
                }
            }

            return camps;
        }

        public void RotateEchoedCamps()
        {
            if (!IsEnabled)
                return;

            log.Info("ExplorationManager: Checking echo camp counts...");
            log.Info($"ExplorationManager: Processing {_zoneCamps.Count} zones");

            foreach (var kvp in _zoneCamps)
            {
                if (kvp.Value.Count == 0) continue;
                RotateZoneInternal(kvp.Key, kvp.Value);
            }
        }

        /// <summary>
        /// Rotate camps for a single specific zone. Used by debug commands.
        /// </summary>
        public void RotateSingleZone(ushort zoneId)
        {
            if (!IsEnabled)
                return;

            if (!_zoneCamps.TryGetValue(zoneId, out var camps) || camps.Count == 0)
            {
                log.Warn($"ExplorationManager: Zone {zoneId} has no available camps to spawn.");
                return;
            }

            RotateZoneInternal(zoneId, camps);
        }

        /// <summary>
        /// Core per-zone rotation logic shared by <see cref="RotateEchoedCamps"/> and <see cref="RotateSingleZone"/>.
        /// Cleans up stale entries, checks the cap, calculates how many new camps to spawn,
        /// selects them, and calls <see cref="CreateEchoCamps"/>.
        /// </summary>
        private void RotateZoneInternal(ushort zoneId, List<EchoCamp> camps)
        {
            if (!_echoedCamps.ContainsKey(zoneId))
                _echoedCamps[zoneId] = new List<EchoCamp>();

            var activeEchoCamps = _echoedCamps[zoneId]
                .Where(camp => camp.NPC != null && camp.NPC.ObjectState == GameObject.eObjectState.Active)
                .ToList();

            int currentActiveCount = activeEchoCamps.Count;

            // Clean up stale entries (NPC gone / never spawned) so the list doesn't accumulate.
            var inactiveCamps = _echoedCamps[zoneId]
                .Where(camp => camp.NPC == null || camp.NPC.ObjectState != GameObject.eObjectState.Active)
                .ToList();

            foreach (var inactiveCamp in inactiveCamps)
            {
                _echoedCamps[zoneId].Remove(inactiveCamp);
                RemoveEchoCampMapMarker(zoneId, inactiveCamp);
                log.Debug($"ExplorationManager: Cleaned up inactive camp '{inactiveCamp.Name}' from zone {zoneId} echoed list");
            }

            if (currentActiveCount >= MAX_ECHOED_CAMPS_PER_ZONE)
            {
                log.Debug($"ExplorationManager: Zone {zoneId} already has max echo camps ({currentActiveCount})");
                return;
            }

            int campsToSpawn = Math.Min(
                CalculateCampsToSpawn(currentActiveCount),
                MAX_ECHOED_CAMPS_PER_ZONE - currentActiveCount);

            if (campsToSpawn == 0)
            {
                log.Debug($"ExplorationManager: Zone {zoneId} probability check failed, no new camps will spawn (currently has {currentActiveCount})");
                return;
            }

            log.Info($"ExplorationManager: Zone {zoneId} will spawn {campsToSpawn} new echo camp(s) (currently has {currentActiveCount})");

            // Exclude template camps already represented by an active echoed camp.
            // Use SourceCampId so dedup works even though active camps are fresh instances.
            var alreadyEchoedIds = new HashSet<string>(activeEchoCamps.Select(c => c.SourceCampId ?? c.Id));
            var availableCamps = camps.Where(c => !alreadyEchoedIds.Contains(c.Id)).ToList();

            if (availableCamps.Count == 0)
            {
                log.Warn($"ExplorationManager: Zone {zoneId} has no available camps to echo!");
                return;
            }

            var newCamps = SelectCampsAcrossLevelRanges(availableCamps, activeEchoCamps, campsToSpawn);

            log.Info($"ExplorationManager: Creating {newCamps.Count} new echo camps in zone {zoneId}");
            CreateEchoCamps(zoneId, newCamps);
        }

        /// <summary>
        /// Select camps that are spread across different level ranges to ensure level diversity
        /// </summary>
        private List<EchoCamp> SelectCampsAcrossLevelRanges(List<EchoCamp> availableCamps, List<EchoCamp> activeCamps, int count)
        {
            if (availableCamps.Count == 0 || count == 0)
                return new List<EchoCamp>();

            // Get camp levels from available camps
            var campLevels = availableCamps
                .Where(c => c.Members != null && c.Members.Count > 0)
                .Select(c => c.Members[0].Level)
                .ToList();

            if (campLevels.Count == 0)
                return availableCamps.OrderBy(x => Util.RandomDouble()).Take(count).ToList();

            int minLevel = campLevels.Min();
            int maxLevel = campLevels.Max();
            int levelRange = maxLevel - minLevel;

            // If level range is small (< 15 levels), just pick randomly
            if (levelRange < 15)
            {
                return availableCamps.OrderBy(x => Util.RandomDouble()).Take(count).ToList();
            }

            // Zone has significant level disparity - spread camps across level ranges
            // Divide the level range into brackets
            int bracketSize = Math.Max(10, levelRange / Math.Max(count, 3)); // At least 10 level brackets

            // Get currently active camp levels to avoid clustering
            var activeLevels = activeCamps
                .Where(c => c.Members != null && c.Members.Count > 0)
                .Select(c => c.Members[0].Level)
                .ToList();

            // Group available camps by level brackets
            var campsByBracket = availableCamps
                .Where(c => c.Members != null && c.Members.Count > 0)
                .GroupBy(c => (c.Members[0].Level - minLevel) / bracketSize)
                .OrderBy(g => g.Key)
                .ToList();

            var selectedCamps = new List<EchoCamp>();

            // Try to select one camp from each bracket, prioritizing brackets not already covered by active camps
            foreach (var bracket in campsByBracket)
            {
                if (selectedCamps.Count >= count)
                    break;

                var bracketCamps = bracket.ToList();

                // Check if this bracket is already represented in active camps
                int bracketMinLevel = minLevel + (bracket.Key * bracketSize);
                int bracketMaxLevel = bracketMinLevel + bracketSize;
                bool hasActiveCampInBracket = activeLevels.Any(level => level >= bracketMinLevel && level < bracketMaxLevel);

                // Prefer brackets without active camps, but still allow selection from all brackets
                if (!hasActiveCampInBracket || selectedCamps.Count < count)
                {
                    // Pick a random camp from this bracket
                    var selectedCamp = bracketCamps[Util.Random(0, bracketCamps.Count - 1)];
                    selectedCamps.Add(selectedCamp);
                }
            }

            // If we didn't get enough camps (fewer brackets than camps needed), fill remaining slots randomly
            if (selectedCamps.Count < count)
            {
                var remainingCamps = availableCamps.Except(selectedCamps).ToList();
                int needed = count - selectedCamps.Count;
                var additional = remainingCamps.OrderBy(x => Util.RandomDouble()).Take(needed).ToList();
                selectedCamps.AddRange(additional);
            }

            return selectedCamps;
        }

        /// <summary>
        /// Calculate how many camps to spawn based on current count using weighted probability
        /// </summary>
        private int CalculateCampsToSpawn(int currentActiveCount)
        {
            int campsToSpawn = 0;

            if (currentActiveCount == 0)
            {
                // No camps - always spawn at least 1
                campsToSpawn = 1;

                // 40% chance for 2nd camp
                if (Util.Random(100) < 40)
                {
                    campsToSpawn = 2;

                    // 20% chance for 3rd camp (only if 2nd is spawning)
                    if (Util.Random(100) < 20)
                    {
                        campsToSpawn = 3;
                    }
                }
            }
            else if (currentActiveCount == 1)
            {
                // Has 1 camp - 40% chance for 2nd
                if (Util.Random(100) < 40)
                {
                    campsToSpawn = 1;

                    // 20% chance for 3rd camp (only if 2nd is spawning)
                    if (Util.Random(100) < 20)
                    {
                        campsToSpawn = 2;
                    }
                }
            }
            else if (currentActiveCount == 2)
            {
                // Has 2 camps - 20% chance for 3rd
                if (Util.Random(100) < 20)
                {
                    campsToSpawn = 1;
                }
            }

            return campsToSpawn;
        }

        /// <summary>
        /// Creates and spawns echo camps in a zone
        /// </summary>
        private void CreateEchoCamps(ushort zoneId, List<EchoCamp> newCamps)
        {
            if (!_echoedCamps.ContainsKey(zoneId))
            {
                _echoedCamps[zoneId] = new List<EchoCamp>();
            }

            var spawnedCamps = new List<EchoCamp>();

            foreach (var sourceCamp in newCamps)
            {
                // Add null check for Members
                if (sourceCamp.Members == null || sourceCamp.Members.Count == 0)
                {
                    log.Error($"ExplorationManager: Camp '{sourceCamp.Name}' has no members, skipping");
                    continue;
                }

                // Recheck the level at spawn time: camp candidates can outlive a scan, and
                // every member of an active echo camp must be level 10 or higher.
                var activeMembers = sourceCamp.Members
                    .Where(mob => mob != null && mob.Level >= MINIMUM_ECHO_LEVEL && mob.IsAlive && mob.ObjectState == GameObject.eObjectState.Active && mob.CurrentZone?.ID == zoneId && !mob.IsNamed)
                    .ToList();

                if (activeMembers.Count == 0)
                {
                    log.Warn($"ExplorationManager: Camp '{sourceCamp.Name}' has no active members in zone {zoneId}, skipping");
                    continue;
                }

                var reference = activeMembers[0];
                var (minMobs, _) = GetMobCountForLevel(reference.Level);
                if (activeMembers.Count < minMobs)
                {
                    log.Warn($"ExplorationManager: Camp '{sourceCamp.Name}' only has {activeMembers.Count} active members (needs {minMobs}), skipping");
                    continue;
                }

                // Always create a fresh instance — never reuse the template from _zoneCamps.
                // Reusing the template carries stale state (ClearedBroadcastSent, completion flags, etc.)
                // across spawn cycles, causing the "Lost Soul immediately despawns" bug.
                var camp = new EchoCamp(sourceCamp.Name, activeMembers, sourceCamp.Type);
                camp.SourceCampId = sourceCamp.Id;
                camp.Effect = (EchoCampEffect)Util.Random(0, 2);

                if (!TryGetCampSpawnPosition(reference, 300, out int x, out int y, out int z))
                {
                    log.Warn($"ExplorationManager: Could not find a valid Lost Soul spawn for camp '{camp.Name}' in zone {zoneId}, skipping");
                    continue;
                }

                camp.NPC = new EchoCampNPC()
                {
                    Name = "Lost Soul",
                    Model = 822,
                    CurrentRegionID = reference.CurrentRegionID,
                    X = x,
                    Y = y,
                    Z = z,
                    Flags = GameNPC.eFlags.PEACE,
                    Level = reference.Level,
                    Camp = camp
                };

                camp.NPC.SetOwnBrain(new EchoCampNPCBrain());

                camp.NPC.Realm = BTUtils.GetRealmFromRegionId(camp.Members[0].CurrentRegionID);
                switch (camp.NPC.Realm)
                {
                    case eRealm.Albion:
                    camp.NPC.Model = 822;
                    camp.NPC.AliveModel = 48;
                    camp.NPC.Name = "Lost Soul";
                    break;
                    case eRealm.Midgard:
                    camp.NPC.Model = 822;
                    camp.NPC.AliveModel = 153;
                    camp.NPC.Name = "Lost Soul";
                    break;
                    case eRealm.Hibernia:
                    camp.NPC.Model = 822;
                    camp.NPC.AliveModel = 360;
                    camp.NPC.Name = "Lost Soul";
                    break;
                    default:
                    // FIXED: Handle invalid realm
                    log.Warn($"ExplorationManager: Camp '{camp.Name}' has invalid realm {camp.NPC.Realm}, defaulting to Albion");
                    camp.NPC.Model = 822;
                    camp.NPC.AliveModel = 48;
                    camp.NPC.Name = "Lost Soul";
                    break;
                }

                if (!camp.NPC.AddToWorld())
                {
                    log.Warn($"ExplorationManager: Failed to add Lost Soul for camp '{camp.Name}' at ({x}, {y}, {z}) in zone {zoneId}");
                    camp.NPC = null;
                    continue;
                }

                SpawnLostSoulVisual(camp.NPC);

                // Use clearer flag manipulation
                camp.NPC.Flags &= ~GameNPC.eFlags.PEACE; // Clear PEACE flag

                camp.NPC.Inventory = NGGCommandHandler.GiveCloak();
                camp.NPC.BroadcastLivingEquipmentUpdate();

                // Reset spawn time when camp is actually spawned
                camp.SpawnTime = GameLoop.GameLoopTime;
                camp.LastActivityTime = GameLoop.GameLoopTime;

                int memberCount = camp.Members.Count;
                for (int mi = 0; mi < memberCount; mi++)
                {
                    var mob = camp.Members[mi];

                    // Capture original state before any modifications.
                    // Stored in EchoCamp (not TempProperties) so it survives the mob's death.
                    camp.OriginalMobState[mob] = (mob.Size, mob.RoamingRange, mob.GuildName);

                    mob.EchoCamp = camp;
                    mob.GuildName = "Accursed Soul";
                    if (camp.Effect == EchoCampEffect.Ghost)
                        mob.Flags |= GameNPC.eFlags.GHOST;
                    if (camp.Effect == EchoCampEffect.GiantSize)
                        mob.Size = (byte)Math.Min(255, mob.Size * 2);
                    // Inject circle-walk state into the mob's brain so it ritualistically
                    // orbits the camp center while idle, regardless of mob name/type.
                    if (mob.Brain is StandardMobBrain smb)
                    {
                        if (mob.RoamingRange <= 0)
                            mob.RoamingRange = CAMP_RADIUS / 2;
                        // Evenly distribute mobs around the circle: mob i starts at (i/n) of the full rotation
                        double startAngleFraction = (double)mi / memberCount;
                        bool hasSpellEffect = camp.Effect == EchoCampEffect.SpellEffect;
                        smb.FSM.Add(new EchoCampCircleState(smb, camp, startAngleFraction, hasSpellEffect));
                        smb.FSM.SetCurrentState(eFSMStateType.ROAMING); // Force orbit immediately, skip WAKING_UP→IDLE transition
                        smb.Start(); // Always call — registration is idempotent and starts an inactive brain when needed.
                    }
                }

                // Spawn the ritualistic center object (model 3481) at the camp centroid
                if (camp.Members.Count > 0)
                {
                    var centerObj = new GameStaticItem
                    {
                        Model = 3481,
                        Name = "Echo Camp",
                        CurrentRegionID = camp.Members[0].CurrentRegionID,
                        X = camp.CenterX,
                        Y = camp.CenterY,
                        Z = camp.CenterZ,
                        Heading = 0
                    };

                    if (centerObj.AddToWorld())
                        camp.CenterObject = centerObj;
                    else
                        log.Warn($"ExplorationManager: Failed to spawn center object for camp '{camp.Name}' at ({camp.CenterX}, {camp.CenterY}, {camp.CenterZ})");
                }

                // Add to echoed camps list
                _echoedCamps[zoneId].Add(camp);
                spawnedCamps.Add(camp);

                // Create/update map marker for this echoed camp
                UpsertEchoCampMapMarker(zoneId, camp);
            }

            // Broadcast the newly created camps
            if (spawnedCamps.Count > 0)
            {
                BroadcastEchoedCamps(zoneId, spawnedCamps);
            }

            log.Info($"ExplorationManager: Zone {zoneId} now has {_echoedCamps[zoneId].Count} total echo camps ({spawnedCamps.Count} newly created)");
        }

        /// <summary>
        /// Reward players who contributed to clearing the camp (and their group members) with exploration items based on camp size
        /// </summary>
        private void RewardExplorationItemsForCamp(EchoCamp camp)
        {
            if (camp?.NPC == null || camp.Members == null)
                return;

            // Determine number of items based on camp size
            int campSize = camp.Members.Count;
            int itemCount = 1; // Default: 1 item

            if (campSize < 6)
            {
                itemCount = 1;
            }
            else if (campSize >= 6 && campSize < 12)
            {
                itemCount = 2;
            }
            else if (campSize >= 12)
            {
                itemCount = 3;
            }

            // Get all players who are eligible for rewards (contributors and their group members who are nearby)
            var nearbyPlayers = camp.NPC.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE);

            foreach (GamePlayer player in nearbyPlayers)
            {
                // Skip if player already received rewards for this camp
                if (camp.RewardedPlayers.Contains(player.InternalID))
                    continue;

                if (!IsPlayerEligibleForCamp(camp, player))
                    continue;

                // Mark player as rewarded
                camp.RewardedPlayers.Add(player.InternalID);

                // Create and give exploration items to the player
                List<ExplorationKillItem> itemsGiven = new List<ExplorationKillItem>();
                for (int i = 0; i < itemCount; i++)
                {
                    // Use a random mob from the camp to generate the exploration item
                    GameNPC randomMob = camp.Members[Util.Random(0, camp.Members.Count - 1)];
                    ExplorationKillItem explorationItem = ExplorationKillItem.CreateFromMob(randomMob);

                    if (explorationItem?.Template != null)
                    {
                        if (player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, explorationItem))
                        {
                            itemsGiven.Add(explorationItem);
                            InventoryLogging.LogInventoryAction(camp.NPC, player, eInventoryActionType.Loot, explorationItem.Template, explorationItem.Count);
                        }
                        else
                        {
                            // Inventory full - drop to ground
                            player.CreateItemOnTheGround(explorationItem);
                            player.Out.SendMessage($"Your inventory is full. {explorationItem.Name} has been placed on the ground.",
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            itemsGiven.Add(explorationItem);
                        }
                    }
                }

                // Notify player of rewards
                if (itemsGiven.Count > 0)
                {
                    if (itemsGiven.Count == 1)
                    {
                        player.Out.SendMessage($"You've been rewarded {itemsGiven[0].Name} for clearing the curse!",
                            eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        // Multiple items - show count and name of first item
                        player.Out.SendMessage($"You've been rewarded {itemsGiven.Count} {itemsGiven[0].Name} for clearing the curse!",
                            eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    }
                }
            }
        }

        /// <summary>
        /// Called directly from GameNPC.TakeDamage when the mob belongs to an echo camp.
        /// Tracks the attacking player as a contributor. No event handler overhead.
        /// </summary>
        public void NotifyCampMobTakingDamage(GameNPC mob, GameObject attacker)
        {
            if (mob.EchoCamp == null || attacker == null)
                return;

            GamePlayer contributingPlayer = attacker as GamePlayer;
            if (contributingPlayer == null && attacker is GameNPC npc && npc.Brain is IControlledBrain cb)
                contributingPlayer = cb.GetPlayerOwner();

            if (contributingPlayer != null)
            {
                var camp = mob.EchoCamp;
                if (camp != null)
                    camp.AddContributor(contributingPlayer.InternalID);
            }
        }

        /// <summary>
        /// Called directly from GameNPC.ProcessDeath when the mob belongs to an echo camp.
        /// No event handler overhead; killer is already resolved by the time ProcessDeath runs.
        /// </summary>
        public void NotifyCampMobDying(GameNPC mob, GameObject killer)
        {
            var camp = mob.EchoCamp;
            if (camp == null)
                return;

            if (log.IsDebugEnabled)
                log.Debug($"NotifyCampMobDying: {mob.Name}");

            // Atomically record the death and claim the clear sequence. EchoCamp uses
            // System.Threading.Lock here to avoid Monitor contention on combat callbacks.
            bool wasCampMember = camp.TryRecordDeathAndClaimClear(
                mob,
                killer,
                out bool weShouldHandleClear,
                out int progress,
                out int total);

            if (!wasCampMember)
                return;

            if (camp.NPC != null)
            {
                foreach (GamePlayer player in camp.NPC.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendMessage($"The curse weakens: {progress}/{total} cursed creatures are down.", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }

            if (weShouldHandleClear)
            {
                camp.UpdateActivityTime();

                ushort zoneId = GetCampZoneId(mob, camp);

                camp.ClearedBroadcastSent = true;
                BroadcastCampCleared(zoneId, camp);
                RemoveEchoCampMarkerForClearedCamp(zoneId, camp);
                SuppressCampMemberRespawnsAfterClear(camp);

                RewardExplorationItemsForCamp(camp);
                camp.NPC?.NotifyItsOver(camp.LastKiller);
            }

            // If this mob dies before reaching its home position, count it as arrived
            // so the remaining alive mobs are not blocked waiting for it.
            if (!camp.OrbitReady &&
                mob.Brain?.FSM?.GetState(eFSMStateType.ROAMING) is EchoCampCircleState cs &&
                !cs.HasArrived)
            {
                if (Interlocked.Increment(ref camp.MobsAtHome) >= camp.Members.Count)
                    camp.OrbitReady = true;
            }
        }

        public void RemoveEchoCampMarkerForClearedCamp(ushort zoneId, EchoCamp camp)
        {
            if (camp == null)
            {
                return;
            }

            RemoveEchoCampMapMarker(zoneId, camp);
        }

        private static void SuppressCampMemberRespawnsAfterClear(EchoCamp camp)
        {
            if (camp?.Members == null)
                return;

            foreach (GameNPC mob in camp.Members)
            {
                if (mob == null)
                    continue;

                mob.StopRespawnTimer();
                RestoreCampMobState(camp, mob);
            }
        }

        private static void RestoreCampMobState(EchoCamp camp, GameNPC mob)
        {
            mob.EchoCamp = null;

            if (camp.OriginalMobState.TryGetValue(mob, out var orig))
            {
                mob.Size = orig.Size;               // Size setter broadcasts SendModelAndSizeChange to clients
                mob.RoamingRange = orig.RoamingRange;
                mob.GuildName = orig.GuildName;     // GuildName setter calls ClientService.CreateObjectForPlayers
            }
            else
            {
                mob.GuildName = string.Empty;
            }

            if (camp.Effect == EchoCampEffect.Ghost)
                mob.Flags &= ~GameNPC.eFlags.GHOST; // Flags setter calls ClientService.CreateObjectForPlayers

            // Restore standard ROAMING FSM state so mob resumes normal behaviour.
            if (mob.Brain is StandardMobBrain smb)
            {
                smb.FSM.Add(new StandardMobState_ROAMING(smb));
                smb.FSM.SetCurrentState(eFSMStateType.IDLE);
                mob.StopMoving();
            }
        }

        private static ushort GetCampZoneId(GameNPC mob, EchoCamp camp)
        {
            if (mob?.CurrentZone != null)
                return mob.CurrentZone.ID;

            if (camp?.NPC?.CurrentZone != null)
                return camp.NPC.CurrentZone.ID;

            if (camp?.Members != null)
            {
                var memberZone = camp.Members
                    .FirstOrDefault(member => member?.CurrentZone != null)
                    ?.CurrentZone;
                if (memberZone != null)
                    return memberZone.ID;
            }

            return 0;
        }

        private static void GetOffsetPosition2D(
            GameNPC reference,
            int distance,
            out int x,
            out int y,
            out int z)
        {
            // Random heading
            ushort heading = (ushort)Util.Random(0, 4096);
            double radians = heading * (Math.PI * 2 / 4096.0);

            x = reference.X + (int)(Math.Cos(radians) * distance);
            y = reference.Y + (int)(Math.Sin(radians) * distance);

            // IMPORTANT: keep Z unchanged
            z = reference.Z;
        }

        private static bool TryGetCampSpawnPosition(GameNPC reference, int distance, out int x, out int y, out int z)
        {
            x = 0;
            y = 0;
            z = 0;

            if (reference?.CurrentRegion == null)
            {
                return false;
            }

            for (int attempt = 0; attempt < 8; attempt++)
            {
                GetOffsetPosition2D(reference, distance, out int candidateX, out int candidateY, out int candidateZ);
                if (TrySnapCampSpawnPosition(reference, candidateX, candidateY, candidateZ, out x, out y, out z))
                {
                    return true;
                }
            }

            return TrySnapCampSpawnPosition(reference, reference.X, reference.Y, reference.Z, out x, out y, out z);
        }

        private static bool TrySnapCampSpawnPosition(GameNPC reference, int candidateX, int candidateY, int candidateZ, out int x, out int y, out int z)
        {
            x = candidateX;
            y = candidateY;
            z = candidateZ;

            if (reference?.CurrentRegion == null)
            {
                return false;
            }

            var zone = reference.CurrentRegion.GetZone(candidateX, candidateY);
            if (zone == null)
            {
                return false;
            }

            if (!zone.IsPathfindingEnabled || !PathfindingProvider.Instance.IsAvailable)
            {
                return true;
            }

            EDtPolyFlags[] filters = PathfindingProvider.Instance.DefaultFilters;
            Vector3? closestPoint = PathfindingProvider.Instance.GetClosestPoint(zone, new(candidateX, candidateY, candidateZ), 128f, 128f, 256f, filters);
            if (!closestPoint.HasValue)
            {
                return false;
            }

            x = (int)Math.Round(closestPoint.Value.X);
            y = (int)Math.Round(closestPoint.Value.Y);
            z = (int)Math.Round(closestPoint.Value.Z);
            return true;
        }

        private void SpawnLostSoulVisual(EchoCampNPC lostSoul)
        {
            ushort model = 0;

            switch (lostSoul.Realm)
            {
                case eRealm.Albion:
                model = 1947;
                break;
                case eRealm.Midgard:
                model = 1948;
                break;
                case eRealm.Hibernia:
                model = 1952;
                break;
                default:
                return;
            }

            var visual = new GameNPC
            {
                Name = "corpse",
                Model = model,
                CurrentRegionID = lostSoul.CurrentRegionID,
                X = lostSoul.X,
                Y = lostSoul.Y,
                Z = lostSoul.Z,
                Heading = lostSoul.Heading,
                Realm = eRealm.None,
                Flags =
                    GameNPC.eFlags.CANTTARGET |
                    GameNPC.eFlags.PEACE |
                    GameNPC.eFlags.DONTSHOWNAME
            };

            visual.AddToWorld();

            // Bind lifetime to Lost Soul
            lostSoul.VisualMob = visual;
        }

        private static bool IsPlayerEligibleForCamp(EchoCamp camp, GamePlayer player)
        {
            if (camp == null || player == null)
            {
                return false;
            }

            // Snapshot contributors so we don't race with concurrent TakeDamage calls.
            HashSet<string> contributors = camp.GetContributorsSnapshot();

            if (contributors.Contains(player.InternalID))
                return true;

            if (player.Group == null)
                return false;

            foreach (GamePlayer groupMember in player.Group.GetPlayersInTheGroup())
            {
                if (contributors.Contains(groupMember.InternalID))
                    return true;
            }

            return false;
        }

        public string GetDirectionFromHeading(ushort heading)
        {
            if (heading < 0)
                heading += 4096;
            if (heading >= 3840 || heading <= 256)
                return "South";
            else if (heading > 256 && heading < 768)
                return "South West";
            else if (heading >= 768 && heading <= 1280)
                return "West";
            else if (heading > 1280 && heading < 1792)
                return "North West";
            else if (heading >= 1792 && heading <= 2304)
                return "North";
            else if (heading > 2304 && heading < 2816)
                return "North East";
            else if (heading >= 2816 && heading <= 3328)
                return "East";
            else if (heading > 3328 && heading < 3840)
                return "South East";
            return string.Empty;
        }

        public void BroadcastAllActiveCamps()
        {
            foreach (var kvp in _echoedCamps)
            {
                ushort zoneId = kvp.Key;
                var camps = kvp.Value;

                // Only broadcast camps that are not cleared and still have a live Lost Soul.
                var activeCamps = camps.Where(c =>
                    !c.IsCleared() &&
                    c.NPC != null &&
                    c.NPC.ObjectState == GameObject.eObjectState.Active).ToList();
                if (activeCamps.Count > 0)
                {
                    BroadcastEchoedCamps(zoneId, activeCamps);
                }
            }
        }

        /// <summary>
        /// Re-applies camp visual effects and orbit FSM state after a mob respawns.
        /// LoadTemplate resets Size, Flags, and GuildName from the NPC template, so we
        /// must re-apply the camp's modifications here.
        /// </summary>
        public void ReapplyEffectsOnRespawn(GameNPC mob, EchoCamp camp)
        {
            mob.GuildName = "Accursed Soul";

            if (camp.Effect == EchoCampEffect.Ghost)
                mob.Flags |= GameNPC.eFlags.GHOST;

            if (camp.Effect == EchoCampEffect.GiantSize)
            {
                // mob.Size is back to template value after LoadTemplate — double it again.
                // OriginalMobState still holds the correct pre-camp size for DespawnCamp to restore.
                mob.Size = (byte)Math.Min(255, mob.Size * 2);
            }

            // Re-apply roaming range override so the orbit state can function.
            if (camp.OriginalMobState.TryGetValue(mob, out var orig) && orig.RoamingRange <= 0)
                mob.RoamingRange = CAMP_RADIUS / 2;

            // Re-inject the orbit FSM so the mob walks back to its position on the circle.
            // The start angle is derived from the mob's index so it returns to the same slot.
            if (mob.Brain is StandardMobBrain smb)
            {
                int idx = camp.Members.IndexOf(mob);
                double startAngleFraction = idx >= 0 ? (double)idx / camp.Members.Count : 0.0;
                bool hasSpellEffect = camp.Effect == EchoCampEffect.SpellEffect;
                smb.FSM.Add(new EchoCampCircleState(smb, camp, startAngleFraction, hasSpellEffect));
                smb.FSM.SetCurrentState(eFSMStateType.ROAMING);
                smb.Start();
            }

            BroadcastCampMobRespawned(mob, camp);
        }

        private void BroadcastCampMobRespawned(GameNPC mob, EchoCamp camp)
        {
            if (mob == null || camp?.Members == null || camp.Members.Count == 0)
                return;

            int progress = camp.GetKillProgress();
            int total = camp.Members.Count;

            foreach (GamePlayer player in mob.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player.TempProperties.GetProperty<bool>("LostSoulsBroadcastDisabled", false))
                    continue;

                player.Out.SendMessage(
                    $"A cursed {mob.Name} rises again. The curse regains its hold: {progress}/{total} cursed creatures are down.",
                    eChatType.CT_Broadcast,
                    eChatLoc.CL_SystemWindow);
            }
        }

        public void BroadcastEchoedCamps(ushort zoneId, List<EchoCamp> camps)
        {
            var zone = WorldMgr.GetZone(zoneId);
            if (zone == null) return;

            var players = zone.GetPlayersOfZone();
            if (players.Count == 0) return;

            foreach (var camp in camps)
            {
                if (camp?.Members == null || camp.Members.Count == 0 || camp.NPC == null || camp.NPC.ObjectState != GameObject.eObjectState.Active)
                    continue;

                foreach (var player in players)
                {
                    // Check if player has disabled Lost Souls broadcasts
                    if (player.TempProperties.GetProperty<bool>("LostSoulsBroadcastDisabled", false))
                        continue;

                    // Check if player is in the same zone
                    if (player.CurrentZone?.ID != zoneId)
                        continue;

                    // Check if player is within broadcast radius of the camp
                    double distance = player.GetDistanceTo(camp.NPC);
                    if (distance > BROADCAST_RADIUS)
                        continue;

                    // Player is close enough - send the message based on distance
                    ushort heading = player.GetHeading(camp.NPC);
                    string direction = GetDirectionFromHeading(heading);
                    int campLevel = camp.NPC.Level;
                    string msg;

                    if (distance <= VERY_CLOSE_DISTANCE)
                    {
                        // Very close - more urgent and specific
                        msg = $"The anguished cries of a Lost Soul [{campLevel}] is heard very close to the {direction}!";
                    }
                    else if (distance <= CLOSE_DISTANCE)
                    {
                        // Close - clear and noticeable
                        msg = $"You hear the desperate wails of a Lost Soul [{campLevel}] nearby from the {direction}.";
                    }
                    else if (distance >= VERY_FAR_DISTANCE)
                    {
                        continue;
                    }
                    else
                    {
                        // Medium distance - original message
                        msg = $"You hear the cries of a Lost Soul [{campLevel}] from the {direction}";
                    }

                    player.Out.SendMessage(msg, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
                }
            }
        }

        public void BroadcastCampCleared(ushort zoneId, EchoCamp camp)
        {
            var zone = WorldMgr.GetZone(zoneId);
            if (zone == null) return;

            var players = zone.GetPlayersOfZone();
            if (players.Count == 0) return;

            if (camp?.Members == null || camp.Members.Count == 0) return;

            // Find a valid reference point (either NPC or first available mob)
            GameNPC referenceNPC = camp.NPC;
            if (referenceNPC == null || referenceNPC.ObjectState != GameObject.eObjectState.Active)
            {
                // Try to find a valid mob from the camp
                referenceNPC = camp.Members.FirstOrDefault(m => m != null && m.ObjectState == GameObject.eObjectState.Active);
            }

            if (referenceNPC == null) return; // No valid reference point

            foreach (var player in players)
            {
                // Check if player has disabled Lost Souls broadcasts
                if (player.TempProperties.GetProperty<bool>("LostSoulsBroadcastDisabled", false))
                    continue;

                // Check if player is in the same zone
                if (player.CurrentZone?.ID != zoneId)
                    continue;

                // Check if player is within broadcast radius of the camp
                double distance = player.GetDistanceTo(referenceNPC);
                if (distance > BROADCAST_RADIUS)
                    continue;

                // Player is close enough - send the message
                ushort heading = player.GetHeading(referenceNPC);
                int campLevel = camp.NPC?.Level ?? referenceNPC.Level;
                string msg = $"A Lost Soul [{campLevel}] from the {GetDirectionFromHeading(heading)} has been set free!";
                player.Out.SendMessage(msg, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
            }
        }

        public void BroadcastCampFading(ushort zoneId, EchoCamp camp)
        {
            var zone = WorldMgr.GetZone(zoneId);
            if (zone == null) return;

            var players = zone.GetPlayersOfZone();
            if (players.Count == 0) return;

            if (camp?.Members == null || camp.Members.Count == 0) return;

            // Find a valid reference point (either NPC or first available mob)
            GameNPC referenceNPC = camp.NPC;
            if (referenceNPC == null || referenceNPC.ObjectState != GameObject.eObjectState.Active)
            {
                // Try to find a valid mob from the camp
                referenceNPC = camp.Members.FirstOrDefault(m => m != null && m.ObjectState == GameObject.eObjectState.Active);
            }

            if (referenceNPC == null) return; // No valid reference point

            foreach (var player in players)
            {
                // Check if player has disabled Lost Souls broadcasts
                if (player.TempProperties.GetProperty<bool>("LostSoulsBroadcastDisabled", false))
                    continue;

                // Check if player is in the same zone
                if (player.CurrentZone?.ID != zoneId)
                    continue;

                // Check if player is within broadcast radius of the camp
                double distance = player.GetDistanceTo(referenceNPC);
                if (distance > BROADCAST_RADIUS)
                    continue;

                // Player is close enough - send the message
                ushort heading = player.GetHeading(referenceNPC);
                int campLevel = camp.NPC?.Level ?? referenceNPC.Level;
                string msg = $"You hear the echoing cries of the Lost Soul [{campLevel}] from the {GetDirectionFromHeading(heading)} fade into silence...";
                player.Out.SendMessage(msg, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
            }
        }

        public bool IsEchoed(GameNPC mob)
        {
            return mob.EchoCamp != null;
        }

        private static GameNPC GetCampReferenceNpc(EchoCamp camp)
        {
            if (camp == null) return null;

            // Prefer Lost Soul NPC position if active
            if (camp.NPC != null && camp.NPC.ObjectState == GameObject.eObjectState.Active)
                return camp.NPC;

            // Fallback to an active mob member
            if (camp.Members != null)
            {
                var member = camp.Members.FirstOrDefault(m => m != null && m.ObjectState == GameObject.eObjectState.Active);
                if (member != null) return member;

                // Last resort: first member even if inactive (coords still useful)
                member = camp.Members.FirstOrDefault(m => m != null);
                if (member != null) return member;
            }

            return null;
        }

        private void UpsertEchoCampMapMarker(ushort zoneId, EchoCamp camp)
        {
            var referenceNpc = GetCampReferenceNpc(camp);
            if (referenceNpc == null) return;

            var zone = referenceNpc.CurrentZone ?? WorldMgr.GetZone(zoneId);
            if (zone == null) return;

            string markerId = $"echocamp_{camp.Id}";
            var marker = new BTUIMapMarker
            {
                id = markerId,
                name = camp.Name,
                type = EMapMarkerType.EchoCamp.GetStringValue(),
                x = referenceNpc.X - zone.XOffset,
                y = referenceNpc.Y - zone.YOffset,
                z = referenceNpc.Z,
                zoneId = zone.ID,
                objectId = camp.NPC?.InternalID,
                metadata = new
                {
                    kind = "EchoCamp",
                    campId = camp.Id,
                    campType = camp.Type.ToString()
                },
                questId = 0,
                questStepId = 0
            };

            lock (_echoCampMapMarkersLock)
            {
                int idx = _echoCampMapMarkers.FindIndex(m => string.Equals(m.id, markerId, StringComparison.Ordinal));
                if (idx >= 0)
                    _echoCampMapMarkers[idx] = marker;
                else
                    _echoCampMapMarkers.Add(marker);
            }
        }

        private void RemoveEchoCampMapMarker(ushort zoneId, EchoCamp camp)
        {
            if (camp == null) return;

            string markerId = $"echocamp_{camp.Id}";
            lock (_echoCampMapMarkersLock)
            {
                _echoCampMapMarkers.RemoveAll(m => string.Equals(m.id, markerId, StringComparison.Ordinal));
            }

            // Push a full map refresh to all BTPlayers in the zone so the removed marker
            // disappears immediately without requiring a manual reload.
            var zone = WorldMgr.GetZone(zoneId);
            if (zone == null) return;

            foreach (GamePlayer player in zone.GetPlayersOfZone())
            {
                if (player is BTPlayer btPlayer)
                    btPlayer.WebSocket.SendAllMapObjects();
            }
        }

        public class EchoCamp
        {
            public ushort Model { get; }
            public string Name { get; }
            public List<GameNPC> Members { get; }
            public string Id { get; }
            public EchoCampNPC NPC { get; set; }
            public EchoCampType Type { get; set; }
            public EchoCampEffect Effect { get; set; } = EchoCampEffect.Ghost;

            /// <summary>
            /// Per-mob original state captured at camp spawn time.
            /// Stored here (not in TempProperties) so it survives the mob's death,
            /// which calls TempProperties.RemoveAllProperties().
            /// </summary>
            public Dictionary<GameNPC, (byte Size, int RoamingRange, string GuildName)> OriginalMobState { get; } = new();

            public int CenterX { get; }
            public int CenterY { get; }
            public int CenterZ { get; }
            public GameStaticItem CenterObject { get; set; } = null;
            private bool _completedAndAwaitingRemoval = false;
            private bool _clearedBroadcastSent = false;
            private GameObject _lastKiller = null;
            public string SourceCampId { get; set; } = null; // Id of the template camp in _zoneCamps this was spawned from
            public long LastActivityTime { get; set; }
            public long SpawnTime { get; set; }

            public bool CompletedAndAwaitingRemoval
            {
                get
                {
                    lock (_progressLock)
                        return _completedAndAwaitingRemoval;
                }
            }

            public bool ClearedBroadcastSent
            {
                get
                {
                    lock (_progressLock)
                        return _clearedBroadcastSent;
                }
                set
                {
                    lock (_progressLock)
                        _clearedBroadcastSent = value;
                }
            }

            public long LastLoggedExtension { get; set; } = 0;
            public GameObject LastKiller // Track the player who got the last kill
            {
                get
                {
                    lock (_progressLock)
                        return _lastKiller;
                }
            }

            public HashSet<string> RewardedPlayers { get; } = new HashSet<string>(); // Track players who received exploration item rewards
            private readonly HashSet<string> Contributors = new HashSet<string>(); // Track players who participated in killing camp mobs

            // Set to true once all members have reached their home position on the circle.
            // Written via Interlocked + volatile to be safe across concurrent brain ticks.
            public int MobsAtHome;       // incremented atomically per mob
            public volatile bool OrbitReady;

            // Last time any member was sent to a player. Members stay dormant while it is stale
            // (see GameNPC.IsVisibleToPlayers), so an unwatched camp costs no thinking or pathing.
            public long LastSeenByPlayerTick = long.MinValue / 2;

            /// <summary>Guards completion state and LastKiller against concurrent mob deaths.</summary>
            private readonly Lock _progressLock = new Lock();

            /// <summary>Guards Contributors against concurrent TakeDamage calls from different threads.</summary>
            private readonly Lock _contributorsLock = new Lock();

            public EchoCamp(string name, List<GameNPC> members, EchoCampType type)
            {
                Name = name;
                Members = members;
                Type = type;
                SpawnTime = GameLoop.GameLoopTime;
                LastActivityTime = GameLoop.GameLoopTime;

                // Pre-calculate centroid from member spawn positions for circle-walk
                if (members.Count > 0)
                {
                    CenterX = (int)members.Average(m => m.X);
                    CenterY = (int)members.Average(m => m.Y);
                    CenterZ = (int)members.Average(m => m.Z);
                }

                // Create a unique ID based on name and approximate location
                if (members.Count > 0)
                {
                    var center = members[0];
                    Id = $"{name}_{center.CurrentZone?.ID ?? 0}_{(int)center.X}_{(int)center.Y}";
                }
                else
                {
                    Id = $"{name}_unknown";
                }
            }

            public bool Contains(GameNPC mob)
            {
                return Members.Contains(mob);
            }

            /// <summary>
            /// Records a camp member death and claims completion for exactly one death callback.
            /// Returns true when the mob belongs to this camp; false if the mob is not a member
            /// or camp completion was already claimed.
            /// </summary>
            public bool TryRecordDeathAndClaimClear(
                GameNPC mob,
                GameObject killer,
                out bool claimedClear,
                out int progress,
                out int total)
            {
                lock (_progressLock)
                {
                    claimedClear = false;
                    progress = GetKillProgress();
                    total = Members.Count;

                    if (_completedAndAwaitingRemoval ||
                        mob == null ||
                        !Members.Contains(mob))
                    {
                        return false;
                    }

                    LastActivityTime = GameLoop.GameLoopTime;
                    _lastKiller = killer;
                    progress = GetKillProgress();

                    claimedClear = Members.Count > 0 && GetAliveCount() == 0;
                    if (claimedClear)
                        _completedAndAwaitingRemoval = true;

                    return true;
                }
            }

            public void ResetProgress()
            {
                lock (_progressLock)
                {
                    _completedAndAwaitingRemoval = false;
                    _clearedBroadcastSent = false;
                    _lastKiller = null;
                }

                UpdateActivityTime();
            }

            public int GetKillProgress()
            {
                return Members.Count - GetAliveCount();
            }

            public int GetAliveCount()
            {
                return Members.Count(member => member != null && member.IsAlive);
            }

            public bool IsCleared()
            {
                lock (_progressLock)
                {
                    return _completedAndAwaitingRemoval || (Members.Count > 0 && GetAliveCount() == 0);
                }
            }

            public bool CanRespawnMemberAsEcho()
            {
                lock (_progressLock)
                {
                    return !_completedAndAwaitingRemoval && !_clearedBroadcastSent;
                }
            }

            public void AddContributor(string playerInternalId)
            {
                if (string.IsNullOrEmpty(playerInternalId))
                    return;

                lock (_contributorsLock)
                    Contributors.Add(playerInternalId);
            }

            public HashSet<string> GetContributorsSnapshot()
            {
                lock (_contributorsLock)
                    return new HashSet<string>(Contributors);
            }

            public void MarkCompletedAwaitingRemoval()
            {
                lock (_progressLock)
                    _completedAndAwaitingRemoval = true;
            }

            public void UpdateActivityTime()
            {
                LastActivityTime = GameLoop.GameLoopTime;
            }
        }
    }

    public class EchoCampCircleState : StandardMobState
    {
        private const int CIRCLE_RADIUS = 600;
        private const int ARRIVAL_THRESHOLD_SQ = 150 * 150;
        private const ushort SPELL_EFFECT_ID = 3422;
        private const int SPELL_EFFECT_INTERVAL_MS = 6000;
        private const double ORBIT_STEP_RADIANS = Math.PI / 3.0; // 60° per step, chord ≈ 600 u, ~9.5 s walk

        private readonly EchoService.EchoCamp _camp;
        private readonly double _startAngleFraction;
        private readonly bool _hasSpellEffect;
        private long _lastEffectTime;
        private bool _onCircle;
        private double _currentAngle;

        public override eFSMStateType StateType => eFSMStateType.ROAMING;
        public bool HasArrived => _onCircle;

        public EchoCampCircleState(StandardMobBrain brain, EchoService.EchoCamp camp,
            double startAngleFraction, bool hasSpellEffect)
            : base(brain)
        {
            _camp = camp;
            _startAngleFraction = startAngleFraction;
            _hasSpellEffect = hasSpellEffect;
        }

        public override void Think()
        {
            if (_brain.HasAggro || _brain.Body.InCombat)
                return;

            long now = GameLoop.GameLoopTime;

            if (_hasSpellEffect && now - _lastEffectTime > SPELL_EFFECT_INTERVAL_MS)
            {
                _lastEffectTime = now;
                foreach (GamePlayer player in _brain.Body.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendSpellEffectAnimation(_brain.Body, _brain.Body, SPELL_EFFECT_ID, 0, false, 1);
            }

            if (_brain.Body.IsMoving)
                return;

            short speed = (short)Math.Max(50, _brain.Body.MaxSpeedBase / 3);

            if (!_onCircle)
            {
                double homeAngle = _startAngleFraction * 2.0 * Math.PI;
                float hx = _camp.CenterX + (float)(Math.Cos(homeAngle) * CIRCLE_RADIUS);
                float hy = _camp.CenterY + (float)(Math.Sin(homeAngle) * CIRCLE_RADIUS);
                float dx = _brain.Body.X - hx;
                float dy = _brain.Body.Y - hy;
                if (dx * dx + dy * dy <= ARRIVAL_THRESHOLD_SQ)
                {
                    _onCircle = true;
                    _currentAngle = homeAngle;
                    if (Interlocked.Increment(ref _camp.MobsAtHome) >= _camp.Members.Count)
                        _camp.OrbitReady = true;
                }
                else
                {
                    // Use camp center Z as the hint — good enough for the first walk since mobs start near camp.
                    _brain.Body.PathTo(NavmeshZ(_brain.Body, hx, hy, _camp.CenterZ), speed);
                }
                return;
            }

            if (!_camp.OrbitReady)
                return;

            _currentAngle += ORBIT_STEP_RADIANS;
            float ox = _camp.CenterX + (float)(Math.Cos(_currentAngle) * CIRCLE_RADIUS);
            float oy = _camp.CenterY + (float)(Math.Sin(_currentAngle) * CIRCLE_RADIUS);
            // Use the mob's current Z as the hint for subsequent steps — it's on the navmesh already,
            // and adjacent orbit steps (60° apart) are close enough in elevation for a good search seed.
            _brain.Body.PathTo(NavmeshZ(_brain.Body, ox, oy, _brain.Body.Z), speed);
        }

        /// <summary>
        /// Queries the navmesh floor at (x, y) to get the correct terrain Z for a PathTo destination.
        /// The orbit circle is flat (computed from CenterZ) but mobs may be on hills, so each
        /// orbit XY can be at a different elevation. Without this correction PathTo receives a
        /// destination that is off-mesh and returns NoPathFound, causing JumpToClosestReachableNode
        /// to teleport the mob to the wrong location — the mob never reaches its home position,
        /// _onCircle stays false, and OrbitReady is never set.
        /// XY is intentionally preserved so the arrival distance check (XY-only) remains accurate.
        /// </summary>
        private static Vector3 NavmeshZ(GameNPC body, float x, float y, float hintZ)
        {
            Zone zone = body.CurrentZone;

            if (zone == null || !zone.IsPathfindingEnabled)
                return new Vector3(x, y, hintZ);

            // Search from 512 above hintZ downward over a 1024-unit depth — covers hills and valleys.
            Vector3? floor = PathfindingProvider.Instance.GetFloorBeneath(
                zone, new Vector3(x, y, hintZ + 512f), 1024f, PathfindingProvider.Instance.DefaultFilters);

            return floor.HasValue ? new Vector3(x, y, floor.Value.Z) : new Vector3(x, y, hintZ);
        }
    }
}
