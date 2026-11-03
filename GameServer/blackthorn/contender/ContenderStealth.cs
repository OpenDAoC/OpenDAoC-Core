using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.PacketHandler;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Stealth-class detection and hunter/prey proximity tracking for the contender hunt.
    /// </summary>
    public static class ContenderStealth
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private const int STEALTH_PROXIMITY_RANGE = 3000; // Distance at which stealth grace period begins
        private const int STEALTH_GRACE_PERIOD_SECONDS = 120; // 2 minutes to perform stealth opener
        private const int STEALTH_DETECTION_BONUS_PER_MINUTE = 150; // Units of additional stealth detection per minute after grace

        /// <summary>
        /// Get the stealth detection bonus for a specific observer trying to detect a stealther.
        /// Returns bonus units to add to stealth detection range (0 if no bonus active).
        /// Works bidirectionally: if hunter OR prey is a stealther and they're avoiding combat, their opponent gets the bonus.
        /// </summary>
        public static int GetStealthDetectionBonus(GamePlayer observer, GamePlayer stealthTarget)
        {
            if (observer == null || stealthTarget == null)
                return 0;

            // Only applies if target is a stealth class
            if (!IsStealthClass(stealthTarget))
                return 0;

            // Find the bounty where these two players are in a hunting pair (unified system)
            List<ContenderBounty> bountySnapshot = ContenderHuntState.SnapshotBounties();

            // Check if observer is hunting the stealther
            ContenderBounty bounty = bountySnapshot.FirstOrDefault(b => b.Contains(observer) && b.PreyUnit != null && b.PreyUnit.Contains(stealthTarget));
            if (bounty == null)
            {
                // Check if stealther is hunting the observer
                bounty = bountySnapshot.FirstOrDefault(b => b.Contains(stealthTarget) && b.PreyUnit != null && b.PreyUnit.Contains(observer));
            }

            if (bounty == null || bounty.ProximityStartTime == 0 || bounty.InStealthGracePeriod)
                return 0;

            // Calculate bonus based on elapsed time after grace period
            long elapsedMs = GameLoop.GameLoopTime - bounty.ProximityStartTime - (STEALTH_GRACE_PERIOD_SECONDS * 1000);
            if (elapsedMs <= 0)
                return 0;

            int minutesAfterGrace = (int)(elapsedMs / 60000);
            int bonus = minutesAfterGrace * STEALTH_DETECTION_BONUS_PER_MINUTE;

            return Math.Min(bonus, 1500); // Cap at 1500 units (10 minutes after grace = max bonus)
        }

        /// <summary>
        /// Checks if a player is a stealth class (Infiltrator, Scout, Shadowblade, Hunter, Nightshade, Ranger).
        /// Stealth classes have separate queue and matching logic in the contender system.
        /// </summary>
        internal static bool IsStealthClass(GamePlayer player)
        {
            if (player == null || player.CharacterClass == null)
                return false;

            return (eCharacterClass)player.CharacterClass.ID is
                eCharacterClass.Infiltrator or
                eCharacterClass.Scout or
                eCharacterClass.Shadowblade or
                eCharacterClass.Hunter or
                eCharacterClass.Nightshade or
                eCharacterClass.Ranger;
        }

        private static bool UnitHasStealthClass(ContenderBounty unit)
        {
            return unit != null && unit.Members.Any(IsStealthClass);
        }

        internal static void UpdateProximity(ContenderBounty bounty, long currentTime)
        {
            // STEALTH PROXIMITY TRACKING - Prevent stealthers from kiting indefinitely
            // Only track if either hunter or prey is a stealth class
            if (bounty.PreyUnit != null && (UnitHasStealthClass(bounty) || UnitHasStealthClass(bounty.PreyUnit)))
            {
                double distance = ContenderService.GetUnitDistance(bounty, bounty.PreyUnit);
                bool inProximityRange = distance <= STEALTH_PROXIMITY_RANGE;

                if (inProximityRange)
                {
                    // Start proximity timer if not already tracking
                    if (bounty.ProximityStartTime == 0)
                    {
                        bounty.ProximityStartTime = currentTime;
                        bounty.InStealthGracePeriod = true;
                        log.Info($"[CONTENDER:STEALTH] Proximity tracking started for {bounty.GetDisplayName()} <-> {bounty.PreyUnit.GetDisplayName()} (distance: {distance:N0}u)");
                    }

                    // Check if grace period has expired
                    long proximityDuration = (currentTime - bounty.ProximityStartTime) / 1000;
                    if (bounty.InStealthGracePeriod && proximityDuration >= STEALTH_GRACE_PERIOD_SECONDS)
                    {
                        bounty.InStealthGracePeriod = false;
                        log.Info($"[CONTENDER:STEALTH] Grace period expired for {bounty.GetDisplayName()} <-> {bounty.PreyUnit.GetDisplayName()} - enhanced detection now active");

                        if (UnitHasStealthClass(bounty))
                        {
                            ContenderMessages.MessageUnit(bounty, "You've lingered too long in proximity. Your opponent's senses sharpen.", eChatType.CT_Important);
                            ContenderMessages.MessageUnit(bounty.PreyUnit, "Your opponent hesitates. Your senses sharpen, making them easier to detect.", eChatType.CT_System);
                        }

                        if (UnitHasStealthClass(bounty.PreyUnit))
                        {
                            ContenderMessages.MessageUnit(bounty.PreyUnit, "You've lingered too long in proximity. Your opponent's senses sharpen.", eChatType.CT_Important);
                            ContenderMessages.MessageUnit(bounty, "Your opponent hesitates. Your senses sharpen, making them easier to detect.", eChatType.CT_System);
                        }
                    }

                    // Send periodic warnings during grace period
                    if (bounty.InStealthGracePeriod && bounty.LastProximityMessageTime + 30000 <= currentTime)
                    {
                        int timeLeft = STEALTH_GRACE_PERIOD_SECONDS - (int)proximityDuration;
                        if (timeLeft > 0 && timeLeft <= 60) // Only warn in last minute
                        {
                            if (UnitHasStealthClass(bounty))
                                ContenderMessages.MessageUnit(bounty, $"Proximity warning: {timeLeft}s until enhanced detection activates.", eChatType.CT_System);

                            if (UnitHasStealthClass(bounty.PreyUnit))
                                ContenderMessages.MessageUnit(bounty.PreyUnit, $"Proximity warning: {timeLeft}s until enhanced detection activates.", eChatType.CT_System);
                        }
                        bounty.LastProximityMessageTime = currentTime;
                    }
                }
                // Once proximity tracking starts, it persists until hunt ends (no reset when players move apart)
            }
        }
    }
}
