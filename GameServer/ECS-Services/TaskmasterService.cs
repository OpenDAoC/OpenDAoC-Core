using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using log4net;
using Blackthorn.GS;
using DOL.Events;

namespace DOL.GS
{
    public sealed class TaskmasterService : GameServiceBase
    {
        private const string ServiceName = "TaskmasterService";
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public static bool IsTaskmasterActive { get; private set; }
        public static Taskmaster_BT ActiveTaskmasterBt { get; private set; }
        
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
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerQuit);
        }

        private static void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GamePlayer player)
                _completedTaskPlayers.TryRemove(player, out _);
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

            // Enemies near the Taskmaster first: it is a radius lookup, while the active tasks are
            // a look through every online player (19,000 at once, most of them bots).
            var enemiesNearTaskmaster = ActiveTaskmasterBt.GetPlayersInRadius(INTEL_RADIUS)
                .Where(p => p.IsAttackable && p.Realm != ActiveTaskmasterBt.Realm)
                .ToList();

            if (!enemiesNearTaskmaster.Any()) return;

            var activeTasks = GetActiveTaskmasterQuests();
            if (!activeTasks.Any()) return;
            
            foreach (var quest in activeTasks)
            {
                var player = quest.QuestPlayer as BTPlayer;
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
                    if(enemyGroupSize < (int)quest.GroupSizeAtTaskStart) continue;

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

        /// <summary>
        /// Gets all active taskmaster quests from players
        /// </summary>
        private static List<TaskmasterQuest> GetActiveTaskmasterQuests()
        {
            var activeQuests = new List<TaskmasterQuest>();
            
            foreach (var player in ClientService.Instance.GetPlayers())
            {
                // Intel only goes to the Taskmaster's realm; QuestList copied every player's quests.
                if (player.Realm != ActiveTaskmasterBt.Realm)
                    continue;
                var taskmasterQuest = player.FindActiveQuest<TaskmasterQuest>(static q => q.CurrentTaskPoints < TaskmasterQuest.MAX_TASK_POINTS);

                if (taskmasterQuest != null)
                {
                    activeQuests.Add(taskmasterQuest);
                }
            }
            
            return activeQuests;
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

        /// <summary>
        /// False while the Taskmaster is switched off by server property or it is still
        /// before taskmaster_spawn_not_before_utc (keeps launch-week racers from farming him).
        /// </summary>
        public static bool IsSpawnAllowed(out string reason)
        {
            reason = null;
            if (!ServerProperties.Properties.TASKMASTER_ENABLED)
            {
                reason = "taskmaster_enabled is false";
                return false;
            }

            string notBefore = ServerProperties.Properties.TASKMASTER_SPAWN_NOT_BEFORE_UTC;
            if (string.IsNullOrWhiteSpace(notBefore))
                return true;

            if (!DateTime.TryParse(notBefore.Trim(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime notBeforeUtc))
            {
                // A typo must not hand out the Taskmaster early: keep him away and say why.
                reason = $"taskmaster_spawn_not_before_utc '{notBefore}' is not a valid date";
                return false;
            }

            if (DateTime.UtcNow < notBeforeUtc)
            {
                reason = $"Taskmaster may not spawn before {notBeforeUtc:yyyy-MM-dd HH:mm} UTC";
                return false;
            }

            return true;
        }

        private static string _lastBlockReason;

        private static void CheckTaskmasterSpawnConditions()
        {
            if (!IsSpawnAllowed(out string blockReason))
            {
                _allPrimariesActiveTimestamp = 0;
                if (blockReason != _lastBlockReason)
                {
                    log.Info($"Taskmaster spawn blocked: {blockReason}.");
                    _lastBlockReason = blockReason;
                }

                if (IsTaskmasterActive)
                    DespawnTaskmaster();
                return;
            }
            _lastBlockReason = null;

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
            
            DespawnTaskmaster(false);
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

            // Create contender boundary markers when Taskmaster spawns
            ContenderBoundaryMarkers.CreateBoundaryMarkers();
        }

        private static void DespawnTaskmaster(bool cancelQuests = true)
        {
            // Destroy contender boundary markers when Taskmaster despawns
            ContenderBoundaryMarkers.DestroyBoundaryMarkers();

            if (ActiveTaskmasterBt != null)
            {
                ActiveTaskmasterBt.Delete();
                ActiveTaskmasterBt = null;
            }
            IsTaskmasterActive = false;

            if (cancelQuests)
            {
                CancelAllTaskmasterQuests("The Taskmaster has departed. Your task has been cancelled.");
                // Clear all collections when taskmaster fully despawns
                _lastIntelTimestamp.Clear();
                _lastStealthWarningTimestamp.Clear();
                _completedTaskPlayers.Clear();
                log.Info("Taskmaster has been despawned and all player data cleared.");
            }
            else
            {
                // Taskmaster is just moving, notify players but keep quests active
                NotifyPlayersTaskmasterMoved();
                log.Info("Taskmaster has moved to a new location. Player tasks remain active.");
            }
        }

        private static void NotifyPlayersTaskmasterMoved()
        {
            if (ActiveTaskmasterBt == null) return;

            string realmName = ActiveTaskmasterBt.Realm switch
            {
                eRealm.Hibernia => "Hibernia",
                eRealm.Albion => "Albion",
                eRealm.Midgard => "Midgard",
                _ => "a new location"
            };

            foreach (var player in ClientService.Instance.GetPlayers().Where(p => GetPlayerTask(p) != null))
            {
                player.Out.SendMessage($"Word has reached you that the Taskmaster has relocated to {realmName}. Seek them there to report your progress or complete your assignment.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }            

        public static void CreatePlayerTask(BTPlayer player)
        {
            if (!IsTaskmasterActive || CharacterModeRules.IsRaceTo50(player)) return;
            
            // Check if player already has a taskmaster quest
            var existingQuest = player.FindActiveQuest<TaskmasterQuest>();
            if (existingQuest != null)
            {
                return;
            }

            log.Info($"Giving taskmaster quest to {player.Name}");
            // Give the taskmaster quest
            player.GiveQuest(TaskmasterQuest.TASKMASTER_QUEST_ID, false, false);
            TaskmasterQuest task = GetPlayerTask(player);
            if (task != null)
            {
                task.ResetForNewAssignment();
                player.OnQuestsChanged();
                player.Out.SendQuestListUpdate();
            }
        }

        public static TaskmasterQuest GetPlayerTask(GamePlayer player)
        {
            if (player is BTPlayer btPlayer)
            {
                return btPlayer.FindActiveQuest<TaskmasterQuest>();
            }
            return null;
        }

        public static void CompletePlayerTask(BTPlayer player, Taskmaster_BT npc)
        {
            if (CharacterModeRules.IsRaceTo50(player)) return;

            var task = GetPlayerTask(player);
            if (task == null || task.CurrentTaskPoints < TaskmasterQuest.MAX_TASK_POINTS) return;

            // Finish the quest before paying the dynamic reward. If finishing fails,
            // leave the task available for a retry without paying anything.
            if (!task.FinishQuest(npc))
            {
                log.Warn($"Could not finish taskmaster quest for {player.Name}; reward was not granted.");
                return;
            }

            // Main reward: XP equivalent to killing yellow con mobs (same level as player)
            long awardXP = GameServer.ServerRules.GetExperienceForLiving(player.Level) * ServerProperties.Properties.TASKMASTER_XP_MOB_COUNT * 30 / 100;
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
                        FrontierParticipationService.AwardTaskmasterParticipation(btPlayer, contributionGained, "group's continued efforts");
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

                    FrontierParticipationService.AwardTaskmasterParticipation(btPlayer, baseReward, "realm's continued efforts");

                    // Increment their participation count for next time
                    _completedTaskPlayers[completedPlayer] = participationCount + 1;
                }
            }

            // Add current player to the list of completed players (reset to 0 participation count)
            _completedTaskPlayers[player] = 0;
        }
        
        public static void CancelPlayerTask(BTPlayer player)
        {
            var task = GetPlayerTask(player);
            if (task != null)
            {
                task.AbortQuest();
                player.Out.SendMessage("Your current task has been cancelled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
        
        private static void CancelAllTaskmasterQuests(string message)
        {
            foreach (var player in ClientService.Instance.GetPlayers())
            {
                var task = GetPlayerTask(player);
                if (task != null)
                {
                    task.AbortQuest();
                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                
            }
        }

        public static void HandlePlayerKilled(GamePlayer killer, GamePlayer victim)
        {
            if (killer == null || victim == null || !IsTaskmasterActive || killer.Realm == victim.Realm || killer.CurrentRegionID != ActiveTaskmasterBt.CurrentRegionID) return;
            
            var playersToCredit = killer.Group != null ? killer.Group.GetPlayersInTheGroup() : new List<GamePlayer> { killer };
            
            foreach(var p in playersToCredit)
            {
                var task = GetPlayerTask(p);
                if (task != null && task.CurrentTaskPoints < TaskmasterQuest.MAX_TASK_POINTS)
                {
                    // Use effective size for the killer so recently-disbanded players
                    // cannot farm solo enemies they could not have targeted while grouped.
                    // Victim always shows real current size — enemies are never inflated.
                    int killerGroupSize = killer is BTPlayer btKiller
                        ? GroupSizeCache.GetEffectiveSize(btKiller)
                        : (killer.Group?.MemberCount ?? 1);
                    int victimGroupSize = victim.Group?.MemberCount ?? 1;
                    if(killerGroupSize > victimGroupSize) continue;
                    
                    // The quest step will handle the kill through the OnDoAction mechanism
                    // No need to manually award points here as it's handled by the quest step
                }
            }
        }

        public static void HandleNpcKilled(GamePlayer killer, GameNPC npc)
        {
            if (killer == null || npc == null || !IsTaskmasterActive || killer.CurrentRegionID != ActiveTaskmasterBt.CurrentRegionID) return;

            var playersToCredit = killer.Group != null ? killer.Group.GetPlayersInTheGroup() : new List<GamePlayer> { killer };

            foreach(var p in playersToCredit)
            {
                var task = GetPlayerTask(p);
                if (task != null && task.CurrentTaskPoints < TaskmasterQuest.MAX_TASK_POINTS)
                {
                    // The quest step will handle the kill through the OnDoAction mechanism
                    // No need to manually award points here as it's handled by the quest step
                }
            }
        }

        /// <summary>
        /// Handles lord kill rewards for all allied players within a specific radius using the existing quest step logic
        /// </summary>
        public static void HandleLordKilledInArea(EnemyKilledEventArgs killArg, List<BTPlayer> alliedPlayersInRange)
        {
            if (killArg?.Target == null || !IsTaskmasterActive || alliedPlayersInRange == null) return;

            foreach (var player in alliedPlayersInRange)
            {
                var task = GetPlayerTask(player);
                if (task != null && task.CurrentTaskPoints < TaskmasterQuest.MAX_TASK_POINTS)
                {
                    // Get the current quest step and call its HandleEnemyKilled method
                    if (task.CurrentGoal is Step_TaskmasterObjectives step)
                    {
                        step.OnKillMob(killArg);
                    }
                }
            }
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
            var activePlayerNames = new HashSet<string>();
            var activeFrontierTaskNames = new HashSet<string>();
            foreach (var player in ClientService.Instance.GetPlayers())
            {
                var task = GetPlayerTask(player);
                if (task != null)
                {
                    if (task.CurrentTaskPoints < TaskmasterQuest.MAX_TASK_POINTS)
                        activePlayerNames.Add(player.Name);

                    if (player.CurrentRegionID is >= 239 and <= 241)
                        activeFrontierTaskNames.Add(player.Name);
                }
            }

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
                if (!activeFrontierTaskNames.Contains(playerName))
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
