using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Cycle participation tracking and every realm point payout of the contender hunt.
    /// </summary>
    public static class ContenderRewards
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // Cycle-based reward tracking (15-minute cycles)
        private static readonly Dictionary<string, ContenderCycleStats> _cycleStats = new(); // Key: PlayerName_Realm
        private static readonly Lock _cycleStatsLock = new();

        // Cycle reward configuration
        private const int CYCLE_BASE_PARTICIPATION_AWARD = 50; // Base RP per credited participation (win OR loss)
        private const int CYCLE_POOL_PER_PARTICIPANT = 50; // RP added to top hunter pool per active participant
        private const int CYCLE_POOL_PER_KILL = 15; // RP added to top hunter pool per kill across all hunters
        private const int CYCLE_TOP_HUNTER_COUNT = 5; // Top N hunters get bonus from pool

        /// <summary>
        /// Gets or creates cycle stats for a player. Thread-safe.
        /// </summary>
        internal static ContenderCycleStats GetOrCreateCycleStats(GamePlayer player)
        {
            string key = $"{player.Name}_{(int)player.Realm}";

            lock (_cycleStatsLock)
            {
                if (!_cycleStats.ContainsKey(key))
                {
                    _cycleStats[key] = new ContenderCycleStats(player.Name, player.Realm);
                }

                // Mark as participating this cycle if they're an active hunter
                if (ContenderHuntState.PlayerIsActive(player))
                {
                    _cycleStats[key].ParticipatedThisCycle = true;
                }

                return _cycleStats[key];
            }
        }

        /// <summary>
        /// Reads a player's cycle stats without creating them. Thread-safe.
        /// </summary>
        internal static bool TryGetCycleStats(GamePlayer player, out ContenderCycleStats stats)
        {
            lock (_cycleStatsLock)
            {
                string key = $"{player.Name}_{(int)player.Realm}";
                return _cycleStats.TryGetValue(key, out stats);
            }
        }

        /// <summary>
        /// Drops a player's cycle stats when their session ends.
        /// </summary>
        internal static void ClearSessionStats(GamePlayer player)
        {
            string cycleKey = $"{player.Name}_{(int)player.Realm}";

            lock (_cycleStatsLock)
            {
                _cycleStats.Remove(cycleKey);
            }
        }

        /// <summary>
        /// Process and award cycle-based rewards at the end of each 15-minute hunting cycle.
        /// Awards base participation RP to all participants and distributes bonus pool to top hunters.
        /// Both awards are scaled down by realm rank using exponential decay.
        /// </summary>
        internal static void ProcessCycleRewards()
        {
            List<ContenderCycleStats> cycleStatsSnapshot;
            lock (_cycleStatsLock)
            {
                cycleStatsSnapshot = new List<ContenderCycleStats>(_cycleStats.Values);
            }

            // Filter to only participants who were active this cycle
            var participants = cycleStatsSnapshot
                .Where(stats => stats.ParticipatedThisCycle)
                .ToList();

            if (!participants.Any())
            {
                log.Info("[CONTENDER:CYCLE] No participants this cycle - skipping rewards");
                return;
            }

            // Build efficient player lookup from bounty collections
            var playerLookup = BuildPlayerLookup();

            // Calculate total cycle kills and participations across all participants
            int totalCycleKills = participants.Sum(p => p.KillsThisCycle);
            int totalParticipations = participants.Sum(p => p.ValidParticipationsThisCycle);

            // Calculate the bonus pool for top hunters (reduced ceiling)
            int bonusPool = (CYCLE_POOL_PER_PARTICIPANT * participants.Count) + (CYCLE_POOL_PER_KILL * totalCycleKills);

            log.Info($"[CONTENDER:CYCLE] Processing rewards for {participants.Count} participants, {totalParticipations} participations, {totalCycleKills} kills, bonus pool: {bonusPool} RP");

            // Get top hunters sorted by kills
            var topHunters = participants
                .Where(p => p.KillsThisCycle > 0)
                .OrderByDescending(p => p.KillsThisCycle)
                .ThenBy(p => p.PlayerName) // Tiebreaker
                .Take(CYCLE_TOP_HUNTER_COUNT)
                .ToList();

            // Calculate pool distribution weights (proportional to kills)
            int totalTopHunterKills = topHunters.Sum(h => h.KillsThisCycle);
            var poolDistribution = new Dictionary<string, int>();

            if (totalTopHunterKills > 0)
            {
                foreach (var hunter in topHunters)
                {
                    double proportion = (double)hunter.KillsThisCycle / totalTopHunterKills;
                    int poolShare = (int)Math.Round(bonusPool * proportion);
                    poolDistribution[hunter.GetStatsKey()] = poolShare;
                }
            }

            // Award RP to all participants
            foreach (var stats in participants)
            {
                // Find the actual player object using efficient lookup
                if (!playerLookup.TryGetValue(stats.GetStatsKey(), out GamePlayer player))
                    continue;

                if (player == null || player.Client?.IsPlaying != true)
                    continue;

                // Calculate base participation award (per credited participation - wins AND losses)
                int baseAward = CYCLE_BASE_PARTICIPATION_AWARD * stats.ValidParticipationsThisCycle;

                // Apply RR scaling to base award
                baseAward = ApplyRealmRankScaling(baseAward, player.RealmLevel);

                // Award base participation RP
                if (baseAward > 0)
                {
                    player.GainRealmPoints(baseAward, false, false);
                }

                // Check if this player is in top hunters and award bonus pool share
                int poolBonus = 0;
                if (poolDistribution.TryGetValue(stats.GetStatsKey(), out int rawPoolShare))
                {
                    // Apply RR scaling to pool bonus
                    poolBonus = ApplyRealmRankScaling(rawPoolShare, player.RealmLevel);

                    if (poolBonus > 0)
                    {
                        player.GainRealmPoints(poolBonus, false, false);
                    }
                }

                // Send summary message to player
                int totalAward = baseAward + poolBonus;
                if (totalAward > 0)
                {
                    string message = poolBonus > 0
                        ? $"Cycle Complete: {totalAward} RP ({baseAward} base + {poolBonus} bonus) - {stats.ValidParticipationsThisCycle} fights, {stats.KillsThisCycle} wins"
                        : $"Cycle Complete: {totalAward} RP - {stats.ValidParticipationsThisCycle} fights this cycle";

                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }

                log.Info($"[CONTENDER:CYCLE] Awarded {player.Name} (RR{player.RealmLevel}): {totalAward} RP (base: {baseAward}, pool: {poolBonus}, participations: {stats.ValidParticipationsThisCycle}, kills: {stats.KillsThisCycle})");
            }

            // Award Frontier Participation points
            var topHunterKeys = new HashSet<string>(topHunters.Select(h => h.GetStatsKey()));
            foreach (var stats in participants)
            {
                if (!playerLookup.TryGetValue(stats.GetStatsKey(), out GamePlayer player))
                    continue;

                // Top 5 hunters get max participation (100), others get half (50)
                int participationAward = topHunterKeys.Contains(stats.GetStatsKey()) ? 100 : 50;
                FrontierParticipationService.AwardContenderCycleParticipation(player, participationAward);
            }

            // Broadcast top hunter leaderboard to all active hunters
            if (topHunters.Any())
            {
                BroadcastTopHunters(topHunters);
            }

            // Clear cycle stats: reset active hunters, remove entries for players no longer active
            lock (_cycleStatsLock)
            {
                var activeKeys = new HashSet<string>();

                foreach (var bounty in ContenderHuntState.SnapshotBounties())
                {
                    foreach (var member in bounty.Members)
                    {
                        if (member != null)
                            activeKeys.Add($"{member.Name}_{(int)member.Realm}");
                    }
                }

                var keysToRemove = new List<string>();
                foreach (var kvp in _cycleStats)
                {
                    if (activeKeys.Contains(kvp.Key))
                        kvp.Value.Reset();
                    else
                        keysToRemove.Add(kvp.Key);
                }

                foreach (var key in keysToRemove)
                    _cycleStats.Remove(key);
            }

            log.Info($"[CONTENDER:CYCLE] Cycle rewards complete - stats reset for next cycle");
        }

        /// <summary>
        /// Build efficient player lookup from bounty collection.
        /// Much faster than querying ClientService for each participant.
        /// </summary>
        private static Dictionary<string, GamePlayer> BuildPlayerLookup()
        {
            var lookup = new Dictionary<string, GamePlayer>();

            foreach (var bounty in ContenderHuntState.SnapshotBounties())
            {
                foreach (var member in bounty.Members)
                {
                    if (member != null)
                        lookup[$"{member.Name}_{(int)member.Realm}"] = member;
                }
            }

            return lookup;
        }

        /// <summary>
        /// Apply realm rank scaling to RP awards using exponential decay.
        /// Scaling starts at RR41 and becomes very small by RR60+.
        /// </summary>
        private static int ApplyRealmRankScaling(int baseRP, int realmRank)
        {
            return realmRank switch
            {
                >= 60 => 1, // RR60+ gets minimal (1 RP)
                <= 40 => baseRP, // RR40 and below gets full award
                _ => (int)(baseRP * Math.Exp(-0.23 * (realmRank - 40))) // RR41-59 exponential decay
            };
        }

        /// <summary>
        /// Broadcast the top hunter leaderboard to all active hunters
        /// </summary>
        private static void BroadcastTopHunters(List<ContenderCycleStats> topHunters)
        {
            // Build trophy message
            var trophyMessage = "=== CYCLE COMPLETE - TOP HUNTERS ===\n";

            for (int i = 0; i < topHunters.Count; i++)
            {
                var hunter = topHunters[i];
                string medal = i switch
                {
                    0 => "1st",
                    1 => "2nd",
                    2 => "3rd",
                    3 => "4th",
                    4 => "5th",
                    _ => $"{i + 1}th"
                };

                trophyMessage += $"{medal}: {hunter.PlayerName} ({ContenderMessages.GetRealmDisplayName(hunter.Realm)}) - {hunter.KillsThisCycle} kills\n";
            }

            // Broadcast to all active hunters
            foreach (var bounty in ContenderHuntState.SnapshotBounties())
            {
                ContenderMessages.MessageUnit(bounty, trophyMessage, eChatType.CT_Broadcast);
            }

            log.Info($"[CONTENDER:CYCLE] Top hunters broadcast: {string.Join(", ", topHunters.Select(h => $"{h.PlayerName}:{h.KillsThisCycle}"))}");
        }

        /// <summary>
        /// Calculate RP reward based on base reward, damage percentage, rank multiplier, and optional scaling factor
        /// </summary>
        /// <param name="baseReward">Base RP reward amount</param>
        /// <param name="damagePercent">Percentage of damage dealt (0.0 to 1.0)</param>
        /// <param name="rankMultiplier">Rank bonus multiplier</param>
        /// <param name="scalingFactor">Optional scaling factor (default 1.0 for full reward)</param>
        /// <returns>Calculated RP reward</returns>
        internal static int CalculateRPReward(int baseReward, double damagePercent, double rankMultiplier, double scalingFactor = 1.0)
        {
            // Ensure damage percentage is within valid range
            damagePercent = Math.Max(0.0, Math.Min(1.0, damagePercent));

            // Calculate reward: Base * Damage * Rank Bonus * Scaling
            double calculatedReward = baseReward * damagePercent * rankMultiplier * scalingFactor;

            // Ensure minimum reward of 1 RP if any damage was dealt
            if (damagePercent > 0 && calculatedReward < 1)
            {
                calculatedReward = 1;
            }

            return (int)Math.Round(calculatedReward);
        }

        /// <summary>
        /// Appended to a reward message when outside help reduced the payout.
        /// </summary>
        internal static string GetAddInNote(double addInFactor)
        {
            return addInFactor < 1.0 ? $" Outside help cut this reward to {addInFactor:P0}." : string.Empty;
        }

        internal static void PayEngagementSide(IEnumerable<GamePlayer> engaged, double roleFactor, int enemySize, int ownSize, string prefix, double addInFactor)
        {
            if (ownSize <= 0)
                ownSize = 1;

            foreach (GamePlayer member in engaged.ToList())
            {
                if (member == null) continue;

                double rankMultiplier = ContenderReputation.GetRankMultiplier(member);
                int reward = CalculateRPReward(Properties.CONTENDER_BASE_REWARD, 1.0, rankMultiplier, roleFactor * enemySize / (double)ownSize);

                if (reward <= 0)
                {
                    member.Out.SendMessage($"{prefix}{GetAddInNote(addInFactor)}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    continue;
                }

                member.GainRealmPoints(reward, false, false);
                member.Out.SendMessage($"{prefix} You receive {reward} realm points. (Rank bonus: {rankMultiplier:F2}x){GetAddInNote(addInFactor)}",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }
    }

    /// <summary>
    /// Tracks individual player statistics for a 15-minute contender hunting cycle.
    /// Used for supplemental cycle-based rewards that complement per-kill RP awards.
    /// </summary>
    public class ContenderCycleStats
    {
        public string PlayerName { get; set; }
        public eRealm Realm { get; set; }
        public int KillsThisCycle { get; set; } // Wins only - used for top hunter pool distribution
        public int ValidParticipationsThisCycle { get; set; } // Credited wins AND losses - used for base award
        public bool ParticipatedThisCycle { get; set; }

        public ContenderCycleStats(string playerName, eRealm realm)
        {
            PlayerName = playerName;
            Realm = realm;
            KillsThisCycle = 0;
            ValidParticipationsThisCycle = 0;
            ParticipatedThisCycle = false;
        }

        public void Reset()
        {
            KillsThisCycle = 0;
            ValidParticipationsThisCycle = 0;
            ParticipatedThisCycle = false;
        }

        public string GetStatsKey()
        {
            return $"{PlayerName}_{(int)Realm}";
        }
    }
}
