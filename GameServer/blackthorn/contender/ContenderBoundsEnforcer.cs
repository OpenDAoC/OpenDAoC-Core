using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Out-of-bounds, pause and straggler enforcement for active contender bounties.
    /// </summary>
    public static class ContenderBoundsEnforcer
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private const int STRAGGLER_RANGE = 3000; // Distance from the unit anchor past which a member counts as strayed
        internal const long outofBoundsMessageCooldown = 10;
        internal const long boundsCheckInterval = 5;

        /// <summary>
        /// Runs the per-bounty bounds pass. Returns false when the bounty should be skipped for the rest of the tick.
        /// </summary>
        internal static bool Enforce(ContenderBounty bounty, GamePlayer leader, long currentTime, List<ContenderBounty> bountiesToRemove)
        {
            if (leader.ObjectState != GameObject.eObjectState.Active)
                return false;

            // Check if player is dead or jumping BEFORE checking client validity
            // This prevents incorrectly disqualifying players during death/respawn or region transitions
            bool playerIsDead = bounty.Members.All(m => !m.IsAlive);
            bool playerIsJumping = leader.IsJumping;

            if (leader.IsAlive && !playerIsJumping && (leader?.Client?.Account == null || !leader.Client.IsPlaying ||
                leader.ObjectState == GameObject.eObjectState.Deleted))
            {
                HandleCriticalViolation(bounty, leader, "Player disconnected/offline");
                bountiesToRemove.Add(bounty);
                return false;
            }

            if (playerIsDead && !bounty.IsPaused)
            {
                // If player was abandoning, fully remove them now that they died
                if (bounty.IsAbandoning)
                {
                    log.Info($"[CONTENDER] {leader.Name} died while abandoning - fully removing from hunt");

                    ContenderMessages.MessageUnit(bounty, "You have been removed from the hunt.", eChatType.CT_Important);

                    foreach (GamePlayer member in bounty.Members)
                        ContenderRoster.CleanupAndDisqualifyPlayer(member, null);

                    bountiesToRemove.Add(bounty);
                    return false;
                }

                bounty.IsPaused = true;
                bounty.PauseStartTime = currentTime;
                bounty.LastPauseNotificationTime = currentTime;
                bounty.PreyUnit = null;
                bounty.HasLeftPortalZone = false; // Reset portal zone tracking when paused - allows protection when porting to different frontier
                log.Info($"[CONTENDER] {leader.Name} hunt paused due to death, target cleared");

                ContenderMessages.MessageUnit(bounty, "Your hunt has been paused. Respawn and return to the hunt zone to resume.", eChatType.CT_Important);
            }
            else if (!playerIsDead && bounty.IsPaused)
            {
                bool isInBounds = !ContenderZones.IsPlayerOutOfBounds(leader);

                if (isInBounds)
                {
                    bounty.IsPaused = false;
                    long pauseDuration = (currentTime - bounty.PauseStartTime) / 1000;
                    log.Info($"[CONTENDER] {leader.Name} hunt resumed after {pauseDuration}s pause");

                    ContenderMessages.MessageUnit(bounty, "Your hunt begins. The trail awaits...", eChatType.CT_Important);

                    bounty.CurrentViolationStartTime = 0;
                    bounty.InGracePeriod = false;
                }
            }

            if (bounty.IsPaused)
            {
                long pauseDuration = currentTime - bounty.PauseStartTime;

                if (pauseDuration >= 900000)
                {
                    log.Info($"[CONTENDER] {leader.Name} exceeded 15 minute pause limit - removing from queue");

                    ContenderMessages.MessageUnit(bounty, "You have been paused too long. Your hunt has ended.", eChatType.CT_Important);

                    foreach (GamePlayer member in bounty.Members)
                        ContenderRoster.CleanupAndDisqualifyPlayer(member, null);

                    bountiesToRemove.Add(bounty);
                    return false;
                }

                if (bounty.LastPauseNotificationTime + 30000 <= currentTime)
                {
                    // Determine why they're paused and show appropriate message
                    if (bounty.Members.All(m => !m.IsAlive))
                    {
                        ContenderMessages.MessageUnit(bounty, "Your hunt remains paused. Respawn and return to the hunt zone to resume.", eChatType.CT_System);
                    }
                    else if (ContenderZones.IsPlayerOutOfBounds(leader))
                    {
                        ContenderMessages.MessageUnit(bounty, "Your hunt remains paused. Return to a valid hunting ground to begin.", eChatType.CT_System);
                    }

                    bounty.LastPauseNotificationTime = currentTime;
                }

                return false;
            }

            // Validate OFBolstered players still have LevelToUse == 50
            if (leader.LevelToUse != 50)
            {
                HandleCriticalViolation(bounty, leader, "Bolster disabled or level changed");
                bountiesToRemove.Add(bounty);
                return false;
            }

            // Portal zone tracking: Update flag if player has left the portal zone
            bool isInPortalZone = ContenderZones.IsInPortalZone(leader);
            if (!isInPortalZone && !bounty.HasLeftPortalZone)
            {
                // Player has left the portal zone for the first time
                bounty.HasLeftPortalZone = true;
                log.Debug($"[CONTENDER] {leader.Name} has left the portal zone - portal camping protection now active");
            }

            // Check out-of-bounds, but skip portal zones if player hasn't left yet
            bool shouldCheckOOB = !bounty.IsPaused;
            if (shouldCheckOOB && isInPortalZone && !bounty.HasLeftPortalZone)
            {
                // Player is still in initial portal zone - paused state, no timeout
                shouldCheckOOB = false;

                // Clear any pre-existing violation state from before they ported
                if (bounty.CurrentViolationStartTime > 0)
                {
                    log.Info($"[CONTENDER] Clearing previous violation for {leader.Name} - now in safe portal zone");
                    bounty.CurrentViolationStartTime = 0;
                    bounty.CurrentSeverity = OutOfBoundsSeverity.Moderate;
                    bounty.InGracePeriod = false;
                    ContenderHuntState.ClearOutOfBoundsMessagingCooldown(leader);
                }
            }

            if (shouldCheckOOB && ContenderZones.IsPlayerOutOfBounds(leader))
            {
                var severity = GetViolationSeverity(leader);

                if (severity == OutOfBoundsSeverity.Critical)
                {
                    HandleCriticalViolation(bounty, leader, $"Entered Darkness Falls (Zone {leader.CurrentZone?.ID})");
                    bountiesToRemove.Add(bounty);
                    return false;
                }

                // Abandoning players are immediately removed when they go OOB (no grace period)
                if (bounty.IsAbandoning)
                {
                    log.Info($"[CONTENDER] {leader.Name} went OOB while abandoning - fully removing from hunt");

                    ContenderMessages.MessageUnit(bounty, "You have left the hunting grounds and been removed from the hunt.", eChatType.CT_Important);

                    foreach (GamePlayer member in bounty.Members)
                        ContenderRoster.CleanupAndDisqualifyPlayer(member, null);
                    bountiesToRemove.Add(bounty);
                    return false;
                }

                if (bounty.CurrentViolationStartTime == 0)
                {
                    bounty.CurrentViolationStartTime = currentTime;
                    bounty.CurrentSeverity = severity;
                    bounty.InGracePeriod = true;
                    bounty.ViolationCount++;

                    string violationDesc = GetViolationDescription(leader);
                    string severityName = severity == OutOfBoundsSeverity.Severe ? $"SEVERE ({violationDesc})" : "MODERATE (beyond hunt boundary)";
                    log.Info($"[CONTENDER] {severityName} violation started - {leader.Name} ({leader.Realm}) in {leader.CurrentZone?.Description ?? "Unknown Zone"}");
                }

                int elapsedSeconds = (int)((currentTime - bounty.CurrentViolationStartTime) / 1000);
                int gracePeriod = GetGracePeriod(severity, bounty);
                int activeTimeout = GetActiveTimeout(severity);

                if (bounty.InGracePeriod)
                {
                    if (elapsedSeconds >= gracePeriod)
                    {
                        bounty.InGracePeriod = false;
                        log.Info($"[CONTENDER] Grace period expired for {leader.Name} - entering active timeout phase");
                    }
                }

                if (!bounty.InGracePeriod)
                {
                    int timeoutElapsed = elapsedSeconds - gracePeriod;
                    bounty.TotalOutOfBoundsTime = Math.Min(bounty.TotalOutOfBoundsTime + 1, Properties.CONTENDER_MAX_TOTAL_OOB_TIME);

                    if (bounty.TotalOutOfBoundsTime >= Properties.CONTENDER_MAX_TOTAL_OOB_TIME)
                    {
                        log.Info($"[CONTENDER] Cumulative OOB limit reached - {leader.Name} ({bounty.TotalOutOfBoundsTime}s total)");

                        ContenderMessages.MessageUnit(bounty, "You've strayed too far for too long. Your mark is lost.", eChatType.CT_Important);

                        foreach (GamePlayer member in bounty.Members)
                            ContenderRoster.CleanupAndDisqualifyPlayer(member, null);
                        bountiesToRemove.Add(bounty);
                        return false;
                    }

                    if (timeoutElapsed >= activeTimeout)
                    {
                        string violationDesc = GetViolationDescription(leader);
                        log.Info($"[CONTENDER] Active timeout expired - {leader.Name} disqualified for {violationDesc}");

                        ContenderMessages.MessageUnit(bounty, "You've abandoned the field. Your mark slips away.", eChatType.CT_Important);

                        foreach (GamePlayer member in bounty.Members)
                            ContenderRoster.CleanupAndDisqualifyPlayer(member, null);
                        bountiesToRemove.Add(bounty);
                        return false;
                    }

                    ContenderHuntState.IsOutOfBoundsMessagingOnCooldown(leader, out long lastOutOfBoundsMessage);

                    if (lastOutOfBoundsMessage + outofBoundsMessageCooldown * 1000 <= currentTime)
                    {
                        int timeLeft = activeTimeout - timeoutElapsed;
                        string violationDesc = GetViolationDescription(leader);
                        string message = $"WARNING: You are {violationDesc}. Return in {timeLeft}s or be disqualified. (Total OOB: {bounty.TotalOutOfBoundsTime}s / {Properties.CONTENDER_MAX_TOTAL_OOB_TIME}s)";

                        ContenderMessages.MessageUnit(bounty, message, eChatType.CT_Important);
                        ContenderHuntState.SetOutOfBoundsMessagingCooldown(leader, currentTime);
                    }
                }
                else
                {
                    ContenderHuntState.IsOutOfBoundsMessagingOnCooldown(leader, out long lastOutOfBoundsMessage);

                    if (lastOutOfBoundsMessage + outofBoundsMessageCooldown * 1000 <= currentTime)
                    {
                        int graceLeft = gracePeriod - elapsedSeconds;
                        string violationDesc = GetViolationDescription(leader);
                        string message = $"You are {violationDesc}. Grace period: {graceLeft}s remaining before penalties begin.";

                        ContenderMessages.MessageUnit(bounty, message, eChatType.CT_System);
                        ContenderHuntState.SetOutOfBoundsMessagingCooldown(leader, currentTime);
                    }
                }
            }
            else
            {
                if (bounty.CurrentViolationStartTime > 0)
                {
                    log.Info($"[CONTENDER] Player {leader.Name} ({leader.Realm}) returned to valid hunting grounds (violations: {bounty.ViolationCount}, total OOB: {bounty.TotalOutOfBoundsTime}s)");

                    bounty.CurrentViolationStartTime = 0;
                    bounty.CurrentSeverity = OutOfBoundsSeverity.Moderate;
                    bounty.InGracePeriod = false;
                    ContenderHuntState.ClearOutOfBoundsMessagingCooldown(leader);
                }
            }

            if (CheckStragglers(bounty, leader, currentTime))
            {
                log.Info($"[CONTENDER] Cumulative OOB limit reached by straggling - {leader.Name} ({bounty.TotalOutOfBoundsTime}s total)");

                ContenderMessages.MessageUnit(bounty, "You've strayed too far for too long. Your mark is lost.", eChatType.CT_Important);

                foreach (GamePlayer member in bounty.Members)
                    ContenderRoster.CleanupAndDisqualifyPlayer(member, null);
                bountiesToRemove.Add(bounty);
                return false;
            }

            // Validate assigned prey is still valid
            if (bounty.PreyUnit != null)
            {
                GamePlayer preyLeader = ContenderService.GetAnchor(bounty.PreyUnit) ?? bounty.PreyUnit.Leader;
                bool preyIsOffline = !ContenderService.IsUnitValid(bounty.PreyUnit);
                bool preyIsOOB = ContenderZones.IsPlayerOutOfBounds(preyLeader);

                // Immediately remove offline prey
                if (preyIsOffline)
                {
                    log.Info($"[CONTENDER] Prey {preyLeader.Name} disconnected - clearing from {leader.Name}'s hunt");
                    bounty.PreyUnit = null;
                }
                // Check if OOB prey
                else if (preyIsOOB)
                {
                    var preyBounty = bounty.PreyUnit;

                    if (preyBounty != null)
                    {
                        // Prey is an active contender - ensure their bounty is tracking OOB
                        if (preyBounty.CurrentViolationStartTime == 0)
                        {
                            // Not tracking yet - start OOB tracking on their contender bounty
                            preyBounty.CurrentViolationStartTime = currentTime;
                            preyBounty.CurrentSeverity = GetViolationSeverity(preyLeader);
                            preyBounty.InGracePeriod = true;
                            preyBounty.ViolationCount++;

                            string severityName = preyBounty.CurrentSeverity == OutOfBoundsSeverity.Severe ? "SEVERE (keep camping)" : "MODERATE (beyond hunt boundary)";
                            log.Info($"[CONTENDER] {severityName} violation started for prey-contender {preyLeader.Name} ({preyLeader.Realm}) in {preyLeader.CurrentZone?.Description ?? "Unknown Zone"}");
                        }
                        else
                        {
                            // Already tracking - check if grace period expired
                            long oobDuration = (currentTime - preyBounty.CurrentViolationStartTime) / 1000;
                            int gracePeriod = GetGracePeriod(preyBounty.CurrentSeverity, preyBounty);

                            if (oobDuration >= gracePeriod)
                            {
                                log.Info($"[CONTENDER] Prey-contender {preyLeader.Name} exceeded OOB grace ({oobDuration}s) - removing as prey from {leader.Name}");
                                bounty.PreyUnit = null;
                            }
                        }
                    }
                }
            }

            return true;
        }

        private static OutOfBoundsSeverity GetViolationSeverity(GamePlayer player)
        {
            // Darkness Falls = instant disqualification (Critical)
            if (player.CurrentZone != null && player.CurrentZone.ID == 249)
                return OutOfBoundsSeverity.Critical;

            // Check if player is near a keep = Severe violation
            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(player.CurrentRegionID))
            {
                if (player.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) < 3000)
                    return OutOfBoundsSeverity.Severe;
            }

            // Check if player is near a friendly guard NPC = Severe violation (guard camping)
            var nearbyGuards = player.GetNPCsInRadius(1000)
                .OfType<GameGuard>()
                .Where(guard => guard.Realm == player.Realm)
                .ToList();

            if (nearbyGuards.Any())
                return OutOfBoundsSeverity.Severe;

            // Check if player is in a portal zone = Severe violation (portal camping)
            if (ContenderZones.IsInPortalZone(player))
                return OutOfBoundsSeverity.Severe;

            // Default: outside 25k radius from Taskmaster = Moderate violation
            return OutOfBoundsSeverity.Moderate;
        }

        /// <summary>
        /// Get human-readable description of why player is out of bounds
        /// </summary>
        private static string GetViolationDescription(GamePlayer player)
        {
            // Check guards first (most specific)
            var nearbyGuards = player.GetNPCsInRadius(1000)
                .OfType<GameGuard>()
                .Where(guard => guard.Realm == player.Realm)
                .ToList();

            if (nearbyGuards.Any())
                return "near a friendly guard";

            // Check keeps
            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(player.CurrentRegionID))
            {
                if (player.GetDistanceTo(new Point3D(keep.X, keep.Y, keep.Z)) < 3000)
                    return "near a friendly keep";
            }

            // Check portal zones
            if (ContenderZones.IsInPortalZone(player))
                return "camping a portal zone";

            // Default to general boundary violation
            return "beyond hunt boundaries";
        }

        private static int GetGracePeriod(OutOfBoundsSeverity severity, ContenderBounty bounty)
        {
            // Critical violations have no grace period
            if (severity == OutOfBoundsSeverity.Critical)
                return 0;

            // Get base grace period from server properties
            int baseGrace = severity == OutOfBoundsSeverity.Severe
                ? Properties.CONTENDER_GRACE_KEEP_CAMPING
                : Properties.CONTENDER_GRACE_OUT_OF_RVR;

            // Reduce grace by 50% for each repeat violation (minimum 20 seconds)
            int reducedGrace = baseGrace;
            for (int i = 0; i < bounty.ViolationCount; i++)
            {
                reducedGrace = (int)(reducedGrace * 0.5);
            }

            return Math.Max(20, reducedGrace);
        }

        private static int GetActiveTimeout(OutOfBoundsSeverity severity)
        {
            // Critical violations have NO timeout (instant disqualification)
            if (severity == OutOfBoundsSeverity.Critical)
                return 0;

            // Get timeout from server properties
            return severity == OutOfBoundsSeverity.Severe
                ? Properties.CONTENDER_TIMEOUT_KEEP_CAMPING
                : Properties.CONTENDER_TIMEOUT_OUT_OF_RVR;
        }

        /// <summary>
        /// A member parked away from the unit is not hunting. After the moderate grace the whole unit takes the violation.
        /// Returns true when straggling pushed the unit over the cumulative out-of-bounds limit.
        /// </summary>
        private static bool CheckStragglers(ContenderBounty bounty, GamePlayer anchor, long currentTime)
        {
            if (bounty == null || anchor == null || bounty.Size <= 1)
                return false;

            int grace = GetGracePeriod(OutOfBoundsSeverity.Moderate, bounty);

            foreach (GamePlayer member in bounty.Members.ToList())
            {
                if (member == null)
                    continue;

                if (member == anchor || !member.IsAlive)
                {
                    bounty.StragglerSince.Remove(member);
                    bounty.StragglerPenalized.Remove(member);
                    continue;
                }

                bool straggling = member.CurrentRegionID != anchor.CurrentRegionID || member.GetDistanceTo(anchor) > STRAGGLER_RANGE;

                if (!straggling)
                {
                    bounty.StragglerSince.Remove(member);
                    bounty.StragglerPenalized.Remove(member);
                    continue;
                }

                if (!bounty.StragglerSince.TryGetValue(member, out long since))
                {
                    bounty.StragglerSince[member] = currentTime;
                    member.Out.SendMessage($"You have strayed from your band. Rejoin them within {grace}s or the hunt takes the penalty.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    continue;
                }

                if ((currentTime - since) / 1000 < grace)
                    continue;

                // The straggler penalty accrues cumulative out-of-bounds time directly; opening a
                // violation here would be wiped by the in-bounds branch of the bounds check.
                bounty.TotalOutOfBoundsTime = Math.Min(bounty.TotalOutOfBoundsTime + 1, Properties.CONTENDER_MAX_TOTAL_OOB_TIME);

                if (bounty.TotalOutOfBoundsTime >= Properties.CONTENDER_MAX_TOTAL_OOB_TIME)
                    return true;

                if (!bounty.StragglerPenalized.Add(member))
                    continue;

                bounty.ViolationCount++;

                log.Info($"[CONTENDER] MODERATE violation - {member.Name} strayed from {bounty.GetDisplayName()} for {grace}s (violations: {bounty.ViolationCount}, total OOB: {bounty.TotalOutOfBoundsTime}s)");

                ContenderMessages.MessageUnit(bounty, $"{member.Name} has strayed too far from the hunt. Your band takes the penalty.", eChatType.CT_Important);
            }

            return false;
        }

        private static void HandleCriticalViolation(ContenderBounty bounty, GamePlayer player, string violationType)
        {
            log.Info($"[CONTENDER] CRITICAL violation - {player.Name} ({player.Realm}) - {violationType} - Instant disqualification");

            ContenderMessages.MessageUnit(bounty, "You've entered forbidden ground. Your mark is forfeit.", eChatType.CT_Important);

            foreach (GamePlayer member in bounty.Members)
                ContenderRoster.CleanupAndDisqualifyPlayer(member, null);
        }
    }
}
