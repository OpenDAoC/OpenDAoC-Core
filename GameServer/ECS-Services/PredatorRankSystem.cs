using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Combat Rank enum - 10 tiers of progression in the Predator system
    /// </summary>
    public enum CombatRank
    {
        Rank1 = 1,
        Rank2 = 2,
        Rank3 = 3,
        Rank4 = 4,
        Rank5 = 5,
        Rank6 = 6,
        Rank7 = 7,
        Rank8 = 8,
        Rank9 = 9,
        Rank10 = 10
    }

    /// <summary>
    /// Configuration for combat rank system in Predator - defines requirements, bonuses, and realm-specific names
    /// </summary>
    public static class CombatRankConfig
    {
        // Rank requirements - TotalKills needed to achieve each rank
        // TODO: User will define final values
        public static readonly Dictionary<CombatRank, int> RankRequirements = new()
        {
            { CombatRank.Rank1, 0 },
            { CombatRank.Rank2, 5 },
            { CombatRank.Rank3, 15 },
            { CombatRank.Rank4, 30 },
            { CombatRank.Rank5, 50 },
            { CombatRank.Rank6, 75 },
            { CombatRank.Rank7, 105 },
            { CombatRank.Rank8, 140 },
            { CombatRank.Rank9, 180 },
            { CombatRank.Rank10, 225 }
        };

        // Realm-specific rank names
        public static readonly Dictionary<eRealm, Dictionary<CombatRank, string>> RankNames = new()
        {
            // ALBION - Chivalric/Tournament Theme
            {
                eRealm.Albion, new Dictionary<CombatRank, string>
                {
                    { CombatRank.Rank1, "Squire of the Challenge" },
                    { CombatRank.Rank2, "Challenger" },
                    { CombatRank.Rank3, "Tourney Knight" },
                    { CombatRank.Rank4, "Champion's Blade" },
                    { CombatRank.Rank5, "Master of Arms" },
                    { CombatRank.Rank6, "Knight Exemplar" },
                    { CombatRank.Rank7, "Lance of the Realm" },
                    { CombatRank.Rank8, "Dragonslayer" },
                    { CombatRank.Rank9, "King's Champion" },
                    { CombatRank.Rank10, "Lionheart" }
                }
            },
            // HIBERNIA - Celtic/Druidic/Nature Theme
            {
                eRealm.Hibernia, new Dictionary<CombatRank, string>
                {
                    { CombatRank.Rank1, "Cub of the Wild" },
                    { CombatRank.Rank2, "Pathwalker" },
                    { CombatRank.Rank3, "Moonstalker" },
                    { CombatRank.Rank4, "Thornweaver" },
                    { CombatRank.Rank5, "Stag's Herald" },
                    { CombatRank.Rank6, "Raven's Shadow" },
                    { CombatRank.Rank7, "Druid's Fang" },
                    { CombatRank.Rank8, "Dreamweaver" },
                    { CombatRank.Rank9, "Sidhe Hunter" },
                    { CombatRank.Rank10, "Wild King" }
                }
            },
            // MIDGARD - Norse/Saga/Warrior Theme
            {
                eRealm.Midgard, new Dictionary<CombatRank, string>
                {
                    { CombatRank.Rank1, "Unproven Blade" },
                    { CombatRank.Rank2, "Shield-Biter" },
                    { CombatRank.Rank3, "Saga-Maker" },
                    { CombatRank.Rank4, "Blood Eagle" },
                    { CombatRank.Rank5, "Berserker" },
                    { CombatRank.Rank6, "Jarl's Wrath" },
                    { CombatRank.Rank7, "Einherjar" },
                    { CombatRank.Rank8, "Fenris-Born" },
                    { CombatRank.Rank9, "Odin's Spear" },
                    { CombatRank.Rank10, "Valhalla-Bound" }
                }
            }
        };

        // RP Multipliers per rank
        // TODO: User will define final bonus values
        public static readonly Dictionary<CombatRank, double> RankRPMultipliers = new()
        {
            { CombatRank.Rank1, 1.00 },
            { CombatRank.Rank2, 1.05 },
            { CombatRank.Rank3, 1.10 },
            { CombatRank.Rank4, 1.15 },
            { CombatRank.Rank5, 1.20 },
            { CombatRank.Rank6, 1.30 },
            { CombatRank.Rank7, 1.40 },
            { CombatRank.Rank8, 1.50 },
            { CombatRank.Rank9, 1.65 },
            { CombatRank.Rank10, 2.00 }
        };

        // Intimidation Factor multipliers per rank (affects opponent awareness/warnings)
        // TODO: User will define final bonus values
        public static readonly Dictionary<CombatRank, double> RankIntimidationFactors = new()
        {
            { CombatRank.Rank1, 1.0 },
            { CombatRank.Rank2, 1.0 },
            { CombatRank.Rank3, 1.1 },
            { CombatRank.Rank4, 1.15 },
            { CombatRank.Rank5, 1.2 },
            { CombatRank.Rank6, 1.3 },
            { CombatRank.Rank7, 1.4 },
            { CombatRank.Rank8, 1.6 },
            { CombatRank.Rank9, 1.8 },
            { CombatRank.Rank10, 2.0 }
        };
    }

    /// <summary>
    /// Tracks a player's combat reputation and rank progression in the Predator system
    /// Persistent across sessions - never resets on death
    /// </summary>
    public class CombatReputation
    {
        public string PlayerName { get; set; }
        public eRealm PlayerRealm { get; set; }
        public int SuccessfulHunts { get; set; }
        public int DefensiveVictories { get; set; }
        public int CurrentStreak { get; set; }
        public int BestStreak { get; set; }
        public int TotalKills { get; set; }
        public int TotalDeaths { get; set; }
        public long LastActiveTime { get; set; }
        public List<string> CallingCardMessages { get; set; }
        public string SelectedCallingCard { get; set; }

        public CombatReputation(string playerName, eRealm playerRealm)
        {
            PlayerName = playerName;
            PlayerRealm = playerRealm;
            SuccessfulHunts = 0;
            DefensiveVictories = 0;
            CurrentStreak = 0;
            BestStreak = 0;
            TotalKills = 0;
            TotalDeaths = 0;
            LastActiveTime = GameLoop.GameLoopTime;
            CallingCardMessages = GetDefaultCallingCards();
            SelectedCallingCard = CallingCardMessages[0]; // Default to first message
        }

        /// <summary>
        /// Calculate current combat rank based on TotalKills
        /// </summary>
        public CombatRank GetCurrentRank()
        {
            // Start from highest rank and work down to find the appropriate rank
            for (int rank = 10; rank >= 1; rank--)
            {
                var combatRank = (CombatRank)rank;
                if (TotalKills >= CombatRankConfig.RankRequirements[combatRank])
                {
                    return combatRank;
                }
            }
            return CombatRank.Rank1; // Default to Rank1
        }

        /// <summary>
        /// Get the realm-specific title for current rank (player-facing)
        /// </summary>
        public string GetRankTitle()
        {
            var currentRank = GetCurrentRank();

            if (CombatRankConfig.RankNames.TryGetValue(PlayerRealm, out var realmRanks))
            {
                if (realmRanks.TryGetValue(currentRank, out var rankName))
                {
                    return rankName;
                }
            }

            // Fallback to generic title if realm-specific not found
            return $"Rank {(int)currentRank} Warrior";
        }

        /// <summary>
        /// Get progress to next rank (0.0 to 1.0)
        /// </summary>
        public double GetRankProgress()
        {
            var currentRank = GetCurrentRank();

            // If at max rank, return 100%
            if (currentRank == CombatRank.Rank10)
                return 1.0;

            var nextRank = (CombatRank)((int)currentRank + 1);
            int currentRankKills = CombatRankConfig.RankRequirements[currentRank];
            int nextRankKills = CombatRankConfig.RankRequirements[nextRank];
            int killsIntoRank = TotalKills - currentRankKills;
            int killsNeededForNextRank = nextRankKills - currentRankKills;

            return Math.Min(1.0, (double)killsIntoRank / killsNeededForNextRank);
        }

        /// <summary>
        /// Get kills needed for next rank
        /// </summary>
        public int GetKillsToNextRank()
        {
            var currentRank = GetCurrentRank();

            // If at max rank, return 0
            if (currentRank == CombatRank.Rank10)
                return 0;

            var nextRank = (CombatRank)((int)currentRank + 1);
            return CombatRankConfig.RankRequirements[nextRank] - TotalKills;
        }

        /// <summary>
        /// Get the name of the next rank
        /// </summary>
        public string GetNextRankName()
        {
            var currentRank = GetCurrentRank();

            // If at max rank, return current rank name
            if (currentRank == CombatRank.Rank10)
                return GetRankTitle();

            var nextRank = (CombatRank)((int)currentRank + 1);

            if (CombatRankConfig.RankNames.TryGetValue(PlayerRealm, out var realmRanks))
            {
                if (realmRanks.TryGetValue(nextRank, out var rankName))
                {
                    return rankName;
                }
            }

            return $"Rank {(int)nextRank} Warrior";
        }

        /// <summary>
        /// Get intimidation factor - affects warnings/messages to opponents
        /// </summary>
        public double GetIntimidationFactor()
        {
            // Base intimidation on current rank
            var currentRank = GetCurrentRank();
            double baseIntimidation = CombatRankConfig.RankIntimidationFactors[currentRank];

            // Small bonus for positive K/D ratio
            baseIntimidation += Math.Max(0, (TotalKills - TotalDeaths) * 0.01);

            return Math.Min(baseIntimidation, 2.5); // Cap at 250%
        }

        /// <summary>
        /// Get RP reward multiplier based on rank and performance
        /// </summary>
        public double GetReputationModifier()
        {
            // Get base multiplier from rank
            var currentRank = GetCurrentRank();
            double baseMultiplier = CombatRankConfig.RankRPMultipliers[currentRank];

            // Small bonus for defensive victories (encourages defense)
            double defensiveBonus = DefensiveVictories * 0.02;

            return baseMultiplier + defensiveBonus;
        }

        private List<string> GetDefaultCallingCards()
        {
            return new List<string>
            {
                "Another one falls to the hunt.",
                "The wild claims another soul.",
                "Nature's justice is swift and merciless.",
                "The prey becomes the meal.",
                "The hunt never ends.",
                "Honor in the kill, respect in the chase.",
                "Your realm shall know my name.",
                "The predator's work is never done.",
                "Today you, tomorrow another.",
                "The circle of hunt continues.",
                "May you find peace in defeat.",
                "Skill over luck, always.",
                "The strong survive, the weak perish.",
                "Your sacrifice honors the hunt.",
                "Better hunters will remember this lesson."
            };
        }
    }
}
