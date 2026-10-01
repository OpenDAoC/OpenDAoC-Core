using System;
using System.Collections.Generic;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public class ContenderBounty
    {
        public GamePlayer Leader;
        // Copy-on-write: mutators replace the list under _bountyLock so readers can enumerate without it.
        public List<GamePlayer> Members = new();
        public ContenderBounty PreyUnit;
        public int Size { get; private set; } = 1;
        public int Reward;
        public eRealm PrimaryRealm => Leader.Realm;
        public long HuntStartTime { get; private set; }
        public long PreyAssignedTime { get; private set; }

        // Pause state - hunter is alive but temporarily inactive (death/respawn)
        public bool IsPaused = false;
        public long PauseStartTime = 0;
        public long LastPauseNotificationTime = 0;

        // Out-of-bounds tracking fields for tiered violation system
        public int ViolationCount = 0;
        public int TotalOutOfBoundsTime = 0; // Cumulative seconds across entire hunt session
        public long CurrentViolationStartTime = 0; // GameLoopTime when current violation began
        public OutOfBoundsSeverity CurrentSeverity = OutOfBoundsSeverity.Moderate;
        public bool InGracePeriod = false;
        public readonly Dictionary<GamePlayer, long> StragglerSince = new(); // Per-member time they left the anchor's vicinity
        public readonly HashSet<GamePlayer> StragglerPenalized = new(); // Members already counted for the current straggle episode

        // Portal zone tracking - prevents timeout when players first port into enemy frontier
        public bool HasLeftPortalZone = false; // Tracks if player has left the portal zone since hunt started

        // Abandonment tracking - player wants to leave but remains as prey until death/OOB
        public bool IsAbandoning = false; // When true, player can't hunt but is still valid prey

        public ushort OtherRegionNoticeRegion = 0;

        // Engagement tracking - unit-scale fights resolve on a wipe or a contact timeout, not per kill
        public long EngagementStart = 0;
        public long EngagementLastContact = 0;
        public readonly HashSet<GamePlayer> EngagementAddIns = new();
        // Set when an engagement pays out; blocks re-arming until the combat sessions between the two units expire.
        public bool EngagementResolved = false;
        public readonly HashSet<GamePlayer> EngagedHunters = new();
        public readonly HashSet<GamePlayer> EngagedPrey = new();

        // Stealth proximity tracking - for stealther avoidance prevention (applies to hunter OR prey if either is stealth)
        public long ProximityStartTime = 0; // When hunter and prey first came within proximity range (3000 units)
        public bool InStealthGracePeriod = false; // Whether stealth opener grace period (2 min) is active
        public long LastProximityMessageTime = 0; // Last time we sent a proximity warning message

        public ContenderBounty(GamePlayer leader, ContenderBounty preyUnit) : this(new[] { leader }, leader, preyUnit)
        {
        }

        public ContenderBounty(IEnumerable<GamePlayer> members, GamePlayer leader, ContenderBounty preyUnit)
        {
            Leader = leader;
            Members.AddRange(members);

            if (!Members.Contains(leader))
                Members.Insert(0, leader);

            PreyUnit = preyUnit;
            Reward = Properties.CONTENDER_BASE_REWARD;
            HuntStartTime = GameLoop.GameLoopTime;
            PreyAssignedTime = preyUnit != null ? GameLoop.GameLoopTime : 0;
            RecalculateSize();
        }

        public bool Contains(GamePlayer player)
        {
            return player != null && Members.Contains(player);
        }

        public void RecalculateSize()
        {
            int highest = 0;

            foreach (GamePlayer member in Members)
            {
                if (member is BTPlayer btMember)
                    highest = Math.Max(highest, GroupSizeCache.GetEffectiveSize(btMember));
            }

            Size = highest > 0 ? highest : Members.Count;
        }

        public string GetDisplayName()
        {
            return Size > 1 ? $"{Leader.Name}'s band of {Size}" : Leader.Name;
        }

        public void AssignPrey(ContenderBounty newPrey)
        {
            PreyUnit = newPrey;
            PreyAssignedTime = GameLoop.GameLoopTime;
            OtherRegionNoticeRegion = 0;
            ResetEngagement();
        }

        public void ResetEngagement()
        {
            ResetEngagementState();
            EngagementResolved = false;
        }

        /// <summary>
        /// Clears the engagement fields but leaves the resolved latch alone.
        /// </summary>
        public void ResetEngagementState()
        {
            EngagementStart = 0;
            EngagementLastContact = 0;
            EngagementAddIns.Clear();
            EngagedHunters.Clear();
            EngagedPrey.Clear();
        }

        public TimeSpan GetHuntDuration()
        {
            return TimeSpan.FromMilliseconds(GameLoop.GameLoopTime - HuntStartTime);
        }

        public TimeSpan GetPreyTrackingDuration()
        {
            if (PreyAssignedTime == 0) return TimeSpan.Zero;
            return TimeSpan.FromMilliseconds(GameLoop.GameLoopTime - PreyAssignedTime);
        }

        public TrackingStage GetCurrentTrackingStage()
        {
            var duration = GetPreyTrackingDuration();

            if (duration.TotalSeconds < 30) return TrackingStage.Initial;
            if (duration.TotalSeconds < 120) return TrackingStage.Active;
            return TrackingStage.ClosingIn;
        }
    }

    public enum TrackingStage
    {
        Initial, // 0-30 seconds: Zone and compass only
        Active, // 30s-2 minutes: Landmark tracking begins
        ClosingIn // 2+ minutes: Landmark tracking + distance qualifier
    }

    public enum OutOfBoundsSeverity
    {
        Critical,  // Instant disqualification (Darkness Falls)
        Severe,    // Short grace + timeout (keep camping)
        Moderate   // Extended grace + timeout (general out of RvR)
    }
}
