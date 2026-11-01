using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Tracks each BTPlayer's recent group size so that disbanding cannot be
    /// used to bypass group-size-gated systems.
    ///
    /// How it works:
    ///   - Every player carries <see cref="BTPlayer.HighestRecentGroupSize"/> and
    ///     <see cref="BTPlayer.HighestGroupSizeTime"/>, stored here per character so
    ///     they survive a relog.
    ///   - As long as the cache is active, <see cref="GetEffectiveSize"/> returns
    ///     the highest size the player has been part of, not their current count.
    ///   - The cache is wiped immediately on death + release via <see cref="Reset"/>.
    ///   - When a player leaves a group, <see cref="StartCountdown"/> stamps the
    ///     exact departure time so the cache expires after
    ///     <see cref="Properties.GROUP_SIZE_CACHE_DURATION"/> minutes.
    ///   - When a new member joins a group, <see cref="PropagateToGroup"/> raises
    ///     every member to the highest cached size in the group, preserving the
    ///     original timestamp so all timers expire together.
    ///
    /// Systems that consume this:
    ///   - <see cref="ScoutingPostService"/> — the observer's effective size
    ///     controls which enemy groups are visible in intel reports.
    ///   - <see cref="ContenderService"/>    — recently-grouped players cannot
    ///     enter the solo hunt until their cache clears.
    ///
    /// To use in a future system, call <see cref="GetEffectiveSize"/> or
    /// <see cref="IsRecentGroupMember"/> instead of reading
    /// <c>player.Group?.MemberCount ?? 1</c> directly.
    /// </summary>
    public static class GroupSizeCache
    {
        public readonly record struct State(int Size, DateTime Time);

        private static readonly State Solo = new(1, DateTime.MinValue);
        private static readonly ConcurrentDictionary<string, State> _states = new();

        public static State GetState(BTPlayer player)
        {
            return _states.TryGetValue(player.InternalID, out State state) ? state : Solo;
        }

        public static void SetState(BTPlayer player, int size, DateTime time)
        {
            if (size <= 1 && time == DateTime.MinValue)
                _states.TryRemove(player.InternalID, out _);
            else
                _states[player.InternalID] = new State(size, time);
        }

        /// <summary>
        /// Removes the per-character cache entry when a non-reusable bot is torn down.
        /// Real players keep the normal cache semantics across logout/relogin.
        /// </summary>
        internal static void Forget(BTPlayer player)
        {
            if (player != null)
                _states.TryRemove(player.InternalID, out _);
        }

        // ─────────────────────────────────────────────────────────────────────
        // Public API
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Immediately clears the group size memory back to the player's current
        /// (or solo) size.
        /// Called by BTPlayer on death+release.
        /// </summary>
        public static void Reset(BTPlayer player)
        {
            player.HighestRecentGroupSize = player.Group?.MemberCount ?? 1;
            player.HighestGroupSizeTime   = DateTime.MinValue;
        }

        /// <summary>
        /// Returns the effective group size to use for intel and eligibility
        /// gate checks.
        ///
        /// The returned value is the highest group size the player has been part
        /// of within the cache window, or their current size if the window has
        /// expired.
        /// </summary>
        public static int GetEffectiveSize(BTPlayer player)
        {
            int cacheDurationMinutes = Properties.GROUP_SIZE_CACHE_DURATION;
            int currentSize          = player.Group?.MemberCount ?? 1;

            // Grow the cache whenever the player is in a larger group than before.
            if (currentSize > player.HighestRecentGroupSize)
            {
                player.HighestRecentGroupSize = currentSize;
                player.HighestGroupSizeTime   = DateTime.Now;
            }

            // Expire the cache once the configured duration has elapsed.
            if (player.HighestGroupSizeTime != DateTime.MinValue &&
                DateTime.Now - player.HighestGroupSizeTime > TimeSpan.FromMinutes(cacheDurationMinutes))
            {
                player.HighestRecentGroupSize = currentSize;
                player.HighestGroupSizeTime   = DateTime.MinValue;
            }

            return player.HighestRecentGroupSize;
        }

        /// <summary>
        /// Returns the whole seconds left before the cached size expires, or
        /// <c>0</c> when no countdown is running (cache cleared, expired, or the
        /// player's actual group is already at least as large as the cache).
        /// </summary>
        public static int GetRemainingSeconds(BTPlayer player)
        {
            int effectiveSize = GetEffectiveSize(player);

            if (player.HighestGroupSizeTime == DateTime.MinValue ||
                effectiveSize <= (player.Group?.MemberCount ?? 1))
            {
                return 0;
            }

            TimeSpan remaining = player.HighestGroupSizeTime + TimeSpan.FromMinutes(Properties.GROUP_SIZE_CACHE_DURATION) - DateTime.Now;
            return remaining > TimeSpan.Zero ? (int) remaining.TotalSeconds : 0;
        }

        /// <summary>
        /// Returns <c>true</c> when the player's effective size is above
        /// <paramref name="maxGroupSize"/>.
        ///
        /// Use this for content gated to a maximum group size, so that
        /// disbanding cannot be used to slip under the cap.
        /// </summary>
        public static bool ExceedsGroupSizeCap(BTPlayer player, int maxGroupSize)
        {
            return GetEffectiveSize(player) > maxGroupSize;
        }

        /// <summary>
        /// Returns <c>true</c> when the player recently left a group and their
        /// cache has not yet expired or been cleared.
        ///
        /// Use this for eligibility gates that require a player to have been
        /// truly solo for the full cache duration (e.g. Contender solo hunt).
        /// </summary>
        public static bool IsRecentGroupMember(BTPlayer player)
        {
            return ExceedsGroupSizeCap(player, 1);
        }

        /// <summary>
        /// Starts the cache expiry countdown from the exact moment the player
        /// leaves a group.
        /// Called by <see cref="Group.RemoveMember"/> immediately after the member
        /// list is updated.
        /// </summary>
        public static void StartCountdown(BTPlayer player)
        {
            if (player.HighestRecentGroupSize > 1)
                player.HighestGroupSizeTime = DateTime.Now;
        }

        /// <summary>
        /// Two-pass propagation across all group members.
        ///
        /// Pass 1 — finds the highest cached size and its original timestamp.
        /// Pass 2 — raises every member below that size to it, preserving the
        ///          original timestamp so all timers expire together.
        ///
        /// Call this from <see cref="Group"/> while holding
        /// <c>_groupMembersLock</c>, passing the live <c>_groupMembers</c> list
        /// directly (the caller owns the lock so no snapshot copy is needed).
        /// </summary>
        public static void PropagateToGroup(IList<GameLiving> members)
        {
            int      highestSize = members.Count;
            DateTime highestTime = DateTime.MinValue;

            // Pass 1: find the highest cached group size and its timestamp.
            foreach (GameLiving member in members)
            {
                if (member is BTPlayer bt && bt.HighestRecentGroupSize > highestSize)
                {
                    highestSize = bt.HighestRecentGroupSize;
                    highestTime = bt.HighestGroupSizeTime;
                }
            }

            // Pass 2: propagate downward — never lower a member's existing cache.
            foreach (GameLiving member in members)
            {
                if (member is BTPlayer bt && highestSize > bt.HighestRecentGroupSize)
                {
                    bt.HighestRecentGroupSize = highestSize;
                    bt.HighestGroupSizeTime   = highestTime;
                }
            }
        }
    }
}
