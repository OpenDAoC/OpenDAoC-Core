using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Sole owner of the shared contender hunt state: the join queue, the active bounties and the cooldown maps.
    /// The queue and bounty lists are lock-guarded; the cooldown maps are not, as before the split.
    /// </summary>
    public static class ContenderHuntState
    {
        private static readonly List<GamePlayer> _queuedPlayers = new(); // Unified queue - all classes join here
        private static readonly List<ContenderBounty> _bounties = new(); // Unified bounties - includes all classes

        private static readonly ConcurrentDictionary<string, long> _playersOnCooldown = new(); // Key: Character InternalID (database ID - persists across sessions)
        private static readonly Dictionary<GamePlayer, long> _hunterMessagingCooldowns = new();
        private static readonly Dictionary<GamePlayer, long> _outOfBoundsMessagingCooldowns = new();

        // Thread safety locks - protects collections from concurrent access between Tick() and external calls
        private static readonly Lock _queueLock = new();
        private static readonly Lock _bountyLock = new();

        // ============= QUEUE =============

        public static List<GamePlayer> SnapshotQueue()
        {
            lock (_queueLock)
            {
                return new List<GamePlayer>(_queuedPlayers);
            }
        }

        public static int QueuedCount()
        {
            lock (_queueLock)
            {
                return _queuedPlayers.Count;
            }
        }

        public static bool IsPlayerQueued(GamePlayer player)
        {
            lock (_queueLock)
            {
                return _queuedPlayers.Contains(player);
            }
        }

        /// <summary>
        /// Adds a player to the queue. Returns false when they were already queued.
        /// </summary>
        public static bool EnqueuePlayer(GamePlayer player)
        {
            lock (_queueLock)
            {
                if (_queuedPlayers.Contains(player))
                    return false;

                _queuedPlayers.Add(player);
                return true;
            }
        }

        public static bool DequeuePlayer(GamePlayer player)
        {
            lock (_queueLock)
            {
                return _queuedPlayers.Remove(player);
            }
        }

        /// <summary>
        /// Takes the whole queue and empties it in one step.
        /// </summary>
        public static List<GamePlayer> DrainQueue()
        {
            lock (_queueLock)
            {
                var snapshot = new List<GamePlayer>(_queuedPlayers);
                _queuedPlayers.Clear();
                return snapshot;
            }
        }

        public static void ClearQueue()
        {
            lock (_queueLock)
            {
                _queuedPlayers.Clear();
            }
        }

        /// <summary>
        /// Removes every queued player matching the predicate and returns them.
        /// </summary>
        public static List<GamePlayer> RemoveQueuedWhere(Predicate<GamePlayer> match)
        {
            lock (_queueLock)
            {
                var removed = _queuedPlayers.Where(p => match(p)).ToList();

                foreach (var player in removed)
                    _queuedPlayers.Remove(player);

                return removed;
            }
        }

        // ============= BOUNTIES =============

        public static void AddBounty(ContenderBounty bounty)
        {
            lock (_bountyLock)
            {
                _bounties.Add(bounty);
            }
        }

        /// <summary>
        /// Removes a unit and returns the units that were hunting it.
        /// </summary>
        public static List<ContenderBounty> RemoveBounty(ContenderBounty unit)
        {
            lock (_bountyLock)
            {
                _bounties.Remove(unit);
                return _bounties.Where(b => b.PreyUnit == unit).ToList();
            }
        }

        public static void RemoveBountiesWhere(Predicate<ContenderBounty> match)
        {
            lock (_bountyLock)
            {
                _bounties.RemoveAll(match);
            }
        }

        public static List<ContenderBounty> SnapshotBounties()
        {
            lock (_bountyLock)
            {
                return new List<ContenderBounty>(_bounties);
            }
        }

        public static int BountyCount()
        {
            lock (_bountyLock)
            {
                return _bounties.Count;
            }
        }

        public static void ClearBounties()
        {
            lock (_bountyLock)
            {
                _bounties.Clear();
            }
        }

        public static void AddUnitMember(ContenderBounty unit, GamePlayer player)
        {
            lock (_bountyLock)
            {
                unit.Members = new List<GamePlayer>(unit.Members) { player };
            }
        }

        public static bool RemoveUnitMember(ContenderBounty unit, GamePlayer player)
        {
            lock (_bountyLock)
            {
                List<GamePlayer> updated = new(unit.Members);
                bool removed = updated.Remove(player);

                if (removed)
                    unit.Members = updated;

                return removed;
            }
        }

        public static ContenderBounty GetBountyForContender(GamePlayer contender)
        {
            lock (_bountyLock)
            {
                foreach (ContenderBounty bounty in _bounties)
                    if (bounty.Contains(contender))
                        return bounty;

                return null;
            }
        }

        public static bool PlayerIsActive(GamePlayer player)
        {
            lock (_bountyLock)
            {
                // Check both normal and stealth bounties
                foreach (ContenderBounty bounty in _bounties)
                    if (bounty.Contains(player))
                        return true;

                foreach (ContenderBounty bounty in _bounties)
                    if (bounty.PreyUnit != null && bounty.PreyUnit.Contains(player))
                        return true;

                return false;
            }
        }

        /// <summary>
        /// Checks if player is an active hunter (has contender role).
        /// Secondary queue prey will return false.
        /// </summary>
        public static bool IsActiveHunter(GamePlayer player)
        {
            lock (_bountyLock)
            {
                // Check both normal and stealth bounties
                foreach (ContenderBounty bounty in _bounties)
                    if (bounty.Contains(player))
                        return true;

                return false;
            }
        }

        public static List<ContenderBounty> GetHuntersFor(ContenderBounty prey)
        {
            lock (_bountyLock)
            {
                return _bounties.Where(bounty => bounty.PreyUnit == prey).ToList();
            }
        }

        public static List<ContenderBounty> GetUnhunted()
        {
            lock (_bountyLock)
            {
                var huntedPrey = _bounties.Where(b => b.PreyUnit != null).Select(b => b.PreyUnit).ToList();
                return _bounties.Where(b => !huntedPrey.Contains(b)).ToList();
            }
        }

        public static List<ContenderBounty> GetOverhunted()
        {
            lock (_bountyLock)
            {
                return _bounties.Where(b => b.PreyUnit != null)
                    .GroupBy(b => b.PreyUnit)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key)
                    .ToList();
            }
        }

        internal static bool IsHunting(ContenderBounty hunterUnit, ContenderBounty preyUnit)
        {
            return hunterUnit != null && hunterUnit.PreyUnit == preyUnit;
        }

        internal static bool IsBeingHunted(ContenderBounty unit)
        {
            lock (_bountyLock)
            {
                return _bounties.Any(b => b.PreyUnit == unit);
            }
        }

        internal static bool HasActivePrey(ContenderBounty unit)
        {
            return unit?.PreyUnit != null;
        }

        // ============= COOLDOWNS =============

        public static bool IsOnCooldown(string internalId, out long until)
        {
            return _playersOnCooldown.TryGetValue(internalId, out until);
        }

        public static void SetCooldown(string internalId, long until)
        {
            _playersOnCooldown[internalId] = until;
        }

        public static void ClearCooldown(string internalId)
        {
            _playersOnCooldown.TryRemove(internalId, out _);
        }

        public static void ClearAllCooldowns()
        {
            _playersOnCooldown.Clear();
        }

        internal static void CleanupExpiredCooldowns(long currentTime)
        {
            long cooldownDuration = Properties.CONTENDER_DISQUALIFICATION_COOLDOWN * 60000L;
            List<string> expired = null;

            foreach (KeyValuePair<string, long> entry in _playersOnCooldown)
            {
                if (entry.Value + cooldownDuration >= currentTime)
                    continue;

                (expired ??= new List<string>()).Add(entry.Key);
            }

            if (expired == null)
                return;

            foreach (string internalId in expired)
                _playersOnCooldown.TryRemove(internalId, out _);
        }

        internal static bool IsHunterMessagingOnCooldown(GamePlayer player, out long until)
        {
            return _hunterMessagingCooldowns.TryGetValue(player, out until);
        }

        internal static void SetHunterMessagingCooldown(GamePlayer player, long until)
        {
            _hunterMessagingCooldowns[player] = until;
        }

        internal static void ClearHunterMessagingCooldown(GamePlayer player)
        {
            _hunterMessagingCooldowns.Remove(player);
        }

        internal static void ClearAllHunterMessagingCooldowns()
        {
            _hunterMessagingCooldowns.Clear();
        }

        internal static bool IsOutOfBoundsMessagingOnCooldown(GamePlayer player, out long until)
        {
            return _outOfBoundsMessagingCooldowns.TryGetValue(player, out until);
        }

        internal static void SetOutOfBoundsMessagingCooldown(GamePlayer player, long until)
        {
            _outOfBoundsMessagingCooldowns[player] = until;
        }

        internal static void ClearOutOfBoundsMessagingCooldown(GamePlayer player)
        {
            _outOfBoundsMessagingCooldowns.Remove(player);
        }

        internal static void ClearAllOutOfBoundsMessagingCooldowns()
        {
            _outOfBoundsMessagingCooldowns.Clear();
        }

        /// <summary>
        /// Removes a player from the short-lived engagement/straggler sets as a final safety net
        /// when they disconnect outside the normal contender quit path.
        /// </summary>
        internal static void RemovePlayerReferences(GamePlayer player)
        {
            if (player == null)
                return;

            lock (_bountyLock)
            {
                foreach (ContenderBounty bounty in _bounties)
                {
                    bounty.StragglerSince.Remove(player);
                    bounty.StragglerPenalized.Remove(player);
                    bounty.EngagementAddIns.Remove(player);
                    bounty.EngagedHunters.Remove(player);
                    bounty.EngagedPrey.Remove(player);
                }
            }
        }
    }
}
