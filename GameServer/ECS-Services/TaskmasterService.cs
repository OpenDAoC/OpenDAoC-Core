using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using log4net;

namespace DOL.GS
{
    public sealed class TaskmasterService : GameServiceBase
    {
        private const string ServiceName = "TaskmasterService";
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public static bool IsTaskmasterActive { get; private set; }
        public static Taskmaster_BT ActiveTaskmasterBt { get; private set; }

        private static readonly ConcurrentDictionary<GamePlayer, PlayerTask> _playerTasks = new ConcurrentDictionary<GamePlayer, PlayerTask>();
        
        private static long _lastTick;
        private static readonly long _tickInterval = 30 * 1000; // 30 seconds for more responsive intel
    
        private static long _lastStealthTick;
        private static readonly long _stealthTickInterval = STEALTH_CHECK_INTERVAL_MS; // 3 seconds for stealth detection
        
        private static long _allPrimariesActiveTimestamp;
        private const long RESPAWN_DELAY_MS = 30 * 1000;
        //private const long RESPAWN_DELAY_MS = 15 * 60 * 1000;
        
        public static long RespawnDelayMs => RESPAWN_DELAY_MS;
        public static long AllPrimariesActiveTimestamp
        {
            get => _allPrimariesActiveTimestamp;
            set => _allPrimariesActiveTimestamp = value;
        }

        // Area Intel
        private static readonly ConcurrentDictionary<string, long> _lastIntelTimestamp = new ConcurrentDictionary<string, long>();
        private const int INTEL_RADIUS = 5000;
        private const long INTEL_FREQUENCY_MS = 60 * 1000; // 1 minute

        // Stealth Detection
        private static readonly ConcurrentDictionary<string, long> _lastStealthWarningTimestamp = new ConcurrentDictionary<string, long>();
        private const int STEALTH_DETECTION_RADIUS = 500; // Players can see stealthed players within this radius
        private const int STEALTH_WARNING_RADIUS = 1500; // Stealthed players get warnings within this radius
        private const long STEALTH_WARNING_FREQUENCY_MS = 30 * 1000; // 30 seconds between warnings
        private const long STEALTH_CHECK_INTERVAL_MS = 3 * 1000; // Check every 3 seconds for more responsive updates

        // Timestamp cleanup
        private static long _lastTimestampCleanup;
        private static readonly long _timestampCleanupInterval = 5 * 60 * 1000; // Cleanup every 5 minutes
        private const long TIMESTAMP_EXPIRY_MS = 15 * 60 * 1000; // 15 minutes

        // Player participation cleanup
        private static long _lastParticipationCleanup;
        private static readonly long _participationCleanupInterval = 10 * 60 * 1000; // Cleanup every 2 minutes

        // Passive Rewards
        private static readonly ConcurrentDictionary<GamePlayer, int> _completedTaskPlayers = new ConcurrentDictionary<GamePlayer, int>();

        public static TaskmasterService Instance { get; }

        static TaskmasterService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            long currentTime = GameLoop.GameLoopTime;

            try
            {
                // Main tick - every 30 seconds
                if (_lastTick + _tickInterval <= currentTime)
                {
                    _lastTick = currentTime;
                    CheckTaskmasterSpawnConditions();
                    if (IsTaskmasterActive)
                    {
                        ProvideAreaIntel();
                    }
                }

                // Stealth detection tick - every 3 seconds
                if (_lastStealthTick + _stealthTickInterval <= currentTime)
                {
                    _lastStealthTick = currentTime;
                    if (IsTaskmasterActive)
                    {
                        HandleStealthDetection();
                    }
                }

                // Participation cleanup tick
                if (_lastParticipationCleanup + _participationCleanupInterval <= currentTime)
                {
                    _lastParticipationCleanup = currentTime;
                    CleanupNonParticipatingPlayers();
                }
            } catch (Exception ex)
            {
                log.Error("Error in TaskmasterService tick", ex);
            }
        }

