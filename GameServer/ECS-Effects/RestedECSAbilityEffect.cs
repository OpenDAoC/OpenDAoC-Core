using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// ECS Ability Effect for Rested experience bonus
    /// </summary>
    public class RestedECSAbilityEffect : ECSGameAbilityEffect
    {
        public override ushort Icon => 520; // Using a suitable icon ID for rested effect
        public override string Name => "Rested";
        public override bool HasPositiveEffect => true;  

        public RestedECSAbilityEffect(ECSGameEffectInitParams initParams) : base(initParams)
        {
            EffectType = eEffect.Rested;
            Duration = 0; // Permanent effect, no duration
            //AllowWhileDead = true; // Allow the effect to persist even when dead
        }

        public override void OnStartEffect()
        {
            // Optional: Send a message when the effect starts
            if (OwnerPlayer != null && OwnerPlayer.RestedExperience.RestedBuffer > 0)
            {
                string message = OwnerPlayer.Level < RestedExperienceUtil.MINIMUM_XP_LEVEL
                    ? $"You are feeling rested. Your experience bonus unlocks at level {RestedExperienceUtil.MINIMUM_XP_LEVEL}."
                    : "You are feeling rested and will receive bonus experience, realm points, and bounty points.";
                OwnerPlayer.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        public override void OnStopEffect()
        {
            // Don't show message when effect is stopped - this is handled in the experience gain methods
            // The effect is permanent and should not be stopped unless the player is removed from the world
        }

        /// <summary>
        /// Provides detailed information about the rested effect, similar to the /rested command
        /// </summary>
        /// <returns>List of strings containing the delve information</returns>
        public override List<string> DelveInfo()
        {
            List<string> delveInfo = new List<string>();
            
            if (OwnerPlayer == null)
                return delveInfo;

            var rested = OwnerPlayer.RestedExperience;
            
            // Calculate percentage remaining
            double percentage = RestedExperienceUtil.GetBufferPercentage(OwnerPlayer);
            delveInfo.Add($"You are rested.");
            delveInfo.Add("Your realm point and bounty point gains are increased by 50%.");
            delveInfo.Add($"From level {RestedExperienceUtil.MINIMUM_XP_LEVEL}, you also gain 50% bonus experience.");
            delveInfo.Add($"You also gain 50% craft speed and extra skill points for crafting under 1000 skill.");
            delveInfo.Add($" ");
            delveInfo.Add($"This boost lasts as long as your rested buffer is active.");
            delveInfo.Add($"The buffer reaches 100% after not logging in for {RestedExperienceUtil.GetHoursToFillBuffer(OwnerPlayer) / 24:F0} days.");
            delveInfo.Add($" ");
            delveInfo.Add($"Your entire rested buffer can be depleted by a single resource, such as earning only XP.");
            delveInfo.Add($"So choose your activities wisely.");
            delveInfo.Add($" ");
            delveInfo.Add($" ");
            delveInfo.Add($"Rested Buffer: {percentage:F1}% remaining");
            /*
            if (rested.RestedBuffer > 0)
            {
                // Calculate estimated rewards
                long xpPerKill = RestedExperienceUtil.GetXpForLevel(OwnerPlayer.Level);
                long estXP = (long)(rested.RestedBuffer / ((double)RestedExperienceUtil.MAX_RESTED_BUFFER / (xpPerKill * 50)));
                long estRP = (long)(rested.RestedBuffer / ((double)RestedExperienceUtil.MAX_RESTED_BUFFER / (1000 * 5)));
                long estBP = (long)(rested.RestedBuffer / ((double)RestedExperienceUtil.MAX_RESTED_BUFFER / (100 * 50)));
                long estCraft = (long)(rested.RestedBuffer / ((double)RestedExperienceUtil.MAX_RESTED_BUFFER / 125));

                delveInfo.Add("This is worth approximately:");
                delveInfo.Add($"  XP: {estXP:N0}");
                delveInfo.Add($"  RP: {estRP:N0}");
                delveInfo.Add($"  BP: {estBP:N0}");
                delveInfo.Add($"  Crafting: {estCraft:N0}");
            }
            else
            {
                delveInfo.Add("No rested bonus available.");
                delveInfo.Add("Log out for an extended period to accumulate rested experience.");
            }*/

            delveInfo.Add($"Last Logout: {(rested.LastLogoutTime == DateTime.MinValue ? "Never" : rested.LastLogoutTime.ToString("g"))}");

            return delveInfo;
        }

        /// <summary>
        /// Updates the effect when the rested buffer changes
        /// </summary>
        public void UpdateRestedStatus()
        {
            if (OwnerPlayer == null)
                return;

            // Check if the rested buffer has been depleted
            if (OwnerPlayer.RestedExperience.RestedBuffer <= 0 && !IsDisabled)
            {
                // The effect should be disabled when there's no buffer
                Disable();
            }
            else if (OwnerPlayer.RestedExperience.RestedBuffer > 0 && IsDisabled)
            {
                // The effect should be enabled when there's buffer available
                Enable();
            }
        }
    }
} 