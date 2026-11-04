using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    public sealed class ContenderService : GameServiceBase
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // Timing variables
        private static long lastMatchTick = 0;
        private static long lastResetTick = 0;
        private static long lastBoundsCheck = 0;
        private static long lastCooldownCleanup = 0;
        private const long CooldownCleanupInterval = 5 * 60 * 1000L;

        public static ContenderService Instance { get; }

        static ContenderService()
        {
            Instance = new();
        }

        /// <summary>
        /// Milliseconds left in the current reward cycle.
        /// </summary>
        internal static long GetCycleTimeRemaining()
        {
            return lastResetTick + (Properties.CONTENDER_RESET_INTERVAL * 60000) - GameLoop.GameLoopTime;
        }

        public override void Tick()
        {
            long currentTime = GameLoop.GameLoopTime;

            if (lastCooldownCleanup + CooldownCleanupInterval <= currentTime)
            {
                ContenderHuntState.CleanupExpiredCooldowns(currentTime);
                lastCooldownCleanup = currentTime;
            }

            if (HandleTaskmasterInactive())
                return;

            if (lastMatchTick + Properties.CONTENDER_MATCH_INTERVAL * 1000 <= currentTime)
            {
                try
                {
                    ContenderRoster.FillWaitingPlayers();
                    ContenderMatchmaker.MatchPlayers();
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to match players: {e}");
                }

                lastMatchTick = currentTime;
            }

            if (lastResetTick + Properties.CONTENDER_RESET_INTERVAL * 60000 <= currentTime) // minutes
            {
                try
                {
                    FullReset();
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to reset ContenderManager: {e}");
                }

                lastResetTick = currentTime;
            }

            ContenderCallingCards.CleanupExpiredDeathLocations();

            List<ContenderBounty> bountiesToProcess = ContenderHuntState.SnapshotBounties();

            var bountiesToRemove = new List<ContenderBounty>();

            bool boundsPassDue = lastBoundsCheck + ContenderBoundsEnforcer.boundsCheckInterval * 1000 <= currentTime;

            foreach (var bounty in bountiesToProcess)
            {
                GamePlayer leader = GetAnchor(bounty) ?? bounty.Leader;

                try
                {
                    ContenderHuntState.IsHunterMessagingOnCooldown(leader, out long lastHunterMessage);

                    var messageCooldown = ContenderTracking.GetTrackingMessageCooldown(bounty.GetCurrentTrackingStage());
                    if (lastHunterMessage + messageCooldown * 1000 <= currentTime)
                    {
                        ContenderTracking.BroadcastPreyMessage(bounty);
                        ContenderHuntState.SetHunterMessagingCooldown(leader, currentTime + (Util.Random(2000) - 1000));
                    }

                    // Group-size cache entries expire, so the cached unit size has to be re-checked here.
                    int previousSize = bounty.Size;
                    bounty.RecalculateSize();

                    if (bounty.Size != previousSize)
                    {
                        log.Info($"[CONTENDER] {bounty.GetDisplayName()} size changed from {previousSize} to {bounty.Size}");
                        ContenderRoster.OnUnitSizeChanged(bounty);
                    }

                    ContenderEngagement.UpdateEngagement(bounty, currentTime);

                    if (boundsPassDue && ContenderBoundsEnforcer.Enforce(bounty, leader, currentTime, bountiesToRemove))
                        ContenderStealth.UpdateProximity(bounty, currentTime);
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to message hunter: {e}");
                }
            }

            // Update bounds check timestamp after processing all bounties
            if (boundsPassDue)
            {
                lastBoundsCheck = currentTime;
            }

            foreach (var bounty in bountiesToRemove)
            {
                ContenderRoster.RemovePlayer(bounty.Leader);
            }
        }

        /// <summary>
        /// Ends every hunt when the Taskmaster leaves the field. Returns true when the tick should stop here.
        /// </summary>
        private static bool HandleTaskmasterInactive()
        {
            if (TaskmasterService.IsTaskmasterActive && TaskmasterService.ActiveTaskmasterBt != null)
                return false;

            if (ContenderHuntState.BountyCount() == 0 && ContenderHuntState.QueuedCount() == 0)
                return false;

            List<ContenderBounty> bountiesToNotify = ContenderHuntState.SnapshotBounties();
            List<GamePlayer> queuedToNotify = ContenderHuntState.SnapshotQueue();

            log.Info($"[CONTENDER] Taskmaster has become inactive. Gracefully ending all active hunts.");

            foreach (var bounty in bountiesToNotify)
            {
                ContenderMessages.MessageUnit(bounty, "The Taskmaster withdraws from the frontiers. Your mark fades.", eChatType.CT_Important);
            }

            foreach (var queuedPlayer in queuedToNotify)
            {
                if (IsPlayerValid(queuedPlayer))
                {
                    queuedPlayer.Out.SendMessage(
                        "The Taskmaster withdraws from the frontiers. All marks are suspended.",
                        eChatType.CT_Important,
                        eChatLoc.CL_SystemWindow);
                }
            }

            ContenderHuntState.ClearBounties();
            ContenderHuntState.ClearQueue();

            ContenderHuntState.ClearAllCooldowns();
            ContenderHuntState.ClearAllHunterMessagingCooldowns();
            ContenderHuntState.ClearAllOutOfBoundsMessagingCooldowns();

            log.Info($"[CONTENDER] All hunts ended gracefully due to Taskmaster departure");
            return true;
        }

        public static void FullReset()
        {
            // Process cycle rewards BEFORE clearing bounties
            try
            {
                ContenderRewards.ProcessCycleRewards();
            }
            catch (Exception e)
            {
                log.Error($"[CONTENDER:CYCLE] Error processing cycle rewards during reset: {e.Message}", e);
            }

            // Reset normal bounties
            List<ContenderBounty> bountySnapshot = ContenderHuntState.SnapshotBounties();

            int queuedCount = ContenderHuntState.QueuedCount();

            log.Info($"[CONTENDER] Performing full reset - {bountySnapshot.Count} active hunters, {queuedCount} queued players");

            foreach (var active in bountySnapshot)
            {
                // Group units survive the reset intact; only solo hunters go back through the queue.
                if (active.Members.Count > 1)
                    continue;

                if (IsPlayerValid(active.Leader))
                {
                    ContenderHuntState.EnqueuePlayer(active.Leader);
                }
                else
                {
                    log.Info($"[CONTENDER] Not re-queueing invalid player {active.Leader?.Name ?? "Unknown"} during reset");
                }
            }

            ContenderRoster.CleanupQueuedPlayers();

            ContenderHuntState.RemoveBountiesWhere(b => b.Members.Count <= 1);

            foreach (var remaining in ContenderHuntState.SnapshotBounties())
                remaining.PreyUnit = null;

            // Rebuild both systems
            ContenderRoster.FillWaitingPlayers();
            ContenderMatchmaker.MatchPlayers();

            log.Info($"[CONTENDER] Reset completed");
        }

        internal static bool IsPlayerValid(GamePlayer player)
        {
            if (player == null) return false;
            if (!player.IsAlive) return false;
            if (player.Client?.Account == null) return false;
            if (!player.Client.IsPlaying) return false;
            if (player.LevelToUse != 50) return false;
            if (player.CurrentZone is {IsOF: false}) return false;

            return true;
        }

        /// <summary>
        /// A unit is valid while at least one member is valid; the leader may be dead.
        /// </summary>
        internal static bool IsUnitValid(ContenderBounty unit)
        {
            if (unit == null) return false;

            return unit.Members.Any(IsPlayerValid);
        }

        /// <summary>
        /// The member whose position stands for the unit. The leader unless the leader is down.
        /// </summary>
        internal static GamePlayer GetAnchor(ContenderBounty unit)
        {
            if (unit == null) return null;
            if (IsPlayerValid(unit.Leader)) return unit.Leader;

            return unit.Members.FirstOrDefault(IsPlayerValid) ?? unit.Leader;
        }

        /// <summary>
        /// The living member of the unit closest to the given player, null when none share their region.
        /// </summary>
        internal static GamePlayer GetNearestLivingMember(ContenderBounty unit, GamePlayer from)
        {
            if (unit == null || from == null) return null;

            GamePlayer nearest = null;
            double best = double.MaxValue;

            foreach (GamePlayer member in unit.Members)
            {
                if (member == null || !member.IsAlive) continue;
                if (member.CurrentRegionID != from.CurrentRegionID) continue;

                double distance = member.GetDistanceTo(from);

                if (distance < best)
                {
                    best = distance;
                    nearest = member;
                }
            }

            return nearest;
        }

        /// <summary>
        /// Shortest distance between living members of the two units, double.MaxValue when no pair shares a region.
        /// </summary>
        internal static double GetUnitDistance(ContenderBounty a, ContenderBounty b)
        {
            double best = double.MaxValue;

            if (a == null || b == null) return best;

            foreach (GamePlayer member in a.Members)
            {
                if (member == null || !member.IsAlive) continue;

                GamePlayer nearest = GetNearestLivingMember(b, member);

                if (nearest == null) continue;

                best = Math.Min(best, member.GetDistanceTo(nearest));
            }

            return best;
        }
    }
}