        private static void ProvideAreaIntel()
        {
            if (ActiveTaskmasterBt == null) return;

            var activeTasks = _playerTasks.Values.Where(t => t.CurrentPoints > 0 && !t.IsCompleted).ToList();
            if (!activeTasks.Any()) return;

            var enemiesNearTaskmaster = ActiveTaskmasterBt.GetPlayersInRadius(INTEL_RADIUS)
                .Where(p => p.IsAttackable && p.Realm != ActiveTaskmasterBt.Realm)
                .ToList();

            if (!enemiesNearTaskmaster.Any()) return;
            
            foreach (var task in activeTasks)
            {
                var player = task.Player as BTPlayer;
                if (player == null || player.Realm != ActiveTaskmasterBt.Realm) continue;

                if (_lastIntelTimestamp.TryGetValue(player.Name, out var lastIntel) && GameLoop.GameLoopTime - lastIntel < INTEL_FREQUENCY_MS) continue;
                
                // Filter out the current player from the enemy list and only include other players
                var otherEnemiesNearTaskmaster = enemiesNearTaskmaster
                    .Where(enemy => enemy != player) // Exclude the player themselves
                    .ToList();

                // Don't send intel if the player is the only one near the taskmaster
                if (!otherEnemiesNearTaskmaster.Any()) continue;
                
                var sightedGroups = new HashSet<Group>();
                var loneEnemies = new List<GamePlayer>();

                foreach(var enemy in otherEnemiesNearTaskmaster)
                {
                    if (enemy.Realm == player.Realm) continue;

                    int enemyGroupSize = enemy.Group?.MemberCount ?? 1;
                    if(enemyGroupSize < (int)task.GroupSizeAtTaskStart) continue;

                    if (enemy.Group != null)
                    {
                        if (!sightedGroups.Contains(enemy.Group))
                        {
                            sightedGroups.Add(enemy.Group);
                            string sizeDescription = GetGroupSizeDescription(TaskGroupSize.Large); // default to large
                            var groupSize = GetGroupSize(enemy.Group.Leader);
                            sizeDescription = GetGroupSizeDescription(groupSize);
                            player.Out.SendMessage($"Intel: {sizeDescription} has been sighted in the taskmaster area!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    else
                    {
                        loneEnemies.Add(enemy);
                        player.Out.SendMessage($"Intel: A lone enemy has been sighted in the taskmaster area!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }

                if(sightedGroups.Any() || loneEnemies.Any())
                    _lastIntelTimestamp[player.Name] = GameLoop.GameLoopTime;
            }
        }
        
        private static void HandleStealthDetection()
        {
            if (ActiveTaskmasterBt == null) return;

            var allPlayersNearTaskmaster = ActiveTaskmasterBt.GetPlayersInRadius(STEALTH_WARNING_RADIUS);
            if (!allPlayersNearTaskmaster.Any()) return;

            var stealthedPlayers = allPlayersNearTaskmaster.Where(p => p.IsStealthed).ToList();
            var nonStealthedPlayers = allPlayersNearTaskmaster.Where(p => !p.IsStealthed).ToList();

            // Send warnings to stealthed players
            foreach (var stealthedPlayer in stealthedPlayers)
            {
                var distanceToTaskmaster = stealthedPlayer.GetDistanceTo(ActiveTaskmasterBt);
                
                if (_lastStealthWarningTimestamp.TryGetValue(stealthedPlayer.Name, out var lastWarning) && 
                    GameLoop.GameLoopTime - lastWarning < STEALTH_WARNING_FREQUENCY_MS) 
                    continue;

                if (distanceToTaskmaster <= STEALTH_DETECTION_RADIUS)
                {
                    // Player is in detection radius - they are visible
                    stealthedPlayer.Out.SendMessage("The Taskmaster's presence reveals your stealth! You are visible to all nearby players.", 
                        eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    _lastStealthWarningTimestamp[stealthedPlayer.Name] = GameLoop.GameLoopTime;
                }
                else if (distanceToTaskmaster <= STEALTH_WARNING_RADIUS)
                {
                    // Player is in warning radius - warn them
                    stealthedPlayer.Out.SendMessage("You sense the Taskmaster's presence nearby. Your stealth will be compromised if you get closer.", 
                        eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    _lastStealthWarningTimestamp[stealthedPlayer.Name] = GameLoop.GameLoopTime;
                }
            }
        }
        
        /// <summary>
        /// Check if a player is within the taskmaster's stealth detection radius
        /// </summary>
        /// <param name="player">The player to check</param>
        /// <returns>True if the player is within the detection radius</returns>
        public static bool IsPlayerInTaskmasterDetectionRadius(GamePlayer player)
        {
            if (!IsTaskmasterActive || ActiveTaskmasterBt == null) return false;
            return player.GetDistanceTo(ActiveTaskmasterBt) <= STEALTH_DETECTION_RADIUS;
        }
        
        /// <summary>
        /// Check if a player is within the taskmaster's stealth warning radius
        /// </summary>
        /// <param name="player">The player to check</param>
        /// <returns>True if the player is within the warning radius</returns>
        public static bool IsPlayerInTaskmasterWarningRadius(GamePlayer player)
        {
            if (!IsTaskmasterActive || ActiveTaskmasterBt == null) return false;
            return player.GetDistanceTo(ActiveTaskmasterBt) <= STEALTH_WARNING_RADIUS;
        }
        
        private static string GetGroupSizeDescription(TaskGroupSize size)
        {
            return size switch
            {
                TaskGroupSize.Solo => "a lone figure",
                TaskGroupSize.Small => "a small group",
                TaskGroupSize.Medium => "a medium sized group",
                TaskGroupSize.Large => "a large group",
                _ => "figures"
            };
        }

        private static void CheckTaskmasterSpawnConditions()
        {
            bool allPrimariesActive = FrontierPortalService.AlbPrimaryActive && 
                                      FrontierPortalService.MidPrimaryActive && 
                                      FrontierPortalService.HibPrimaryActive;

            if (!allPrimariesActive)
            {
                // One or more primary zones are inactive.
                _allPrimariesActiveTimestamp = 0; // Reset timer.
                if (IsTaskmasterActive)
                {
                    log.Info("A primary zone has become inactive. Despawning Taskmaster.");
                    DespawnTaskmaster();
                }
                return;
            }
            
            log.Info($"Active check: Albion Primary: {FrontierPortalService.AlbPrimaryActive}, " +
                     $"Midgard Primary: {FrontierPortalService.MidPrimaryActive}, " +
                     $"Hibernia Primary: {FrontierPortalService.HibPrimaryActive}");
            log.Info($"IsTaskmasterActive: {IsTaskmasterActive}, ActiveTaskmasterBt: {ActiveTaskmasterBt?.Name ?? "None"}");

            // From here, all primary zones are active.
            if (!IsTaskmasterActive)
            {
                // Taskmaster is not active, check if we should spawn him.
                if (_allPrimariesActiveTimestamp == 0)
                {
                    // First tick we've noticed that all primary zones are active. Start the timer.
                    _allPrimariesActiveTimestamp = GameLoop.GameLoopTime;
                    log.Info("All primary zones are active. Taskmaster will be considered for spawn in 15 minutes.");
                    return;
                }

                if (GameLoop.GameLoopTime - _allPrimariesActiveTimestamp < RESPAWN_DELAY_MS)
                {
                    // Still waiting for the 15-minute delay.
                    return;
                }
                log.Info("15 minute delay has passed. Checking keep ownership to spawn Taskmaster.");
            }
            
            // Conditions are met to check for keep ownership and potentially spawn/move the taskmaster.
            var realmKeepCounts = new Dictionary<eRealm, int> { { eRealm.Albion, 0 }, { eRealm.Midgard, 0 }, { eRealm.Hibernia, 0 } };

            foreach (var keep in GameServer.KeepManager.GetAllKeeps())
            {
                if (keep.Realm != eRealm.None && keep.Realm <= eRealm.Hibernia && keep.CurrentZone is {IsOF: true})
                {
                    realmKeepCounts[keep.Realm]++;
                }
            }

            int maxKeeps = realmKeepCounts.Values.Max();
            Console.WriteLine($"keep check: {realmKeepCounts[eRealm.Albion]} Albion, {realmKeepCounts[eRealm.Midgard]} Midgard, {realmKeepCounts[eRealm.Hibernia]} Hibernia. Max: {maxKeeps}");
            if (maxKeeps == 0)
            {
                if (IsTaskmasterActive)
                {
                    log.Info("No realm owns any keeps. Despawning Taskmaster.");
                    DespawnTaskmaster();
                }
                return;
            }

            var realmsWithMaxKeeps = realmKeepCounts.Where(kvp => kvp.Value == maxKeeps).Select(kvp => kvp.Key).ToList();
            eRealm targetRealm;
            
            if (realmsWithMaxKeeps.Count == 1)
            {
                targetRealm = realmsWithMaxKeeps.First();
            }
            else
            {
                // Multiple realms tied for max keeps - use total ownership time to break the tie
                log.Info($"Tie detected between {string.Join(", ", realmsWithMaxKeeps)} with {maxKeeps} keeps each. Using ownership time to break tie.");
                
                var realmOwnershipTimes = new Dictionary<eRealm, TimeSpan>();
                DateTime currentTime = DateTime.UtcNow;
                
                foreach (var realm in realmsWithMaxKeeps)
                {
                    TimeSpan totalOwnershipTime = TimeSpan.Zero;
                    
                    // Calculate total ownership time for all keeps owned by this realm
                    foreach (var keep in GameServer.KeepManager.GetAllKeeps())
                    {
                        if (keep.Realm == realm && keep.CurrentZone is {IsOF: true} && keep.CapturedTime != DateTime.MinValue)
                        {
                            TimeSpan ownershipDuration = currentTime - keep.CapturedTime;
                            totalOwnershipTime = totalOwnershipTime.Add(ownershipDuration);
                        }
                    }
                    
                    realmOwnershipTimes[realm] =  totalOwnershipTime;
                    log.Info($"{realm} total ownership time: {totalOwnershipTime.TotalMinutes:F0} minutes");
                }
                
                // Select the realm with the most total ownership time
                targetRealm = realmOwnershipTimes.OrderByDescending(kvp => kvp.Value).First().Key;
                log.Info($"{targetRealm} wins tie-breaker with {realmOwnershipTimes[targetRealm].TotalMinutes:F0} minutes of total ownership time");
            }

            if (IsTaskmasterActive && ActiveTaskmasterBt != null && ActiveTaskmasterBt.Realm == targetRealm) return;
            
            DespawnTaskmaster();
            SpawnTaskmaster(targetRealm);
        }

        private static void SpawnTaskmaster(eRealm realm)
        {
            if (IsTaskmasterActive) return;

            int x = 0, y = 0, z = 0;
            ushort regionId = 0;
            ushort heading = 0;
            string name = "Taskmaster";

            switch (realm)
            {
                case eRealm.Albion: // Hadrian's Wall
                    x = 629838; y = 341781; z = 4189; regionId = 239; heading = 1443;
                    break;
                case eRealm.Midgard: // Odin's Gate
                    x = 643190; y = 599576; z = 6609; regionId = 240; heading = 3486;
                    break;
                case eRealm.Hibernia: // Emain Macha
                    x = 440335; y = 337724; z = 3960; regionId = 241; heading = 334;
                    break;
            }

            if (regionId == 0) return;

            var taskmaster = new Taskmaster_BT
            {
                X = x, Y = y, Z = z,
                CurrentRegionID = regionId,
                Realm = realm,
                Name = name,
                Heading = heading,
                GuildName = (realm == eRealm._FirstPlayerRealm) ? "Albion Expeditionary Force" : (realm == eRealm._LastPlayerRealm) ? "Hibernia Expeditionary Force" : $"{realm} Expeditionary Force",
                Level = 50
            };
            taskmaster.AddToWorld();
            
            ActiveTaskmasterBt = taskmaster;
            IsTaskmasterActive = true;
            _lastStealthTick = GameLoop.GameLoopTime; // Initialize stealth tick timing
            log.Info($"Taskmaster spawned for {realm} in region {regionId}.");
        }

        private static void DespawnTaskmaster()
        {
            if (ActiveTaskmasterBt != null)
            {
                ActiveTaskmasterBt.Delete();
                ActiveTaskmasterBt = null;
            }
            IsTaskmasterActive = false;
            CancelAllTasks("The Taskmaster has departed. Your task has been cancelled.");

            // Clear all collections when taskmaster despawns
            _lastIntelTimestamp.Clear();
            _lastStealthWarningTimestamp.Clear();
            _completedTaskPlayers.Clear();

            log.Info("Taskmaster has been despawned and all player data cleared.");
        }

        public static void CreatePlayerTask(BTPlayer player)
        {
            if (!IsTaskmasterActive) return;
            if (_playerTasks.ContainsKey(player)) return;

            TaskGroupSize groupSize = GetGroupSize(player);
            PlayerTask newTask = new PlayerTask(player, ActiveTaskmasterBt.Realm, groupSize);
            _playerTasks[player] = newTask;
            player.Out.SendMessage($"A new task has been assigned. You must earn {PlayerTask.MaxPoints} points.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static PlayerTask GetPlayerTask(GamePlayer player)
        {
            _playerTasks.TryGetValue(player, out var task);
            return task;
        }

        public static void CompletePlayerTask(BTPlayer player, Taskmaster_BT npc)
        {
             if (!_playerTasks.TryGetValue(player, out var task) || !task.IsCompleted) return;

            // Main reward: XP equivalent to killing yellow con mobs (same level as player)
            long awardXP = GameServer.ServerRules.GetExperienceForLiving(player.Level) * ServerProperties.Properties.TASKMASTER_XP_MOB_COUNT;
            long awardRP = ServerProperties.Properties.FRONTIER_PARTICIPATION_RP_REWARD * 2;
            
            if(awardXP > 0) player.GainExperience(eXPSource.Task, awardXP, false);
            if(awardRP > 0) player.GainRealmPoints(awardRP, false);

            player.Out.SendMessage($"For completing your task, you are awarded with bonus experience and {awardRP} Realm Points!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            
            // Passive reward for other players with diminishing returns
            var playerGroup = player.Group;
            foreach (var (completedPlayer, participationCount) in _completedTaskPlayers.ToList())
            {
                if (completedPlayer is not BTPlayer btPlayer) continue;

                if(!btPlayer.Client.IsPlaying || btPlayer.Realm != player.Realm || btPlayer.FrontierParticipant == null) continue;
                
                //groups get fractional benefit
                if (playerGroup != null && playerGroup.IsInTheGroup(completedPlayer))
                {
                    int contributionGained = 25 / playerGroup.MemberCount;
                    if (contributionGained > 0)
                    {
                        btPlayer.FrontierParticipant.TotalEffort = Math.Min(100, btPlayer.FrontierParticipant.TotalEffort + contributionGained);
                        btPlayer.Out.SendMessage($"Your group's continued efforts have granted you {contributionGained} contribution points.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
                else if (btPlayer.FrontierParticipant != null)
                {
                    // Skip if they've reached the maximum participation count and would get 0 reward
                    int baseReward = GetDiminishingReward(participationCount);
                    if (baseReward == 0)
                    {
                        _completedTaskPlayers.TryRemove(completedPlayer, out _);
                        continue;
                    }
                    
                    btPlayer.FrontierParticipant.TotalEffort = Math.Min(100, btPlayer.FrontierParticipant.TotalEffort + baseReward);
                    btPlayer.Out.SendMessage($"Your realm's continued efforts have granted you {baseReward} contribution points.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    // Increment their participation count for next time
                    _completedTaskPlayers[completedPlayer] = participationCount + 1;
                }
            }

            // Add current player to the list of completed players (reset to 0 participation count)
            _completedTaskPlayers[player] = 0;

            // Remove the task
            _playerTasks.Remove(player, out var playerTask);
        }
        
        public static void CancelPlayerTask(BTPlayer player)
        {
            if (_playerTasks.Remove(player, out var playerTask))
            {
                player.Out.SendMessage("Your current task has been cancelled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
        
        private static void CancelAllTasks(string message)
        {
            foreach(var task in _playerTasks.Values)
            {
                if (task.Player != null && task.Player.Client.IsPlaying)
                {
                    (task.Player as BTPlayer)?.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }
            _playerTasks.Clear();
        }

        public static void HandlePlayerKilled(GamePlayer killer, GamePlayer victim)
        {
            if (killer == null || victim == null || !IsTaskmasterActive || killer.Realm == victim.Realm || killer.CurrentRegionID != ActiveTaskmasterBt.CurrentRegionID) return;
            
            var playersToCredit = killer.Group != null ? killer.Group.GetPlayersInTheGroup() : new List<GamePlayer> { killer };
            
            foreach(var p in playersToCredit)
            {
                 if (_playerTasks.TryGetValue(p, out var task) && !task.IsCompleted)
                 {
                    int killerGroupSize = killer.Group?.MemberCount ?? 1;
                    int victimGroupSize = victim.Group?.MemberCount ?? 1;
                    if(killerGroupSize > victimGroupSize) continue;
                    AwardPointsForAction(p as BTPlayer, task, "Player");
                 }
            }
        }

        public static void HandleNpcKilled(GamePlayer killer, GameNPC npc)
        {
            if (killer == null || npc == null || !IsTaskmasterActive || killer.CurrentRegionID != ActiveTaskmasterBt.CurrentRegionID) return;
            
            var playersToCredit = killer.Group != null ? killer.Group.GetPlayersInTheGroup() : new List<GamePlayer> { killer };

            foreach(var p in playersToCredit)
            {
                 if (_playerTasks.TryGetValue(p, out var task) && !task.IsCompleted)
                 {
                    string killType = "";
                    if (npc is GuardLord) killType = "KeepLord";
                    else if (npc is GameKeepGuard) killType = "Guard";
                    else if(npc.IsNamed) killType = "Named";
                    else killType = "Mob";
                    
                    if(!string.IsNullOrEmpty(killType))
                        AwardPointsForAction(p as BTPlayer, task, killType, npc.Level);
                 }
            }
        }
        
        private static void AwardPointsForAction(BTPlayer player, PlayerTask task, string type, int level = 0)
        {
            if (player == null || task.IsCompleted) return;

            int points = 0;
            string message = "";
            bool useThreshold = false;

            switch (task.GroupSizeAtTaskStart)
            {
                case TaskGroupSize.Solo:
                    if (type == "Player") { points = 50; message = "You have defeated a worthy foe and earned {0}/{1} taskpoints!"; }
                    else if (type == "Guard") { points = 50; message = "You have slain an enemy guard and earned {0}/{1} taskpoints!"; }
                    else if (type == "Mob" && level >= 45) { useThreshold = true; }
                    else if (type == "Named" && level >= 45 && level < 55) { points = 25; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (type == "Named" && level >= 55 && level < 60) { points = 50; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (type == "Named" && level >= 60) { points = 100; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (type == "KeepLord") { points = 100; message = "You have conquered the keep, return to the taskmaster to collect your reward!"; }
                    break;
                case TaskGroupSize.Small:
                    if (type == "Player") { points = 50; message = "You have defeated a worthy foe and earned {0}/{1} taskpoints!"; }
                    else if (type == "Guard") { points = 25; message = "You have slain an enemy guard and earned {0}/{1} taskpoints!"; }
                    else if (type == "Mob" && level >= 50) { useThreshold = true; }
                    else if (type == "Named" && level >= 55 && level < 60) { points = 25; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (type == "Named" && level >= 60) { points = 50; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (type == "KeepLord") { points = 100; message = "You have conquered the keep, return to the taskmaster to collect your reward!"; }
                    break;
                case TaskGroupSize.Medium:
                    if (type == "Player") { points = 50; message = "You have defeated a worthy foe and earned {0}/{1} taskpoints!"; }
                    else if (type == "Guard") { points = 10; message = "You have slain an enemy guard and earned {0}/{1} taskpoints!"; }
                    else if (type == "Mob" && level >= 55) { useThreshold = true; }
                    else if (type == "Named" && level >= 60) { points = 25; message = "You have slain a mighty beast and earned {0}/{1} taskpoints!"; }
                    else if (type == "KeepLord") { points = 100; message = "You have conquered the keep, return to the taskmaster to collect your reward!"; }
                    break;
                case TaskGroupSize.Large:
                    if (type == "Player") { points = 50; message = "You have defeated a worthy foe and earned {0}/{1} taskpoints!"; }
                    else if (type == "Guard") { points = 5; message = "You have slain an enemy guard and earned {0}/{1} taskpoints!"; }
                    else if (type == "Mob" && level >= 55) { useThreshold = true; }
                    else if (type == "KeepLord") { points = 100; message = "You have conquered the keep, return to the taskmaster to collect your reward!"; }
                    break;
            }

            if (useThreshold) HandleThresholdKill(player, task);
            else if (points > 0) task.AddPoints(points, message);
        }

        private static void HandleThresholdKill(BTPlayer player, PlayerTask task)
        {
            TaskKillType killType;
            int threshold;
            int points = 50;
            string message = "You have fulfilled a part of your task and earned {0}/{1} taskpoints!";

            switch (task.GroupSizeAtTaskStart)
            {
                case TaskGroupSize.Solo: killType = TaskKillType.Mob45Solo; threshold = 25; break;
                case TaskGroupSize.Small: killType = TaskKillType.Mob50Small; threshold = 50; break;
                case TaskGroupSize.Medium: killType = TaskKillType.Mob55Medium; threshold = 75; break;
                case TaskGroupSize.Large: killType = TaskKillType.Mob55Large; threshold = 100; break;
                default: return;
            }
            task.IncrementKillCount(killType, threshold, points, message);
        }

        public static TaskGroupSize GetGroupSize(GamePlayer player)
        {
            int count = player.Group?.MemberCount ?? 1;
            if (count == 1) return TaskGroupSize.Solo;
            if (count <= 3) return TaskGroupSize.Small;
            if (count <= 5) return TaskGroupSize.Medium;
            return TaskGroupSize.Large;
        }

        private static int GetDiminishingReward(int participationCount)
        {
            return participationCount switch
            {
                0 => 25,  // First bonus after completing their own task
                1 => 12,
                2 => 6,
                3 => 3,
                4 => 2,
                5 => 1,
                _ => 0    // No passive reward after 6 until they complete another task
            };
        }

        /// <summary>
        /// Removes players from collections who are no longer participating in the taskmaster system.
        /// This includes players who are offline, have no active task, and would receive 0 passive rewards.
        /// </summary>
        private static void CleanupNonParticipatingPlayers()
        {
            int removedPlayers = 0;

            // Clean up completed task players who no longer participate
            // Clean up completed task players who no longer participate
            foreach (var (player, participationCount) in _completedTaskPlayers.ToList())
            {
                if (player is not BTPlayer btPlayer || 
                    !btPlayer.Client.IsPlaying || 
                    GetDiminishingReward(participationCount) <= 0 || 
                    btPlayer.FrontierParticipant == null)
                {
                    _completedTaskPlayers.TryRemove(player, out _);
                    removedPlayers++;
                }
            }

            // Collect active player names with ongoing tasks
            var activePlayerNames = _playerTasks.Values
                .Where(task => task.Player != null && !task.IsCompleted)
                .Select(task => task.Player.Name)
                .ToHashSet();

            // Clean up intel timestamps for inactive players
            foreach (var playerName in _lastIntelTimestamp.Keys.ToList())
            {
                if (!activePlayerNames.Contains(playerName))
                {
                    _lastIntelTimestamp.TryRemove(playerName, out _);
                    removedPlayers++;
                }
            }

            // Clean up stealth warning timestamps for offline or non-frontier players
            foreach (var playerName in _lastStealthWarningTimestamp.Keys.ToList())
            {
                if (!_playerTasks.Values.Any(task =>
                        task.Player?.Name == playerName &&
                        task.Player is BTPlayer btPlayer &&
                        btPlayer.Client.IsPlaying &&
                        btPlayer.CurrentRegionID is >= 239 and <= 241))
                {
                    _lastStealthWarningTimestamp.TryRemove(playerName, out _);
                    removedPlayers++;
                }
            }

            if (removedPlayers > 0)
            {
                log.Debug($"TaskmasterService cleanup removed {removedPlayers} non-participating player references");
            }
        }
    }
}
