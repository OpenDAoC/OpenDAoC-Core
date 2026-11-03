using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public sealed class RvrQueueService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static RvrQueueService Instance { get; }

        static RvrQueueService()
        {
            Instance = new();
        }

        // Queue storage
        private readonly Dictionary<string, RvrQueueEntry> _queue = new();
        private readonly Lock _queueLock = new Lock();

        // Late entry window tracking
        private DateTime? _lateEntryWindowStart = null;
        private readonly Dictionary<eRealm, int> _lateEntryTeleportCounts = new();

        private const int QUEUE_POP_MIN_PER_REALM = 10;
        private const int LATE_ENTRY_REALM_CAP = 15;
        private const int LATE_ENTRY_WINDOW_MINUTES = 5;
        private const int TICK_INTERVAL_MS = 5000; // Check every 5 seconds

        private long _lastTickTime = 0;

        public override void Tick()
        {
            long currentTime = GameLoop.GameLoopTime;
            
            if (currentTime - _lastTickTime < TICK_INTERVAL_MS)
                return;

            _lastTickTime = currentTime;

            lock (_queueLock)
            {
                // Check if late entry window has expired
                if (_lateEntryWindowStart.HasValue)
                {
                    TimeSpan elapsed = DateTime.UtcNow - _lateEntryWindowStart.Value;
                    if (elapsed.TotalMinutes >= LATE_ENTRY_WINDOW_MINUTES)
                    {
                        // Window expired, reset
                        _lateEntryWindowStart = null;
                        _lateEntryTeleportCounts.Clear();
                        log.Info("[RVR-QUEUE] Late entry window expired");
                    }
                }

                // Clean up expired queue pop timers (2 minutes)
                var expiredEntries = _queue.Values
                    .Where(e => e.QueuePopTime.HasValue && 
                               (DateTime.UtcNow - e.QueuePopTime.Value).TotalMinutes > 2)
                    .ToList();

                foreach (var entry in expiredEntries)
                {
                    _queue.Remove(entry.AccountName);
                    log.Info($"[RVR-QUEUE] Removed expired queue entry for {entry.CharacterName} ({entry.AccountName})");
                }

                // Check if queue should pop
                if (!_lateEntryWindowStart.HasValue) // Only pop if not already in late entry window
                {
                    CheckAndProcessQueuePop();
                }
            }
        }

        private void CheckAndProcessQueuePop()
        {
            // Count players per realm in queue
            var realmCounts = new Dictionary<eRealm, int>
            {
                { eRealm.Albion, 0 },
                { eRealm.Midgard, 0 },
                { eRealm.Hibernia, 0 }
            };

            foreach (var entry in _queue.Values.Where(e => !e.QueuePopTime.HasValue))
            {
                if (realmCounts.ContainsKey(entry.Realm))
                    realmCounts[entry.Realm]++;
            }

            // Check if at least 2 realms have 10+ players
            int realmsReady = realmCounts.Values.Count(count => count >= QUEUE_POP_MIN_PER_REALM);

            if (realmsReady >= 2)
            {
                log.Info($"[RVR-QUEUE] Queue popping! Realm counts: Alb={realmCounts[eRealm.Albion]}, Mid={realmCounts[eRealm.Midgard]}, Hib={realmCounts[eRealm.Hibernia]}");
                TeleportQueuedPlayers();
            }
        }

        private void TeleportQueuedPlayers()
        {
            // Start late entry window
            _lateEntryWindowStart = DateTime.UtcNow;
            _lateEntryTeleportCounts.Clear();
            _lateEntryTeleportCounts[eRealm.Albion] = 0;
            _lateEntryTeleportCounts[eRealm.Midgard] = 0;
            _lateEntryTeleportCounts[eRealm.Hibernia] = 0;

            var entriesToTeleport = _queue.Values.Where(e => !e.QueuePopTime.HasValue).ToList();

            foreach (var entry in entriesToTeleport)
            {
                if (entry.Player != null && entry.Player.ObjectState == GameObject.eObjectState.Active)
                {
                    // Player is online, teleport immediately
                    TeleportPlayerToRvR(entry.Player);
                    _lateEntryTeleportCounts[entry.Realm]++;
                    _queue.Remove(entry.AccountName);
                }
                else
                {
                    // Player is offline, mark queue pop time for 2-minute window
                    entry.QueuePopTime = DateTime.UtcNow;
                    log.Info($"[RVR-QUEUE] Marked queue pop for offline player {entry.CharacterName} ({entry.AccountName})");
                }
            }

            // Broadcast message to all online players in the game
            string message = $"The RvR queue has popped! Late entry window is now active for {LATE_ENTRY_WINDOW_MINUTES} minutes.";
            foreach (GameClient client in ClientService.Instance.GetClients())
            {
                if (client?.Player != null)
                {
                    client.Player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }

            log.Info($"[RVR-QUEUE] Late entry window started. Teleported: Alb={_lateEntryTeleportCounts[eRealm.Albion]}, Mid={_lateEntryTeleportCounts[eRealm.Midgard]}, Hib={_lateEntryTeleportCounts[eRealm.Hibernia]}");
        }

        private void TeleportPlayerToRvR(GamePlayer player)
        {
            GameLocation destination = GetRvrTeleportLocation(player.Realm);
            
            if (destination != null)
            {
                player.MoveTo(destination);
                player.Out.SendMessage("You have been teleported to RvR!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                log.Info($"[RVR-QUEUE] Teleported {player.Name} to RvR");
            }
            else
            {
                log.Error($"[RVR-QUEUE] Failed to get teleport location for realm {player.Realm}");
            }
        }

        private GameLocation GetRvrTeleportLocation(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => new GameLocation("Snowdonia Alb", 1, 527608, 358918, 3083),
                eRealm.Midgard => new GameLocation("Vindsaul Faste Mid", 100, 704916, 738544, 5704),
                eRealm.Hibernia => new GameLocation("Druim Cain Hib", 200, 421788, 486493, 1824),
                _ => null
            };
        }

        public int GetFrontierPlayerCount()
        {
            int count = 0;
            foreach (GameClient client in ClientService.Instance.GetClients())
            {
                if (client?.Player?.CurrentRegion != null && client.Player.CurrentRegion.IsFrontier)
                {
                    count++;
                }
            }
            return count;
        }

        public Dictionary<eRealm, int> GetFrontierRealmCounts()
        {
            var counts = new Dictionary<eRealm, int>
            {
                { eRealm.Albion, 0 },
                { eRealm.Midgard, 0 },
                { eRealm.Hibernia, 0 }
            };

            foreach (GameClient client in ClientService.Instance.GetClients())
            {
                if (client?.Player?.CurrentRegion != null && client.Player.CurrentRegion.IsFrontier)
                {
                    if (counts.ContainsKey(client.Player.Realm))
                    {
                        counts[client.Player.Realm]++;
                    }
                }
            }

            return counts;
        }

        public bool CanJoinQueue(GamePlayer player, out string errorMessage)
        {
            errorMessage = null;

            // Check if already in queue
            lock (_queueLock)
            {
                if (_queue.ContainsKey(player.Client.Account.Name))
                {
                    errorMessage = "You are already in the RvR queue.";
                    return false;
                }
            }

            return true;
        }

        public bool AddToQueue(GamePlayer player)
        {
            lock (_queueLock)
            {
                if (_queue.ContainsKey(player.Client.Account.Name))
                    return false;

                var entry = new RvrQueueEntry
                {
                    AccountName = player.Client.Account.Name,
                    CharacterName = player.Name,
                    Realm = player.Realm,
                    JoinedTime = DateTime.UtcNow,
                    Player = player,
                    QueuePopTime = null
                };

                _queue[player.Client.Account.Name] = entry;
                log.Info($"[RVR-QUEUE] Added {player.Name} ({player.Client.Account.Name}) to queue");
                return true;
            }
        }

        public void RemoveFromQueue(string accountName)
        {
            lock (_queueLock)
            {
                if (_queue.Remove(accountName))
                {
                    log.Info($"[RVR-QUEUE] Removed {accountName} from queue");
                }
            }
        }

        public (int total, Dictionary<eRealm, int> perRealm) GetQueueStats()
        {
            lock (_queueLock)
            {
                var realmCounts = new Dictionary<eRealm, int>
                {
                    { eRealm.Albion, 0 },
                    { eRealm.Midgard, 0 },
                    { eRealm.Hibernia, 0 }
                };

                int total = 0;
                foreach (var entry in _queue.Values.Where(e => !e.QueuePopTime.HasValue))
                {
                    total++;
                    if (realmCounts.ContainsKey(entry.Realm))
                        realmCounts[entry.Realm]++;
                }

                return (total, realmCounts);
            }
        }

        public List<RvrQueueEntry> GetAllQueueEntries()
        {
            lock (_queueLock)
            {
                return _queue.Values.Where(e => !e.QueuePopTime.HasValue).OrderBy(e => e.JoinedTime).ToList();
            }
        }

        public bool IsLateEntryWindowActive()
        {
            lock (_queueLock)
            {
                if (!_lateEntryWindowStart.HasValue)
                    return false;

                TimeSpan elapsed = DateTime.UtcNow - _lateEntryWindowStart.Value;
                return elapsed.TotalMinutes < LATE_ENTRY_WINDOW_MINUTES;
            }
        }

        public int GetLateEntryTimeRemaining()
        {
            lock (_queueLock)
            {
                if (!_lateEntryWindowStart.HasValue)
                    return 0;

                TimeSpan elapsed = DateTime.UtcNow - _lateEntryWindowStart.Value;
                int remaining = LATE_ENTRY_WINDOW_MINUTES - (int)elapsed.TotalMinutes;
                return Math.Max(0, remaining);
            }
        }

        public Dictionary<eRealm, int> GetLateEntryTeleportCounts()
        {
            lock (_queueLock)
            {
                // Combine teleported counts with current frontier counts
                var frontierCounts = GetFrontierRealmCounts();
                return frontierCounts;
            }
        }

        public bool CanJoinLateEntry(GamePlayer player, out string errorMessage)
        {
            errorMessage = null;

            var frontierCounts = GetFrontierRealmCounts();
            
            if (frontierCounts.ContainsKey(player.Realm) && frontierCounts[player.Realm] >= LATE_ENTRY_REALM_CAP)
            {
                errorMessage = $"Your realm ({player.Realm}) has reached the maximum ({LATE_ENTRY_REALM_CAP} players).\\nPlease wait for the next queue cycle.";
                return false;
            }

            return true;
        }

        public void ProcessLateEntryJoin(GamePlayer player)
        {
            lock (_queueLock)
            {
                TeleportPlayerToRvR(player);
                
                if (_lateEntryTeleportCounts.ContainsKey(player.Realm))
                {
                    _lateEntryTeleportCounts[player.Realm]++;
                }
            }
        }

        public void OnPlayerLogin(GamePlayer player)
        {
            lock (_queueLock)
            {
                string accountName = player.Client.Account.Name;
                
                if (_queue.TryGetValue(accountName, out RvrQueueEntry entry))
                {
                    // Update player reference
                    entry.Player = player;

                    // Check if queue popped while offline
                    if (entry.QueuePopTime.HasValue)
                    {
                        TimeSpan elapsed = DateTime.UtcNow - entry.QueuePopTime.Value;
                        
                        if (elapsed.TotalMinutes <= 2)
                        {
                            // Still within 2-minute window, offer teleport
                            player.Out.SendMessage("The RvR queue popped while you were offline!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            player.Out.SendMessage($"You have {(int)(2 - elapsed.TotalMinutes)} minute(s) remaining to accept.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            player.Out.SendMessage("Use /rvr to teleport now.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        }
                        else
                        {
                            // Expired, remove from queue
                            _queue.Remove(accountName);
                            player.Out.SendMessage("Your RvR queue slot has expired.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                }
            }
        }

        public void OnPlayerLogout(GamePlayer player)
        {
            lock (_queueLock)
            {
                string accountName = player.Client.Account.Name;
                
                if (_queue.TryGetValue(accountName, out RvrQueueEntry entry))
                {
                    // Set player reference to null but keep entry
                    entry.Player = null;
                    log.Info($"[RVR-QUEUE] Player {player.Name} logged out, queue entry preserved");
                }
            }
        }
    }

    public class RvrQueueEntry
    {
        public string AccountName { get; set; }
        public string CharacterName { get; set; }
        public eRealm Realm { get; set; }
        public DateTime JoinedTime { get; set; }
        public GamePlayer Player { get; set; } // Null if offline
        public DateTime? QueuePopTime { get; set; } // For 2-minute timer
    }
}
