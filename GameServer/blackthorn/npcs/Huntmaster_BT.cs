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

            // Contextual greeting based on player experience
            if (reputation.TotalKills == 0)
            {
                // First-time player - orient them
                SayTo(btPlayer, "I see you are new to our ways. The hunt is a trial of individual prowess - you face enemy champions alone, tracked by instinct and cunning.");
                SayTo(btPlayer, "Many have risen to legend through these trials. Will you join them?");
            }
            else
            {
                // Veteran player - acknowledge status
                SayTo(btPlayer, $"{reputation.GetRankTitle()}, with {reputation.TotalKills} victories claimed.");

                if (canClaimRank)
                {
                    SayTo(btPlayer, "Your deeds have earned recognition. A new rank awaits.");
                }
                else if (killsToNext > 0 && killsToNext <= 10)
                {
                    SayTo(btPlayer, $"{killsToNext} more victories will carry you to {reputation.GetNextRankName()}.");
                }
                else if (currentRank == CombatRank.Rank10)
                {
                    SayTo(btPlayer, "You have reached the pinnacle. Few can claim such mastery.");
                }
            }

            // Build contextual menu
            var mainOptions = new List<string>();

            // Priority action if available
            if (canClaimRank)
            {
                mainOptions.Add($"[{GetRankClaimOptionText(btPlayer.Realm)}]");
            }

            // Core options for all players
            if (reputation.TotalKills > 0)
            {
                mainOptions.Add($"[{GetStatsOptionText(btPlayer.Realm)}]"); // Stats first for veterans
                mainOptions.Add("[Calling Cards]");
            }

            mainOptions.Add("[What Can I Earn?]");

            if (reputation.TotalKills == 0)
            {
                mainOptions.Add("[How Does This Work?]"); // Explanation first for new players
            }
            else
            {
                mainOptions.Add("[The Rules]");
            }

            mainOptions.Add("[Recent Kills Nearby]");

            SayTo(btPlayer, string.Join(", ", mainOptions));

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

            // Handle "What Can I Earn?" - replaces Ranks & Rewards
            if (lowerText.Contains("what can i earn") || lowerText.Contains("earn"))
            {
                ShowRanksAndRewards(btPlayer, reputation);
                return true;
            }

            // Handle "How Does This Work?" and "The Rules"
            if (lowerText.Contains("how does this work") || lowerText.Contains("the rules") || lowerText.Contains("rules"))
            {
                ShowHuntExplanation(btPlayer, reputation);
                return true;
            }

            // Handle "Recent Kills Nearby"
            if (lowerText.Contains("recent") || lowerText.Contains("kills nearby") || lowerText.Contains("nearby"))
            {
                ShowRecentActivity(btPlayer);
                return true;
            }

            // Handle rank claim - match clickable link text
            if (lowerText.Contains("claim new rank") || lowerText.Contains("weave new fate") ||
                lowerText.Contains("swear higher oath") || lowerText.Contains("claim rank"))
            {
                HandleRankClaim(btPlayer, reputation);
                return true;
            }

            // Handle sub-menu navigation
            if (lowerText.Contains("getting started"))
            {
                ShowHowItWorks(btPlayer);
                return true;
            }

            if (lowerText.Contains("hunting grounds"))
            {
                ShowBoundariesAndRules(btPlayer);
                return true;
            }

            if (lowerText.Contains("finding your prey") || lowerText.Contains("finding prey"))
            {
                ShowTrackingSystem(btPlayer);
                return true;
            }

            if (lowerText.Contains("all rewards"))
            {
                ShowRewardsBreakdown(btPlayer, reputation);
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

        /// <summary>
        /// Display comprehensive rank progression and reward information
        /// </summary>
        private void ShowRanksAndRewards(BTPlayer player, CombatReputation reputation)
        {
            var currentRank = reputation.GetCurrentRank();
            var progress = reputation.GetRankProgress();
            var progressPercent = (int)(progress * 100);

            string message = "\\n=== WHAT CAN I EARN? ===\\n\\n";
            message += $"YOUR STANDING:\\n";
            message += $"{reputation.GetRankTitle()}\\n";
            message += $"{reputation.TotalKills} victories claimed\\n";
            message += $"+{((reputation.GetReputationModifier() - 1.0) * 100):F0}% bonus to all realm point gains\\n\\n";

            if (currentRank < CombatRank.Rank10)
            {
                var nextRank = (CombatRank)((int)currentRank + 1);
                var nextRankName = reputation.GetNextRankName();
                var killsNeeded = reputation.GetKillsToNextRank();
                var nextRankRP = GetRankRPReward(nextRank);
                var nextRankBP = GetRankBPReward(nextRank);

                message += $"PATH TO {nextRankName.ToUpper()}:\\n";
                message += $"{killsNeeded} more victories needed\\n";
                message += $"Rewards: {nextRankRP} RP, {nextRankBP} BP\\n\\n";
            }
            else
            {
                message += "You stand at the pinnacle of mastery.\\n\\n";
            }

            message += "THE PATH OF MASTERY:\\n";

            // Show progression table with realm-specific names
            for (int rank = 1; rank <= 10; rank++)
            {
                var combatRank = (CombatRank)rank;
                var rankName = CombatRankConfig.RankNames[player.Realm][combatRank];
                var killsRequired = CombatRankConfig.RankRequirements[combatRank];
                var rpBonus = ((CombatRankConfig.RankRPMultipliers[combatRank] - 1.0) * 100);

                string marker = rank == (int)currentRank ? " <-" : "";
                string achieved = reputation.TotalKills >= killsRequired ? "*" : " ";

                message += $"[{achieved}] {rankName} ({killsRequired} kills, +{rpBonus:F0}%){marker}\\n";
            }

            message += "\\n============================";

            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        /// <summary>
        /// Main explanation menu for the hunt system
        /// </summary>
        private void ShowHuntExplanation(BTPlayer player, CombatReputation reputation)
        {
            SayTo(player, GetHuntIntroMessage(player.Realm));

            var options = new List<string>();
            options.Add("[Getting Started]");
            options.Add("[Hunting Grounds]");
            options.Add("[Finding Your Prey]");
            options.Add("[All Rewards]");

            SayTo(player, "What would you like to know? " + string.Join(", ", options));
        }

        private string GetHuntIntroMessage(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "The Challenge is a test of skill and valor. Warriors from all realms enter the lists, and only the worthy prevail.",
                eRealm.Hibernia => "The hunt follows the old ways. When you enter the weaving, the threads bind you to a destined foe. Trust in the Green.",
                eRealm.Midgard => "The Blood Oath is sacred. When you swear before the gods, they name your enemy. Hunt with honor, die with glory.",
                _ => "The hunt is a test of individual combat prowess. Enter at your own risk."
            };
        }

        /// <summary>
        /// Explain basic hunt mechanics
        /// </summary>
        private void ShowHowItWorks(BTPlayer player)
        {
            string message = "\\n=== GETTING STARTED ===\\n\\n";

            message += "THE BASICS:\\n";
            message += "The hunt is solo combat. No groups, no allies.\\n";
            message += "Speak to the Taskmaster in the frontiers to\\n";
            message += "enter.\\n\\n";

            message += "Once active, you're assigned a target from an\\n";
            message += "enemy realm. Other hunters may be assigned to\\n";
            message += "hunt YOU. Tracking information comes regularly\\n";
            message += "to help you find your prey.\\n\\n";

            message += "HOW IT WORKS:\\n";
            message += "• You face enemies from other realms\\n";
            message += "• New targets assigned regularly\\n";
            message += "• Multiple hunters may target the same prey\\n";
            message += "• You can be hunter and hunted at once\\n\\n";

            message += "OBJECTIVES:\\n";
            message += "• Kill your assigned target for best rewards\\n";
            message += "• Defend yourself from your hunters\\n";
            message += "• Build kill streaks for reputation\\n";
            message += "• Advance through ten ranks\\n\\n";

            message += "LEAVING:\\n";
            message += "Return to the Taskmaster to leave. Breaking\\n";
            message += "rules removes you from the hunt and requires\\n";
            message += "cooldown time before rejoining.\\n";
            message += "========================";

            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        /// <summary>
        /// Explain boundaries, rules, and violations
        /// </summary>
        private void ShowBoundariesAndRules(BTPlayer player)
        {
            string message = "\\n=== HUNTING GROUNDS ===\\n\\n";

            message += "VALID TERRITORY:\\n";
            message += "The Taskmaster establishes a hunting zone in\\n";
            message += "the frontiers. Active hunters see boundary\\n";
            message += "markers showing the edges.\\n\\n";

            message += "Stay within 30,000 units of the Taskmaster.\\n\\n";

            message += "RESTRICTED AREAS:\\n\\n";

            message += "• Near Keeps - 30 second grace period, then\\n";
            message += "  60 seconds to leave before removal.\\n\\n";

            message += "• Beyond Boundaries - 60 second grace period,\\n";
            message += "  then 2 minutes to return before removal.\\n\\n";

            message += "Repeat violations reduce grace periods.\\n";
            message += "Time in restricted areas is tracked.\\n\\n";

            message += "OTHER RULES:\\n";
            message += "• No groups - solo only\\n";
            message += "• Death pauses your hunt\\n";
            message += "• Return within 15 minutes to resume\\n";
            message += "• Stay mobile, avoid keep camping\\n\\n";

            message += "Breaking these rules ends your hunt.\\n";
            message += "===========================";

            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        /// <summary>
        /// Explain the progressive tracking system
        /// </summary>
        private void ShowTrackingSystem(BTPlayer player)
        {
            string message = "\\n=== FINDING YOUR PREY ===\\n\\n";

            message += "HOW TRACKING WORKS:\\n";
            message += "The longer you hunt the same target, the more\\n";
            message += "details you learn about their location and\\n";
            message += "activities. Information comes gradually.\\n\\n";

            message += "Early on, you know which region they're in.\\n";
            message += "As time passes, you learn specific areas, their\\n";
            message += "current activities, and eventually precise\\n";
            message += "details about their state and position.\\n\\n";

            message += "Updates arrive more frequently as you close in -\\n";
            message += "from once per minute early on, to every 15\\n";
            message += "seconds as the hunt progresses.\\n\\n";

            message += "COUNTER-TRACKING:\\n";
            message += "As you get closer, your prey receives warnings\\n";
            message += "of your approach. Both sides have information.\\n";
            message += "========================";

            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        /// <summary>
        /// Show detailed rewards breakdown
        /// </summary>
        private void ShowRewardsBreakdown(BTPlayer player, CombatReputation reputation)
        {
            string message = "\\n=== ALL REWARDS ===\\n\\n";

            message += "COMBAT SPOILS:\\n";
            message += "Slay your marked prey or defend yourself\\n";
            message += "against hunters for realm points. Rewards\\n";
            message += "scale with your participation in the kill.\\n\\n";

            message += $"Your current rank bonus: +{((reputation.GetReputationModifier() - 1.0) * 100):F0}%\\n";
            message += $"(1000 base RP becomes {(int)(1000 * reputation.GetReputationModifier())} RP for you)\\n\\n";

            message += "RANK ADVANCEMENT:\\n";
            message += "Each rank grants immediate RP and BP rewards,\\n";
            message += "plus a permanent bonus to all future earnings.\\n\\n";

            message += "Rank 2:  500 RP,   1,500 BP  (+6%)\\n";
            message += "Rank 3:  1,000 RP, 2,500 BP  (+11%)\\n";
            message += "Rank 4:  2,000 RP, 4,000 BP  (+17%)\\n";
            message += "Rank 5:  3,000 RP, 6,000 BP  (+22%)\\n";
            message += "Rank 6:  5,000 RP, 9,000 BP  (+28%)\\n";
            message += "Rank 7:  7,500 RP, 13,000 BP (+33%)\\n";
            message += "Rank 8:  10,000 RP, 17,500 BP (+39%)\\n";
            message += "Rank 9:  15,000 RP, 21,000 BP (+44%)\\n";
            message += "Rank 10: 20,000 RP, 25,000 BP (+50%)\\n\\n";

            message += "OTHER HONORS:\\n";
            message += "• Predator Title matching your rank\\n";
            message += "• Calling Cards (taunt messages on kills)\\n";
            message += $"• You currently have {reputation.GetUnlockedCallingCards().Count} cards unlocked\\n";
            message += "===========================";

            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        /// <summary>
        /// Show recent predator activity in the hunting grounds
        /// </summary>
        private void ShowRecentActivity(BTPlayer player)
        {
            // Check if Taskmaster is active to determine bounds
            if (!TaskmasterService.IsTaskmasterActive || TaskmasterService.ActiveTaskmasterBt == null)
            {
                SayTo(player, "The Taskmaster is not currently active. No hunting grounds established.");
                return;
            }

            // Get all deaths within the hunting boundary (30,000 units from Taskmaster)
            var boundsDeaths = PredatorService.GetNearbyDeathLocations(TaskmasterService.ActiveTaskmasterBt, 30000);

            if (!boundsDeaths.Any())
            {
                SayTo(player, "No recent kills in the hunting grounds. The hunt is quiet today.");
                return;
            }

            string message = "\\n=== RECENT KILLS IN HUNTING GROUNDS ===\\n\\n";
            message += $"Recent predator kills ({boundsDeaths.Count()} total):\\n\\n";

            int count = 0;
            foreach (var death in boundsDeaths.Take(10))
            {
                count++;
                var distance = (int)player.GetDistanceTo(death.Location);
                var timeAgo = TimeSpan.FromMilliseconds(GameLoop.GameLoopTime - death.CreatedTime);
                var timeDesc = timeAgo.TotalHours >= 1
                    ? $"{timeAgo.Hours}h {timeAgo.Minutes}m ago"
                    : $"{timeAgo.Minutes}m ago";

                message += $"[{distance} units from you - {timeDesc}]\\n";
                message += $"{death.GetBriefSummary()}\\n";
                message += $"\\\"{death.Message}\\\"\\n\\n";
            }

            if (boundsDeaths.Count() > 10)
            {
                message += $"...and {boundsDeaths.Count() - 10} more.\\n";
            }

            message += "========================================";

            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }
    }
}
