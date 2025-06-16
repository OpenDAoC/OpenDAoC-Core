using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using DOL.AI.Brain;
using DOL.Events;

namespace DOL.GS
{
    /// <summary>
    /// Efficient key for tracking individual mob instances
    /// </summary>
    public readonly struct MobTrackingKey : IEquatable<MobTrackingKey>
    {
        public readonly int SpawnX;
        public readonly int SpawnY;
        public readonly int SpawnZ;
        public readonly ushort RegionId;
        public readonly int NameHashCode;
        public readonly byte Level;
        
        public MobTrackingKey(GameNPC mob)
        {
            // Use spawn point for unique identification, fallback to current position
            if (mob.SpawnPoint.X != 0 || mob.SpawnPoint.Y != 0)
            {
                SpawnX = mob.SpawnPoint.X;
                SpawnY = mob.SpawnPoint.Y;
                SpawnZ = mob.SpawnPoint.Z;
            }
            else
            {
                SpawnX = mob.X;
                SpawnY = mob.Y;
                SpawnZ = mob.Z;
            }
            
            RegionId = mob.CurrentRegionID;
            NameHashCode = mob.Name?.GetHashCode() ?? 0;
            Level = mob.Level;
        }
        
        public bool Equals(MobTrackingKey other)
        {
            return SpawnX == other.SpawnX &&
                   SpawnY == other.SpawnY &&
                   SpawnZ == other.SpawnZ &&
                   RegionId == other.RegionId &&
                   NameHashCode == other.NameHashCode &&
                   Level == other.Level;
        }
        
        public override bool Equals(object obj)
        {
            return obj is MobTrackingKey other && Equals(other);
        }
        
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = SpawnX;
                hash = (hash * 397) ^ SpawnY;
                hash = (hash * 397) ^ SpawnZ;
                hash = (hash * 397) ^ RegionId.GetHashCode();
                hash = (hash * 397) ^ NameHashCode;
                hash = (hash * 397) ^ Level.GetHashCode();
                return hash;
            }
        }
        
        public static bool operator ==(MobTrackingKey left, MobTrackingKey right)
        {
            return left.Equals(right);
        }
        
        public static bool operator !=(MobTrackingKey left, MobTrackingKey right)
        {
            return !left.Equals(right);
        }
        
        public override string ToString()
        {
            return $"MobKey({SpawnX},{SpawnY},{SpawnZ},R{RegionId},L{Level},H{NameHashCode})";
        }
    }

    /// <summary>
    /// Tracks when mobs were last killed to determine probability for exploration items
    /// </summary>
    public static class ExplorationKillTracker
    {
        private static readonly ConcurrentDictionary<MobTrackingKey, DateTime> _lastKillTimes = new();
        private static readonly TimeSpan MAX_TRACKING_TIME = TimeSpan.FromDays(12); // Track for 12 days, cleanup after
        private static readonly double MAX_DROP_DAYS = 10.0; // 10 days for 100% chance
        private static Timer _cleanupTimer;
        
        /// <summary>
        /// Initialize the kill tracker
        /// </summary>
        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            // Clean up old entries every 6 hours
            _cleanupTimer = new Timer(CleanupOldEntries, null, TimeSpan.FromHours(6), TimeSpan.FromHours(6));
        }
        
        /// <summary>
        /// Record that a mob was killed
        /// </summary>
        public static void RecordMobKill(GameNPC mob)
        {
            if (mob == null) return;
            
            MobTrackingKey key = new MobTrackingKey(mob);
            _lastKillTimes[key] = DateTime.UtcNow;
        }
        
        /// <summary>
        /// Calculate the exploration item drop chance for a mob based on time since last kill
        /// Returns a value between 0.0 (0%) and 1.0 (100%)
        /// </summary>
        public static double CalculateDropChance(GameNPC mob)
        {
            if (mob == null) return 0.0;
            
            // Basic eligibility checks
            if (mob.Level < 5) return 0.0; // Only generate items for mobs level 5+
            if (mob.Brain is IControlledBrain) return 0.0; // Don't generate for player pets
            if (string.IsNullOrEmpty(mob.Name)) return 0.0; // Don't generate for unnamed mobs
            
            MobTrackingKey key = new MobTrackingKey(mob);
            
            if (!_lastKillTimes.TryGetValue(key, out DateTime lastKill))
            {
                // Never been killed before, 0% chance (just spawned)
                return 0.0;
            }
            
            double daysSinceKill = (DateTime.UtcNow - lastKill).TotalDays;
            
            // Apply the scaling curve
            return CalculateScalingChance(daysSinceKill);
        }
        
        /// <summary>
        /// Calculate the scaling chance based on days since last kill
        /// Curve is weighted toward the back half (days 5-10)
        /// </summary>
        private static double CalculateScalingChance(double days)
        {
            // Clamp to valid range
            if (days <= 5.0) return 0.0; // Flat 0% for first 5 days
            if (days >= MAX_DROP_DAYS) return 1.0;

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
            }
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
        /// Check if a specific mob instance has been killed recently (for testing/debugging)
        /// </summary>
        public static bool HasMobBeenKilledRecently(GameNPC mob)
        {
            if (mob == null) return false;
            
            MobTrackingKey key = new MobTrackingKey(mob);
            
            if (!_lastKillTimes.TryGetValue(key, out DateTime lastKill))
            {
                return false; // Never been killed
            }
            
            return DateTime.UtcNow - lastKill <= TimeSpan.FromDays(1); // "Recently" = within 1 day
        }
        
        /// <summary>
        /// Reset the kill timer for a specific mob (for GM testing)
        /// </summary>
        public static bool ResetMobKillTimer(GameNPC mob)
        {
            if (mob == null) return false;
            
            MobTrackingKey key = new MobTrackingKey(mob);
            return _lastKillTimes.TryRemove(key, out _);
        }
        
        /// <summary>
        /// Get the last kill time for a specific mob (for debugging)
        /// </summary>
        public static DateTime? GetLastKillTime(GameNPC mob)
        {
            if (mob == null) return null;
            
            MobTrackingKey key = new MobTrackingKey(mob);
            
            if (_lastKillTimes.TryGetValue(key, out DateTime lastKill))
            {
                return lastKill;
            }
            
            return null;
        }
        
        /// <summary>
        /// Set a specific kill time for a mob (for GM testing)
        /// </summary>
        public static void SetMobKillTime(GameNPC mob, DateTime killTime)
        {
            if (mob == null) return;
            
            MobTrackingKey key = new MobTrackingKey(mob);
            _lastKillTimes[key] = killTime;
        }
        
        /// <summary>
        /// Clean up old entries that are no longer needed
        /// </summary>
        private static void CleanupOldEntries(object state)
        {
            DateTime cutoffTime = DateTime.UtcNow - MAX_TRACKING_TIME;
            
            var keysToRemove = new List<MobTrackingKey>();
            foreach (var kvp in _lastKillTimes)
            {
                if (kvp.Value < cutoffTime)
                {
                    keysToRemove.Add(kvp.Key);
                }
            }
            
            foreach (MobTrackingKey key in keysToRemove)
            {
                _lastKillTimes.TryRemove(key, out _);
            }
        }
        
        /// <summary>
        /// Get debug information about tracked mobs
        /// </summary>
        public static string GetDebugInfo()
        {
            return $"Tracking {_lastKillTimes.Count} individual mob kill times. Max drop time: {MAX_DROP_DAYS} days.";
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