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
        // Rank requirements - TotalKills (valid 1v1 predator kills) needed to achieve each rank
        // Based on Rank 8 = 2000 kills (similar to "Lone Enforcer" milestone)
        public static readonly Dictionary<CombatRank, int> RankRequirements = new()
        {
            { CombatRank.Rank1, 0 },
            { CombatRank.Rank2, 10 },
            { CombatRank.Rank3, 50 },
            { CombatRank.Rank4, 150 },
            { CombatRank.Rank5, 350 },
            { CombatRank.Rank6, 700 },
            { CombatRank.Rank7, 1200 },
            { CombatRank.Rank8, 2000 },
            { CombatRank.Rank9, 3000 },
            { CombatRank.Rank10, 4500 }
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

        // Calling Card templates unlocked per rank (realm-specific)
        // TODO: Design realm-flavored messages for each rank tier
        public static readonly Dictionary<eRealm, Dictionary<CombatRank, List<string>>> CallingCardTemplates = new()
        {
            // ALBION - Chivalric/Tournament Theme
            {
                eRealm.Albion, new Dictionary<CombatRank, List<string>>
                {
                    { CombatRank.Rank1, new List<string> { "TODO: Rank 1 Albion messages" } },
                    { CombatRank.Rank2, new List<string> { "TODO: Rank 2 Albion messages" } },
                    { CombatRank.Rank3, new List<string> { "TODO: Rank 3 Albion messages" } },
                    { CombatRank.Rank4, new List<string> { "TODO: Rank 4 Albion messages" } },
                    { CombatRank.Rank5, new List<string> { "TODO: Rank 5 Albion messages" } },
                    { CombatRank.Rank6, new List<string> { "TODO: Rank 6 Albion messages" } },
                    { CombatRank.Rank7, new List<string> { "TODO: Rank 7 Albion messages" } },
                    { CombatRank.Rank8, new List<string> { "TODO: Rank 8 Albion messages" } },
                    { CombatRank.Rank9, new List<string> { "TODO: Rank 9 Albion messages" } },
                    { CombatRank.Rank10, new List<string> { "TODO: Rank 10 Albion messages" } }
                }
            },
            // HIBERNIA - Celtic/Druidic/Nature Theme
            {
                eRealm.Hibernia, new Dictionary<CombatRank, List<string>>
                {
                    { CombatRank.Rank1, new List<string> { "TODO: Rank 1 Hibernia messages" } },
                    { CombatRank.Rank2, new List<string> { "TODO: Rank 2 Hibernia messages" } },
                    { CombatRank.Rank3, new List<string> { "TODO: Rank 3 Hibernia messages" } },
                    { CombatRank.Rank4, new List<string> { "TODO: Rank 4 Hibernia messages" } },
                    { CombatRank.Rank5, new List<string> { "TODO: Rank 5 Hibernia messages" } },
                    { CombatRank.Rank6, new List<string> { "TODO: Rank 6 Hibernia messages" } },
                    { CombatRank.Rank7, new List<string> { "TODO: Rank 7 Hibernia messages" } },
                    { CombatRank.Rank8, new List<string> { "TODO: Rank 8 Hibernia messages" } },
                    { CombatRank.Rank9, new List<string> { "TODO: Rank 9 Hibernia messages" } },
                    { CombatRank.Rank10, new List<string> { "TODO: Rank 10 Hibernia messages" } }
                }
            },
            // MIDGARD - Norse/Saga/Warrior Theme
            {
                eRealm.Midgard, new Dictionary<CombatRank, List<string>>
                {
                    { CombatRank.Rank1, new List<string> { "TODO: Rank 1 Midgard messages" } },
                    { CombatRank.Rank2, new List<string> { "TODO: Rank 2 Midgard messages" } },
                    { CombatRank.Rank3, new List<string> { "TODO: Rank 3 Midgard messages" } },
                    { CombatRank.Rank4, new List<string> { "TODO: Rank 4 Midgard messages" } },
                    { CombatRank.Rank5, new List<string> { "TODO: Rank 5 Midgard messages" } },
                    { CombatRank.Rank6, new List<string> { "TODO: Rank 6 Midgard messages" } },
                    { CombatRank.Rank7, new List<string> { "TODO: Rank 7 Midgard messages" } },
                    { CombatRank.Rank8, new List<string> { "TODO: Rank 8 Midgard messages" } },
                    { CombatRank.Rank9, new List<string> { "TODO: Rank 9 Midgard messages" } },
                    { CombatRank.Rank10, new List<string> { "TODO: Rank 10 Midgard messages" } }
                }
            }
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
            CallingCardMessages = GetUnlockedCallingCards();
            SelectedCallingCard = CallingCardMessages.Count > 0 ? CallingCardMessages[0] : "The hunt continues.";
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

        /// <summary>
        /// Get all calling card messages unlocked up to the player's current rank
        /// Messages unlock progressively as player advances through ranks
        /// </summary>
        public List<string> GetUnlockedCallingCards()
        {
            var unlockedCards = new List<string>();
            var currentRank = GetCurrentRank();

            // Check if we have templates for this realm
            if (!CombatRankConfig.CallingCardTemplates.TryGetValue(PlayerRealm, out var realmTemplates))
            {
                // Fallback if no realm templates found
                return new List<string> { "The hunt continues." };
            }

            // Unlock all messages from Rank1 up to current rank
            for (int rankValue = 1; rankValue <= (int)currentRank; rankValue++)
            {
                var rank = (CombatRank)rankValue;

                if (realmTemplates.TryGetValue(rank, out var messages))
                {
                    unlockedCards.AddRange(messages);
                }
            }

            // Return at least one message if collection is empty
            if (unlockedCards.Count == 0)
            {
                unlockedCards.Add("The hunt continues.");
            }

            return unlockedCards;
        }

        /// <summary>
        /// Refresh the calling card list to include newly unlocked messages after rank up
        /// </summary>
        public void RefreshUnlockedCallingCards()
        {
            var previousSelection = SelectedCallingCard;
            CallingCardMessages = GetUnlockedCallingCards();

            // Keep previous selection if still available, otherwise default to first
            if (!CallingCardMessages.Contains(previousSelection))
            {
                SelectedCallingCard = CallingCardMessages.Count > 0 ? CallingCardMessages[0] : "The hunt continues.";
            }
        }

        /* ========== OLD GENERIC CALLING CARDS (REFERENCE) ==========
         * These were the original realm-neutral messages. Use as inspiration for realm-flavored templates.
         *
         * "Another one falls to the hunt."
         * "The wild claims another soul."
         * "Nature's justice is swift and merciless."
         * "The prey becomes the meal."
         * "The hunt never ends."
         * "Honor in the kill, respect in the chase."
         * "Your realm shall know my name."
         * "The predator's work is never done."
         * "Today you, tomorrow another."
         * "The circle of hunt continues."
         * "May you find peace in defeat."
         * "Skill over luck, always."
         * "The strong survive, the weak perish."
         * "Your sacrifice honors the hunt."
         * "Better hunters will remember this lesson."
         * ========================================================== */
    }
}
