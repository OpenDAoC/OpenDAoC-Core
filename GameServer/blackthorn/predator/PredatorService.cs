using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    public sealed class PredatorService : GameServiceBase
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // Timing variables
        private static long lastMatchTick = 0;
        private static long lastResetTick = 0;
        private static long lastBoundsCheck = 0;

        public static PredatorService Instance { get; }

        static PredatorService()
        {
            Instance = new();
        }

        /// <summary>
        /// Milliseconds left in the current reward cycle.
        /// </summary>
        internal static long GetCycleTimeRemaining()
        {
            return lastResetTick + (Properties.PREDATOR_RESET_INTERVAL * 60000) - GameLoop.GameLoopTime;
        }

        public override void Tick()
        {
            long currentTime = GameLoop.GameLoopTime;

            PredatorAbuseTracker.ClearProcessedKills();

            if (HandleTaskmasterInactive())
                return;

            if (lastMatchTick + Properties.PREDATOR_MATCH_INTERVAL * 1000 <= currentTime)
            {
                try
                {
                    PredatorRoster.FillWaitingPlayers();
                    PredatorMatchmaker.MatchPlayers();
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to match players: {e}");
                }

                lastMatchTick = currentTime;
            }

            if (lastResetTick + Properties.PREDATOR_RESET_INTERVAL * 60000 <= currentTime) // minutes
            {
                try
                {
                    FullReset();
                }
                catch (Exception e)
                {
                    log.Error($"Error when trying to reset PredatorManager: {e}");
                }

                lastResetTick = currentTime;
            }

            PredatorCallingCards.CleanupExpiredDeathLocations();

            List<PredatorBounty> bountiesToProcess = PredatorHuntState.SnapshotBounties();

            var bountiesToRemove = new List<PredatorBounty>();

            bool boundsPassDue = lastBoundsCheck + PredatorBoundsEnforcer.boundsCheckInterval * 1000 <= currentTime;

            foreach (var bounty in bountiesToProcess)
            {
                GamePlayer leader = GetAnchor(bounty) ?? bounty.Leader;

                try
                {
                    PredatorHuntState.IsHunterMessagingOnCooldown(leader, out long lastHunterMessage);

                    var messageCooldown = PredatorTracking.GetTrackingMessageCooldown(bounty.GetCurrentTrackingStage());
                    if (lastHunterMessage + messageCooldown * 1000 <= currentTime)
                    {
                        PredatorTracking.BroadcastPreyMessage(bounty);
                        PredatorHuntState.SetHunterMessagingCooldown(leader, currentTime + (Util.Random(2000) - 1000));
                    }

                    // Group-size cache entries expire, so the cached unit size has to be re-checked here.
                    int previousSize = bounty.Size;
                    bounty.RecalculateSize();

                    if (bounty.Size != previousSize)
                    {
                        log.Info($"[PREDATOR] {bounty.GetDisplayName()} size changed from {previousSize} to {bounty.Size}");
                        PredatorRoster.OnUnitSizeChanged(bounty);
                    }

                    PredatorEngagement.UpdateEngagement(bounty, currentTime);

                    if (boundsPassDue && PredatorBoundsEnforcer.Enforce(bounty, leader, currentTime, bountiesToRemove))
                        PredatorStealth.UpdateProximity(bounty, currentTime);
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
                PredatorRoster.RemovePlayer(bounty.Leader);
            }
        }

        /// <summary>
        /// Ends every hunt when the Taskmaster leaves the field. Returns true when the tick should stop here.
        /// </summary>
        private static bool HandleTaskmasterInactive()
        {
            if (TaskmasterService.IsTaskmasterActive && TaskmasterService.ActiveTaskmasterBt != null)
                return false;

            if (PredatorHuntState.BountyCount() == 0 && PredatorHuntState.QueuedCount() == 0)
                return false;

            List<PredatorBounty> bountiesToNotify = PredatorHuntState.SnapshotBounties();
            List<GamePlayer> queuedToNotify = PredatorHuntState.SnapshotQueue();

            log.Info($"[PREDATOR] Taskmaster has become inactive. Gracefully ending all active hunts.");

            foreach (var bounty in bountiesToNotify)
            {
                PredatorMessages.MessageUnit(bounty, "The Taskmaster withdraws from the frontiers. Your mark fades.", eChatType.CT_Important);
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

            PredatorHuntState.ClearBounties();
            PredatorHuntState.ClearQueue();

            PredatorHuntState.ClearAllCooldowns();
            PredatorHuntState.ClearAllHunterMessagingCooldowns();
            PredatorHuntState.ClearAllOutOfBoundsMessagingCooldowns();

            log.Info($"[PREDATOR] All hunts ended gracefully due to Taskmaster departure");
            return true;
        }

        public static void FullReset()
        {
            // Process cycle rewards BEFORE clearing bounties
            try
            {
                PredatorRewards.ProcessCycleRewards();
            }
            catch (Exception e)
            {
                log.Error($"[PREDATOR:CYCLE] Error processing cycle rewards during reset: {e.Message}", e);
            }

            // Reset normal bounties
            List<PredatorBounty> bountySnapshot = PredatorHuntState.SnapshotBounties();

            int queuedCount = PredatorHuntState.QueuedCount();

            log.Info($"[PREDATOR] Performing full reset - {bountySnapshot.Count} active hunters, {queuedCount} queued players");

            foreach (var active in bountySnapshot)
            {
                // Group units survive the reset intact; only solo hunters go back through the queue.
                if (active.Members.Count > 1)
                    continue;

                if (IsPlayerValid(active.Leader))
                {
                    PredatorHuntState.EnqueuePlayer(active.Leader);
                }
                else
                {
                    log.Info($"[PREDATOR] Not re-queueing invalid player {active.Leader?.Name ?? "Unknown"} during reset");
                }
            }

            PredatorRoster.CleanupQueuedPlayers();

            PredatorHuntState.RemoveBountiesWhere(b => b.Members.Count <= 1);

            foreach (var remaining in PredatorHuntState.SnapshotBounties())
                remaining.PreyUnit = null;

            // Rebuild both systems
            PredatorRoster.FillWaitingPlayers();
            PredatorMatchmaker.MatchPlayers();

            log.Info($"[PREDATOR] Reset completed");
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
        internal static bool IsUnitValid(PredatorBounty unit)
        {
            if (unit == null) return false;

            return unit.Members.Any(IsPlayerValid);
        }

        /// <summary>
        /// The member whose position stands for the unit. The leader unless the leader is down.
        /// </summary>
        internal static GamePlayer GetAnchor(PredatorBounty unit)
        {
            if (unit == null) return null;
            if (IsPlayerValid(unit.Leader)) return unit.Leader;

            return unit.Members.FirstOrDefault(IsPlayerValid) ?? unit.Leader;
        }

        /// <summary>
        /// The living member of the unit closest to the given player, null when none share their region.
        /// </summary>
        internal static GamePlayer GetNearestLivingMember(PredatorBounty unit, GamePlayer from)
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
        internal static double GetUnitDistance(PredatorBounty a, PredatorBounty b)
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
