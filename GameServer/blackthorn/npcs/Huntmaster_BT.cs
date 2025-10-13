using DOL.GS.PacketHandler;
using DOL.Database;
using System;
using System.Collections.Generic;
using System.Linq;
using Blackthorn.GS;

namespace DOL.GS
{
    /// <summary>
    /// Huntmaster NPC - Manages player predator progression, stats, and rank advancement
    /// One per realm, serves as the anchor for players to view stats and claim rank rewards
    /// </summary>
    public class Huntmaster_BT : GameNPC
    {
        public Huntmaster_BT() : base()
        {
            // Set some basic properties to ensure proper functioning
            this.Level = 50;
            this.Model = 99; // TODO: Set proper realm-specific models
            this.Size = 80;
            this.MaxSpeedBase = 0;
            this.RespawnInterval = -1; // No auto-respawn, managed by service
            this.Flags = GameNPC.eFlags.PEACE; // Cannot be attacked

            // TODO: Set proper names based on realm when spawned
            // TODO: Set proper locations for each realm (placeholder coordinates for now)
        }

        /// <summary>
        /// Get realm-specific greeting message
        /// </summary>
        private string GetGreeting(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "Hail, warrior. I am the Master of the Hunt, keeper of the Challenge records.",
                eRealm.Hibernia => "Well met, hunter. I am the Keeper of Threads, guardian of the Weaving's wisdom.",
                eRealm.Midgard => "Well met. I am the Oath-Keeper, chronicler of blood and honor.",
                _ => "Greetings, hunter. I maintain the records of the hunt."
            };
        }

