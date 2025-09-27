using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using DOL.AI.Brain;
using DOL.Events;

namespace DOL.GS
{

    /// <summary>
    /// Tracks when mobs were last killed to determine probability for exploration items
    /// </summary>
    public static class ExplorationKillTracker
    { 
        private static readonly double MAX_DROP_DAYS = 10.0; // 10 days for 100% chance

  
        
        
        /// <summary>
        /// Calculate the exploration item drop chance for a mob based on time since last kill
        /// Returns a value between 0.0 (0%) and 1.0 (100%)
        /// </summary>
        public static double CalculateDropChance(GameNPC mob, GameLiving killer)
        {
            if (mob == null) return 0.0;

            // Basic eligibility checks
            if (mob.Level < 5) return 0.0; // Only generate items for mobs level 5+
            if (mob.Brain is IControlledBrain) return 0.0; // Don't generate for player pets
            if (string.IsNullOrEmpty(mob.Name)) return 0.0; // Don't generate for unnamed mobs
            
            if (mob.IsNamed)
            {
                return (ConColor)killer.GetCharacterConLevel(mob) switch
                {
                    ConColor.GREY or ConColor.GREEN or ConColor.BLUE => 0.125,
                    ConColor.YELLOW => 0.25,
                    ConColor.ORANGE => 0.5,
                    ConColor.RED => 0.75,
                    ConColor.PURPLE => 1.0,
                    _ => 0.0
                };
            }

            var currentUnix = TimeProvider.System.GetUtcNow().ToUnixTimeSeconds();
            long timeSinceLastKillSeconds = currentUnix - mob.LastKilledTime;

            // Apply the scaling curve
            return CalculateScalingChance(timeSinceLastKillSeconds);
        }
        
        /// <summary>
        /// Calculate the scaling chance based on seconds since last kill
        /// </summary>
        private static double CalculateScalingChance(long seconds)
        {
            return (seconds / 3600) * 0.02; //2% chance every hour
            /*

            // Extreme back-weighting:
            // - Days 0-5: 0% chance (flat zero)
            // - Days 5-6: Initial slow growth to ~5%
            // - Days 6-10: Accelerated growth from 5% to 100%
    
            if (days < 6.0)
            {
                // Day 5-6: Very slow initial growth
                double progress = days - 5.0; // 0-1 for days 5-6
                return 0.05 * progress; // Linear to ~5% by day 6
            }
            else
            {
                // Days 6-10: Accelerated growth from 5% to 100%
                double progress = (days - 6.0) / 4.0; // 0-1 for days 6-10
        
                // Use power curve for aggressive acceleration
                double powerProgress = Math.Pow(progress, 3); // Cubic curve
                return 0.05 + (0.95 * powerProgress); // 5% + remaining 95% with power curve
            }*/
        }
        
        /// <summary>
        /// Check if a mob is eligible for exploration items (basic checks only)
        /// For probability, use CalculateDropChance instead
        /// </summary>
        public static bool IsMobEligibleForExplorationItem(GameNPC mob)
        {
            return CalculateDropChance(mob) > 0.0;
        }
        
        /// <summary>
        /// Roll for exploration item drop based on calculated probability
        /// </summary>
        public static bool RollForExplorationDrop(GameNPC mob)
        {
            double chance = CalculateDropChance(mob);
            if (chance <= 0.0) return false;
            
            return Util.RandomDouble() < chance;
        }
         
            
        
        /// <summary>
        /// Get a breakdown of the chance curve for debugging
        /// </summary>
        public static string GetChanceCurveInfo()
        {
            var info = new System.Text.StringBuilder();
            info.AppendLine("Exploration Drop Chance Curve:");
            
            for (int day = 0; day <= 10; day++)
            {
                double chance = CalculateScalingChance(day);
                info.AppendLine($"Day {day}: {chance:P1}");
            }
            
            return info.ToString();
        }
    }
} 