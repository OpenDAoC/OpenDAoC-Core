using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Membership of the contender hunt: joining, queueing, unit composition and removal.
    /// </summary>
    public static class ContenderRoster
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public static void AddPlayer(GamePlayer player)
        {
            // Check if player is banned from contender system
            if (ContenderAbuseTracker.IsPlayerBannedFromContender(player, out string banReason))
            {
                player.Out.SendMessage(banReason, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                log.Info($"[CONTENDER] Banned player {player.Name} ({player.Realm}) tried to join contender system");
                return;
            }

            // Check if Taskmaster is active - can join queue anytime, but won't be active until Taskmaster arrives
            if (!TaskmasterService.IsTaskmasterActive || TaskmasterService.ActiveTaskmasterBt == null)
            {
                player.Out.SendMessage("The Taskmaster is not yet in the field. You have joined the queue and will be activated when they establish operations.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                log.Info($"[CONTENDER] Player {player.Name} ({player.Realm}) joined queue while Taskmaster inactive");
            }

            if (player.Group != null)
            {
                AddGroup(player);
                return;
            }

            if (player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY) != null)
            {
                player.Out.SendMessage("You cannot join the hunt while in a battle group.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            // Block players who recently left a group — disbanding to bypass the solo
            // requirement is not allowed. Cache clears on zone change, logout, or release.
            if (player is BTPlayer btContenderJoiner && GroupSizeCache.IsRecentGroupMember(btContenderJoiner))
            {
                player.Out.SendMessage($"You recently left a group. The hunt requires a clear mind, wait {Properties.GROUP_SIZE_CACHE_DURATION} minute(s).",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            if (ContenderHuntState.IsOnCooldown(player.InternalID, out long cooldownTick))
            {
                if (cooldownTick + Properties.CONTENDER_DISQUALIFICATION_COOLDOWN * 60000 >=
                    GameLoop.GameLoopTime)
                {
                    long timeLeft = Math.Abs(Properties.CONTENDER_DISQUALIFICATION_COOLDOWN * 60000 + cooldownTick -
                                             GameLoop.GameLoopTime);
                    player.Out.SendMessage("You recently abandoned the hunt. " +
                                           "Your body needs " + TimeSpan.FromMilliseconds(timeLeft).Minutes + "m "
                                           + TimeSpan.FromMilliseconds(timeLeft).Seconds + "s" +
                                           " to recover before you may rejoin.", eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);
                    log.Info($"[CONTENDER] Player {player.Name} ({player.Realm}) tried to join but is on cooldown for {TimeSpan.FromMilliseconds(timeLeft).Minutes}m {TimeSpan.FromMilliseconds(timeLeft).Seconds}s");
                    return;
                }

                ContenderHuntState.ClearCooldown(player.InternalID);
                log.Info($"[CONTENDER] Player {player.Name} ({player.Realm}) cooldown expired, allowing rejoin");
            }

            bool isActive = ContenderHuntState.PlayerIsActive(player);

            if (isActive)
            {
                log.Info($"[CONTENDER] Player {player.Name} ({player.Realm}) tried to join but is already active");
            }
            else if (ContenderHuntState.EnqueuePlayer(player))
            {
                player.Out.SendMessage(ContenderMessages.GetJoinMessage(player.Realm), eChatType.CT_ScreenCenterSmaller_And_CT_System,
                    eChatLoc.CL_SystemWindow);

                log.Info($"[CONTENDER] Player {player.Name} ({player.Realm}) joined the hunt queue from {player.CurrentZone?.Description ?? "Unknown Zone"}");
            }
            else
            {
                log.Info($"[CONTENDER] Player {player.Name} ({player.Realm}) tried to join but is already queued");
            }
        }

        /// <summary>
        /// Brings a whole group into the hunt as a single unit. Only the group leader may do this,
        /// and every member must be eligible.
        /// </summary>
        private static void AddGroup(GamePlayer player)
        {
            if (!ValidateGroupJoin(player, out List<GamePlayer> members))
                return;

            if (!ContenderHuntState.EnqueuePlayer(player))
            {
                log.Info($"[CONTENDER] Player {player.Name} ({player.Realm}) tried to join with their group but is already queued");
                return;
            }

            foreach (GamePlayer member in members)
            {
                member.Out.SendMessage(ContenderMessages.GetJoinMessage(member.Realm), eChatType.CT_ScreenCenterSmaller_And_CT_System,
                    eChatLoc.CL_SystemWindow);
            }

            log.Info($"[CONTENDER] {player.Name} ({player.Realm}) queued a band of {members.Count} for the hunt from {player.CurrentZone?.Description ?? "Unknown Zone"}");
        }

        /// <summary>
        /// Leadership, size and per-member eligibility checks for a group join. Failures are reported to the leader.
        /// </summary>
        private static bool ValidateGroupJoin(GamePlayer player, out List<GamePlayer> members)
        {
            members = null;
            Group group = player.Group;

            if (group == null)
            {
                player.Out.SendMessage("You are no longer in a group.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (group.Leader != player)
            {
                player.Out.SendMessage("Only the group leader can bring the group into the hunt.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            members = new List<GamePlayer>(group.GetPlayersInTheGroup());

            if (members.Count > Properties.CONTENDER_MAX_UNIT_SIZE)
            {
                player.Out.SendMessage($"Your group is too large for the hunt. The limit is {Properties.CONTENDER_MAX_UNIT_SIZE}.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                members = null;
                return false;
            }

            foreach (GamePlayer member in members)
            {
                if (!IsEligibleToJoin(member, out string reason))
                {
                    player.Out.SendMessage($"{member.Name} cannot join the hunt: {reason}",
                        eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    log.Info($"[CONTENDER] Group join by {player.Name} blocked - {member.Name}: {reason}");
                    members = null;
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Builds the unit for a queued group leader. The member checks are re-run because the group
        /// may have changed between queueing and activation.
        /// </summary>
        private static void PromoteGroupFromQueue(GamePlayer leader)
        {
            if (!ValidateGroupJoin(leader, out List<GamePlayer> members))
            {
                log.Info($"[CONTENDER] Dropping {leader.Name} from the queue - group no longer eligible");
                return;
            }

            var bounty = new ContenderBounty(members, leader, null);
            ActivateUnit(bounty);

            log.Info($"[CONTENDER] Moved {leader.Name}'s band of {bounty.Size} from queue to active hunt");
        }

        /// <summary>
        /// Per-member eligibility check shared by the solo and group join paths.
        /// </summary>
        public static bool IsEligibleToJoin(GamePlayer player, out string reason)
        {
            reason = null;

            if (player == null)
            {
                reason = "not available";
                return false;
            }

            if (player.LevelToUse != 50)
            {
                reason = "not level 50";
                return false;
            }

            if (player.CurrentZone is { IsOF: false })
            {
                reason = "not in the frontiers";
                return false;
            }

            if (ContenderHuntState.IsOnCooldown(player.InternalID, out long cooldownStart) &&
                cooldownStart + Properties.CONTENDER_DISQUALIFICATION_COOLDOWN * 60000 >= GameLoop.GameLoopTime)
            {
                reason = "still recovering from abandoning the hunt";
                return false;
            }

            if (ContenderAbuseTracker.IsPlayerBannedFromContender(player, out string banReason))
            {
                reason = banReason;
                return false;
            }

            if (ContenderHuntState.IsPlayerQueued(player) || ContenderHuntState.PlayerIsActive(player))
            {
                reason = "already in the hunt";
                return false;
            }

            if (player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY) != null)
            {
                reason = "in a battle group";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Adds a newly created unit to the active bounty list, starting it paused if it is out of bounds.
        /// </summary>
        private static void ActivateUnit(ContenderBounty bounty)
        {
            if (ContenderZones.IsPlayerOutOfBounds(bounty.Leader))
            {
                bounty.IsPaused = true;
                bounty.PauseStartTime = GameLoop.GameLoopTime;
                bounty.LastPauseNotificationTime = GameLoop.GameLoopTime;

                ContenderMessages.MessageUnit(bounty,
                    $"You have joined the hunt, but you are outside the hunting grounds. Enter {ContenderZones.GetValidZoneNamesForRegion(bounty.Leader.CurrentRegionID)} to begin.",
                    eChatType.CT_Important);

                log.Info($"[CONTENDER] {bounty.Leader.Name} ({bounty.PrimaryRealm}) activated but paused (out of bounds)");
            }

            ContenderHuntState.AddBounty(bounty);
        }

        /// <summary>
        /// Enrols a player who joined a group that is already hunting.
        /// </summary>
        public static void AddMemberToUnit(ContenderBounty unit, GamePlayer player)
        {
            if (unit == null || player == null || unit.Contains(player))
                return;

            ContenderHuntState.AddUnitMember(unit, player);

            player.Out.SendMessage(ContenderMessages.GetJoinMessage(player.Realm), eChatType.CT_ScreenCenterSmaller_And_CT_System,
                eChatLoc.CL_SystemWindow);

            OnUnitSizeChanged(unit);
            ContenderMessages.MessageUnit(unit, $"{player.Name} joins the hunt. Your band now numbers {unit.Size}.", eChatType.CT_System);
            log.Info($"[CONTENDER] {player.Name} enrolled into {unit.Leader.Name}'s unit (size {unit.Size})");
        }

        /// <summary>
        /// Removes a single member from a hunting unit. A voluntary departure carries the disqualification cooldown.
        /// </summary>
        public static void RemoveMemberFromUnit(ContenderBounty unit, GamePlayer player, bool voluntary)
        {
            if (unit == null || player == null)
                return;

            bool removed = ContenderHuntState.RemoveUnitMember(unit, player);

            if (!removed)
                return;

            if (voluntary)
                CleanupAndDisqualifyPlayer(player, null);

            ContenderHuntState.ClearHunterMessagingCooldown(player);
            ContenderHuntState.ClearOutOfBoundsMessagingCooldown(player);

            if (unit.Members.Count == 0)
            {
                RemoveUnit(unit);
                return;
            }

            if (unit.Leader == player)
            {
                GamePlayer groupLeader = unit.Members[0].Group?.Leader as GamePlayer;
                unit.Leader = groupLeader != null && unit.Members.Contains(groupLeader) ? groupLeader : unit.Members[0];
            }

            OnUnitSizeChanged(unit);
            ContenderMessages.MessageUnit(unit, $"{player.Name} has left the hunt. Your band now numbers {unit.Size}.", eChatType.CT_System);
            log.Info($"[CONTENDER] {player.Name} removed from {unit.Leader.Name}'s unit (size {unit.Size}, voluntary: {voluntary})");
        }

        /// <summary>
        /// Recalculates a unit's size and drops any assignment that no longer fits the size gate,
        /// on this unit and on every unit hunting it.
        /// </summary>
        public static void OnUnitSizeChanged(ContenderBounty unit)
        {
            if (unit == null)
                return;

            unit.RecalculateSize();

            if (unit.PreyUnit != null && !ContenderMatchmaker.UnitsMatchable(unit, unit.PreyUnit))
            {
                unit.PreyUnit = null;
                ContenderMessages.MessageUnit(unit, "Your quarry no longer matches your band; the hunt seeks new prey.", eChatType.CT_Important);
            }

            foreach (ContenderBounty hunter in ContenderHuntState.GetHuntersFor(unit))
            {
                if (ContenderMatchmaker.UnitsMatchable(hunter, unit))
                    continue;

                hunter.PreyUnit = null;
                ContenderMessages.MessageUnit(hunter, "Your quarry no longer matches your band; the hunt seeks new prey.", eChatType.CT_Important);
            }
        }

        public static void RemovePlayer(GamePlayer player)
        {
            if (player == null) return;

            ContenderHuntState.DequeuePlayer(player);

            ContenderBounty contenderBounty = ContenderHuntState.GetBountyForContender(player);

            if (contenderBounty != null)
            {
                log.Info($"[CONTENDER] Removed {player.Name} ({player.Realm}) as active contender");
                RemoveUnit(contenderBounty);
            }

            ContenderHuntState.ClearHunterMessagingCooldown(player);
            ContenderHuntState.ClearOutOfBoundsMessagingCooldown(player);
            ContenderHuntState.RemovePlayerReferences(player);
        }

        /// <summary>
        /// Removes a whole unit from the hunt and re-targets anyone who was hunting it.
        /// </summary>
        private static void RemoveUnit(ContenderBounty unit)
        {
            if (unit == null) return;

            List<ContenderBounty> preyBounties = ContenderHuntState.RemoveBounty(unit);

            foreach (var bounty in preyBounties)
            {
                bounty.PreyUnit = null;
                log.Info($"[CONTENDER] Removed {unit.Leader?.Name} ({unit.PrimaryRealm}) as prey for {bounty.Leader.Name}");

                var bestPrey = ContenderMatchmaker.FindBestPreyMatchFallback(bounty);
                if (bestPrey != null)
                {
                    bounty.AssignPrey(bestPrey);
                    ContenderMessages.MessageUnit(bounty, $"Your prey had fled the frontiers. Your sights turn instead to {bestPrey.GetDisplayName()} in {ContenderService.GetAnchor(bestPrey)?.CurrentZone?.Description ?? "parts unknown"}.",
                        eChatType.CT_ScreenCenterSmaller_And_CT_System);
                    log.Info($"[CONTENDER] Reassigned {bounty.Leader.Name}'s target to {bestPrey.Leader.Name}");
                }
                else
                {
                    log.Info($"[CONTENDER] Could not find replacement prey for {bounty.Leader.Name}");
                }
            }

            foreach (GamePlayer member in unit.Members)
            {
                ContenderHuntState.ClearHunterMessagingCooldown(member);
                ContenderHuntState.ClearOutOfBoundsMessagingCooldown(member);
            }
        }

        internal static void CleanupAndDisqualifyPlayer(GamePlayer player, string customMessage)
        {
            // Add to cooldown to prevent immediate rejoin (using InternalID so it persists across logout/login)
            ContenderHuntState.SetCooldown(player.InternalID, GameLoop.GameLoopTime);

            // Clean up tracking dictionaries
            ContenderHuntState.ClearOutOfBoundsMessagingCooldown(player);
            ContenderHuntState.ClearHunterMessagingCooldown(player);

            // Send custom message if provided
            if (!string.IsNullOrEmpty(customMessage) && player.Client != null && player.Client.IsPlaying)
            {
                try
                {
                    player.Out.SendMessage(customMessage, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                catch (Exception ex)
                {
                    log.Warn($"[CONTENDER] Failed to send message to disqualified player {player.Name}: {ex.Message}");
                }
            }
        }

        internal static void CleanupQueuedPlayers()
        {
            var invalidPlayers = ContenderHuntState.RemoveQueuedWhere(p => !ContenderService.IsPlayerValid(p));
            foreach (var invalidPlayer in invalidPlayers)
            {
                log.Info($"[CONTENDER] Removed invalid player {invalidPlayer?.Name ?? "Unknown"} from queue");
            }
        }

        internal static void FillWaitingPlayers()
        {
            // Process normal queue
            if (ContenderHuntState.QueuedCount() == 0)
                return;

            CleanupQueuedPlayers();

            List<GamePlayer> queueSnapshot = ContenderHuntState.DrainQueue();

            foreach (var queuedPlayer in queueSnapshot)
            {
                if (ContenderService.IsPlayerValid(queuedPlayer) && ContenderHuntState.GetBountyForContender(queuedPlayer) == null)
                {
                    if (queuedPlayer.Group != null)
                    {
                        PromoteGroupFromQueue(queuedPlayer);
                        continue;
                    }

                    var newBounty = new ContenderBounty(queuedPlayer, null);

                    // Check if player is out of bounds - if so, start them paused
                    bool isOutOfBounds = ContenderZones.IsPlayerOutOfBounds(queuedPlayer);
                    if (isOutOfBounds)
                    {
                        newBounty.IsPaused = true;
                        newBounty.PauseStartTime = GameLoop.GameLoopTime;
                        newBounty.LastPauseNotificationTime = GameLoop.GameLoopTime;

                        queuedPlayer.Out.SendMessage(
                            $"You have joined the hunt, but you are outside the hunting grounds. Enter {ContenderZones.GetValidZoneNamesForRegion(queuedPlayer.CurrentRegionID)} to begin.",
                            eChatType.CT_Important,
                            eChatLoc.CL_SystemWindow);

                        log.Info($"[CONTENDER] {queuedPlayer.Name} ({queuedPlayer.Realm}) activated but paused (out of bounds)");
                    }
                    else
                    {
                        log.Info($"[CONTENDER] Moved {queuedPlayer.Name} ({queuedPlayer.Realm}) from queue to active hunt");
                    }

                    ContenderHuntState.AddBounty(newBounty);
                }
                else if (!ContenderService.IsPlayerValid(queuedPlayer))
                {
                    log.Info($"[CONTENDER] Skipping invalid queued player {queuedPlayer?.Name ?? "Unknown"}");
                }
            }
        }

        /// <summary>
        /// Called when a player voluntarily abandons the hunt via /contender abandon.
        /// The player stops hunting but remains as valid prey for anyone hunting them.
        /// They will be fully removed when they die or go out of bounds.
        /// </summary>
        public static void AbandonHunt(GamePlayer player)
        {
            if (player == null) return;

            ContenderBounty bounty = ContenderHuntState.GetBountyForContender(player);

            if (bounty == null)
            {
                // Not an active hunter, just remove from queue if present
                ContenderHuntState.DequeuePlayer(player);
                return;
            }

            if (bounty.Leader != player)
            {
                player.Out.SendMessage("Leave the group to leave the hunt.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            // Check if anyone is currently hunting this unit
            bool isBeingHunted = ContenderHuntState.IsBeingHunted(bounty);

            if (isBeingHunted)
            {
                // Unit is being hunted - mark as abandoning but keep them as prey
                bounty.IsAbandoning = true;
                bounty.PreyUnit = null; // Stop them from hunting

                ContenderMessages.MessageUnit(bounty,
                    "You signal your intent to abandon the hunt. However, you are still being hunted! " +
                    "You will be removed from the hunt when you die or leave the hunting grounds.",
                    eChatType.CT_Important);

                log.Info($"[CONTENDER] {player.Name} ({player.Realm}) marked as abandoning - still being hunted, will be removed on death/OOB");
            }
            else
            {
                // No one is hunting them - can be immediately removed
                log.Info($"[CONTENDER] {player.Name} ({player.Realm}) abandoned hunt - no active hunters, removing immediately");

                ContenderMessages.MessageUnit(bounty, "You have abandoned the hunt.", eChatType.CT_Important);

                foreach (GamePlayer member in bounty.Members)
                    CleanupAndDisqualifyPlayer(member, null);

                RemoveUnit(bounty);
            }
        }

        /// <summary>
        /// Force disqualify a player (used for violations, not voluntary abandonment)
        /// </summary>
        public static void DisqualifyPlayer(GamePlayer player)
        {
            log.Info($"[CONTENDER] Disqualifying player {player.Name} ({player.Realm}) - violation or forced removal");
            CleanupAndDisqualifyPlayer(player, null);
            RemovePlayer(player);
        }
    }
}