        /// <summary>
        /// Get realm-specific stats option text (for clickable links)
        /// </summary>
        private string GetStatsOptionText(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "Challenge Record",
                eRealm.Hibernia => "My Thread",
                eRealm.Midgard => "My Saga",
                _ => "My Stats"
            };
        }

        /// <summary>
        /// Get realm-specific rank claim option text (for clickable links)
        /// </summary>
        private string GetRankClaimOptionText(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "Claim New Rank",
                eRealm.Hibernia => "Weave New Fate",
                eRealm.Midgard => "Swear Higher Oath",
                _ => "Claim Rank"
            };
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player)) return false;
            if (player == null || !player.Client.IsPlaying) return false;

            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer == null) return false;

            // Check if player is from the correct realm
            if (player.Realm != this.Realm)
            {
                SayTo(btPlayer, "You are not of my realm. I cannot assist you.");
                return false;
            }

            // Get player's reputation
            var reputation = PredatorService.GetOrCreateReputation(btPlayer);
            var currentRank = reputation.GetCurrentRank();
            var killsToNext = reputation.GetKillsToNextRank();

            // Check if player can claim a rank advancement
            bool canClaimRank = CanClaimRankAdvancement(btPlayer, reputation);

            // Greeting
            SayTo(btPlayer, GetGreeting(btPlayer.Realm));

            // Show current rank
            SayTo(btPlayer, $"You stand as {reputation.GetRankTitle()} with {reputation.TotalKills} confirmed kills.");

            // Build interaction options as clickable links
            var options = new List<string>();
            options.Add($"[{GetStatsOptionText(btPlayer.Realm)}]");
            options.Add("[Calling Cards]");

            if (canClaimRank)
            {
                options.Add($"[{GetRankClaimOptionText(btPlayer.Realm)}]");
            }
            else if (killsToNext > 0)
            {
                SayTo(btPlayer, $"You need {killsToNext} more kills to advance to {reputation.GetNextRankName()}.");
            }

            SayTo(btPlayer, "What would you like to know? " + string.Join(", ", options));

            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source == null || !(source is GamePlayer player))
                return false;

            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer == null) return false;

            if (!IsWithinRadius(player, WorldMgr.INTERACT_DISTANCE))
            {
                SayTo(btPlayer, "You are too far away to speak with me.");
                return false;
            }

            // Check realm
            if (player.Realm != this.Realm)
            {
                SayTo(btPlayer, "You are not of my realm. I cannot assist you.");
                return false;
            }

            var reputation = PredatorService.GetOrCreateReputation(btPlayer);
            string lowerText = text.ToLower();

            // Handle stats viewing - match clickable link text
            if (lowerText.Contains("challenge record") || lowerText.Contains("my thread") ||
                lowerText.Contains("my saga") || lowerText.Contains("my stats"))
            {
                ShowPlayerStats(btPlayer, reputation);
                return true;
            }

            // Handle calling cards - match clickable link text
            if (lowerText.Contains("calling card"))
            {
                ShowCallingCards(btPlayer, reputation);
                return true;
            }

            // Handle rank claim - match clickable link text
            if (lowerText.Contains("claim new rank") || lowerText.Contains("weave new fate") ||
                lowerText.Contains("swear higher oath") || lowerText.Contains("claim rank"))
            {
                HandleRankClaim(btPlayer, reputation);
                return true;
            }

            // Handle calling card selection from the card menu
            if (lowerText.StartsWith("select "))
            {
                HandleCallingCardSelection(btPlayer, reputation, text);
                return true;
            }

            // Try to parse as a number for card selection
            if (int.TryParse(text.Trim(), out int cardIndex))
            {
                HandleCallingCardSelection(btPlayer, reputation, text);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Check if player can claim a rank advancement
        /// </summary>
        private bool CanClaimRankAdvancement(BTPlayer player, CombatReputation reputation)
        {
            var currentRank = reputation.GetCurrentRank();

            // Can't advance past Rank10
            if (currentRank == CombatRank.Rank10)
                return false;

            var nextRank = (CombatRank)((int)currentRank + 1);
            int requiredKills = CombatRankConfig.RankRequirements[nextRank];

            // Check if player has enough kills but hasn't claimed this rank yet
            if (reputation.TotalKills >= requiredKills)
            {
                // Check database to see if they've already claimed this rank
                var dbProgression = GameServer.Database.SelectObject<DbPredatorProgression>(
                    DB.Column("PlayerName").IsEqualTo(player.Name)
                    .And(DB.Column("Realm").IsEqualTo((int)player.Realm)));

                if (dbProgression == null)
                    return true; // New player, can claim

                // Check if current kills would put them in next rank but DB shows lower rank
                int dbRankValue = GetRankFromKills(dbProgression.TotalKills);
                int currentRankValue = (int)currentRank;

                return currentRankValue > dbRankValue;
            }

            return false;
        }

        /// <summary>
        /// Helper to determine rank from kill count
        /// </summary>
        private int GetRankFromKills(int kills)
        {
            for (int rank = 10; rank >= 1; rank--)
            {
                var combatRank = (CombatRank)rank;
                if (kills >= CombatRankConfig.RankRequirements[combatRank])
                {
                    return rank;
                }
            }
            return 1;
        }

        /// <summary>
        /// Display player's predator statistics
        /// </summary>
        private void ShowPlayerStats(BTPlayer player, CombatReputation reputation)
        {
            var currentRank = reputation.GetCurrentRank();
            var progress = reputation.GetRankProgress();
            var progressPercent = (int)(progress * 100);
            var killsToNext = reputation.GetKillsToNextRank();

            string statsMessage = $"\\n=== PREDATOR STATISTICS ===\\n" +
                                 $"Rank: {reputation.GetRankTitle()}\\n" +
                                 $"Total Kills: {reputation.TotalKills}\\n" +
                                 $"Total Deaths: {reputation.TotalDeaths}\\n" +
                                 $"Current Streak: {reputation.KillStreak}\\n" +
                                 $"Best Streak: {reputation.BestStreak}\\n" +
                                 $"Successful Hunts: {reputation.SuccessfulHunts}\\n";

            if (killsToNext > 0)
            {
                statsMessage += $"\\nNext Rank: {reputation.GetNextRankName()}\\n" +
                              $"Progress: {progressPercent}% ({killsToNext} kills needed)\\n";
            }
            else
            {
                statsMessage += $"\\nYou have achieved the highest rank!\\n";
            }

            double kdr = reputation.TotalDeaths > 0
                ? Math.Round((double)reputation.TotalKills / reputation.TotalDeaths, 2)
                : reputation.TotalKills;

            statsMessage += $"Kill/Death Ratio: {kdr}\\n" +
                          $"RP Bonus: {((reputation.GetReputationModifier() - 1.0) * 100):F0}%\\n" +
                          $"===========================";

            player.Out.SendMessage(statsMessage, eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        /// <summary>
        /// Display player's unlocked calling cards with clickable selection
        /// </summary>
        private void ShowCallingCards(BTPlayer player, CombatReputation reputation)
        {
            var unlockedCards = reputation.GetUnlockedCallingCards();
            var selectedCard = reputation.SelectedCallingCard ?? "The hunt continues.";

            SayTo(player, $"Your current calling card: \\\"{selectedCard}\\\"");
            SayTo(player, "You have unlocked the following calling cards:");

            // Show cards as clickable options
            for (int i = 0; i < unlockedCards.Count; i++)
            {
                string marker = unlockedCards[i] == selectedCard ? " (ACTIVE)" : "";
                SayTo(player, $"[{i + 1}]: \\\"{unlockedCards[i]}\\\"{marker}");
            }

            SayTo(player, "Whisper the number to select a calling card.");
        }

        /// <summary>
        /// Handle calling card selection
        /// </summary>
        private void HandleCallingCardSelection(BTPlayer player, CombatReputation reputation, string text)
        {
            var unlockedCards = reputation.GetUnlockedCallingCards();

            // Try to parse the selection
            string numberStr = text.ToLower().Replace("select", "").Replace("card", "").Trim();

            if (!int.TryParse(numberStr, out int selection) || selection < 1 || selection > unlockedCards.Count)
            {
                SayTo(player, $"Invalid selection. Please choose a number between 1 and {unlockedCards.Count}.");
                return;
            }

            // Set the selected card
            string selectedCard = unlockedCards[selection - 1];
            reputation.SelectedCallingCard = selectedCard;

            // Save to database
            PredatorService.SaveProgression(player);

            SayTo(player, $"Your calling card is now: \\\"{selectedCard}\\\"");
        }

        /// <summary>
        /// Handle rank advancement claim
        /// </summary>
        private void HandleRankClaim(BTPlayer player, CombatReputation reputation)
        {
            if (!CanClaimRankAdvancement(player, reputation))
            {
                var killsNeeded = reputation.GetKillsToNextRank();

                if (killsNeeded == 0)
                {
                    SayTo(player, "You have already achieved the highest rank.");
                }
                else
                {
                    SayTo(player, $"You need {killsNeeded} more kills before you can advance to {reputation.GetNextRankName()}.");
                }
                return;
            }

            // Determine the rank being claimed
            var currentRank = reputation.GetCurrentRank();
            var previousRank = currentRank == CombatRank.Rank1 ? CombatRank.Rank1 : (CombatRank)((int)currentRank - 1);

            // Award rank-up rewards
            AwardRankRewards(player, reputation, currentRank);

            // Update calling card selection to default to highest unlocked
            reputation.RefreshCallingCardAfterRankUp();

            // Save progression
            PredatorService.SaveProgression(player);

            // Announce rank advancement
            string rankUpMessage = GetRankUpMessage(player.Realm, reputation.GetRankTitle());
            SayTo(player, rankUpMessage);

            // Show new stats
            ShowPlayerStats(player, reputation);
        }

        /// <summary>
        /// Award rewards for rank advancement
        /// </summary>
        private void AwardRankRewards(BTPlayer player, CombatReputation reputation, CombatRank newRank)
        {
            // TODO: Add item rewards
            // TODO: Add crafting patterns at high ranks

            // Add/update Predator title (title is dynamic and shows current rank)
            var predatorTitle = new DOL.GS.PlayerTitles.PredatorTitle();
            bool alreadyHasTitle = player.Titles.Any(t => t.GetType() == typeof(DOL.GS.PlayerTitles.PredatorTitle));

            if (!alreadyHasTitle)
            {
                player.AddTitle(predatorTitle);
                player.Out.SendMessage(
                    $"You have unlocked the Predator title: {reputation.GetRankTitle()}!",
                    eChatType.CT_ScreenCenterSmaller,
                    eChatLoc.CL_SystemWindow);
            }
            else
            {
                // Title already unlocked, just notify of rank change
                player.Out.SendMessage(
                    $"Your Predator title has advanced to: {reputation.GetRankTitle()}!",
                    eChatType.CT_ScreenCenterSmaller,
                    eChatLoc.CL_SystemWindow);
            }

            int rpReward = GetRankRPReward(newRank);
            if (rpReward > 0)
            {
                player.GainRealmPoints(rpReward, false, false);
                player.Out.SendMessage(
                    $"You receive {rpReward} realm points for achieving {reputation.GetRankTitle()}!",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }

            int bpReward = GetRankBPReward(newRank);
            if (bpReward > 0)
            {
                player.GainBountyPoints(bpReward, false);
                player.Out.SendMessage(
                    $"You receive {bpReward} bounty points for achieving {reputation.GetRankTitle()}!",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }

            log.Info($"[PREDATOR] {player.Name} ({player.Realm}) advanced to {reputation.GetRankTitle()} (Rank {(int)newRank}) - Awarded {rpReward} RP, {bpReward} BP");
        }

        private int GetRankRPReward(CombatRank rank)
        {
            return rank switch
            {
                CombatRank.Rank2 => 500,
                CombatRank.Rank3 => 1000,
                CombatRank.Rank4 => 2000,
                CombatRank.Rank5 => 3000,
                CombatRank.Rank6 => 5000,
                CombatRank.Rank7 => 7500,
                CombatRank.Rank8 => 10000,
                CombatRank.Rank9 => 15000,
                CombatRank.Rank10 => 20000,
                _ => 0
            };
        }

        private int GetRankBPReward(CombatRank rank)
        {
            return rank switch
            {
                CombatRank.Rank2 => 1500,
                CombatRank.Rank3 => 2500,
                CombatRank.Rank4 => 4000,
                CombatRank.Rank5 => 6000,
                CombatRank.Rank6 => 9000,
                CombatRank.Rank7 => 13000,
                CombatRank.Rank8 => 17500,
                CombatRank.Rank9 => 21000,
                CombatRank.Rank10 => 25000,
                _ => 0
            };
        }

        /// <summary>
        /// Get realm-specific rank advancement message
        /// </summary>
        private string GetRankUpMessage(eRealm realm, string newRankTitle)
        {
            return realm switch
            {
                eRealm.Albion => $"By your deeds in the Challenge, you have earned the title of {newRankTitle}. May your blade remain sharp!",
                eRealm.Hibernia => $"The threads align. You have woven yourself into the title of {newRankTitle}. The Green recognizes your prowess!",
                eRealm.Midgard => $"Your saga grows! You have earned the right to be called {newRankTitle}. The Aesir honor your strength!",
                _ => $"You have advanced to {newRankTitle}!"
            };
        }
    }
}
