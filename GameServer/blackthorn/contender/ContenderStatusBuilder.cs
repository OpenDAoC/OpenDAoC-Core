using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Builds the text windows the contender commands show: hunt status, current prey and hunt statistics.
    /// </summary>
    public static class ContenderStatusBuilder
    {
        public static IList<string> GetStatus()
        {
            List<string> temp = new List<string>();
            List<ContenderBounty> bountySnapshot = ContenderHuntState.SnapshotBounties();

            temp.Add($"Active Hunters: {bountySnapshot.Count} | Queued: {ContenderHuntState.QueuedCount()} | Unhunted: {ContenderHuntState.GetUnhunted().Count} | Overhunted: {ContenderHuntState.GetOverhunted().Count} \n");

            foreach (var activeBounty in bountySnapshot)
            {
                temp.Add($"Hunter: {activeBounty.GetDisplayName()} | Prey: {activeBounty.PreyUnit?.GetDisplayName()} | Reward: {activeBounty.Reward}");
            }

            return temp;
        }

        public static IList<string> GetActivePrey(GamePlayer contender)
        {
            if (!ContenderHuntState.PlayerIsActive(contender)) return null;

            // Normal hunter - full tracking
            List<string> temp = new List<string>();

            ContenderBounty activeBounty = ContenderHuntState.GetBountyForContender(contender);

            if (activeBounty == null) return null;

            if (activeBounty.PreyUnit == null)
            {
                var huntDuration = activeBounty.GetHuntDuration();
                temp.Add($"Your senses sharpen, but your primal instincts do not detect any valid prey.\n" +
                         $"\n" +
                         $"Hunt Duration: {huntDuration.Minutes}m {huntDuration.Seconds}s\n" +
                         $"\n" +
                         $"Please standby and a new target will be chosen soon.");
            }
            else
            {
                GamePlayer prey = ContenderService.GetNearestLivingMember(activeBounty.PreyUnit, contender) ?? ContenderService.GetAnchor(activeBounty.PreyUnit);
                var trackingStage = activeBounty.GetCurrentTrackingStage();
                var trackingDuration = activeBounty.GetPreyTrackingDuration();
                var stageDescription = ContenderTracking.GetTrackingStageDescription(trackingStage);

                var directionInfo = prey.CurrentZone == contender.CurrentZone ?
                    $" ({ContenderTracking.GetCardinalDirection(prey.GetHeading(contender))})" : "";

                var rankTitle = ContenderReputation.GetRankTitle(prey);
                var nearbyLocations = ContenderCallingCards.GetNearbyDeathLocations(contender, 3000);

                var baseInfo = $"TARGET: {activeBounty.PreyUnit.GetDisplayName()} ({prey.RaceName})\n" +
                              $"LOCATION: {prey.CurrentZone.Description}{directionInfo}\n" +
                              $"TRACKING: {stageDescription} {trackingDuration.Minutes}m {trackingDuration.Seconds}s\n" +
                              $"RANK: {rankTitle}\n" +
                              $"\n" +
                              ContenderTracking.GetDetailedTrackingInfo(activeBounty, contender, prey);

                if (nearbyLocations.Any())
                {
                    baseInfo += $"\n\nECHOES OF THE HUNT:";
                    foreach (var location in nearbyLocations.Take(3)) // Limit to 3 most recent
                    {
                        var distance = contender.GetDistanceTo(location.Location);
                        var timeAgo = TimeSpan.FromMilliseconds(GameLoop.GameLoopTime - location.CreatedTime);
                        var timeDesc = timeAgo.TotalHours >= 1 ? $"{timeAgo.Hours}h ago" : $"{timeAgo.Minutes}m ago";

                        baseInfo += $"\n[{distance:N0}u - {timeDesc}] {location.GetBriefSummary()}";

                        // Show the message for the closest/most recent location
                        if (distance <= 500 || location == nearbyLocations.First())
                        {
                            baseInfo += $"\n  \"{location.Message}\"";
                        }
                    }
                }

                temp.Add(baseInfo);
            }

            var preyCountsDisplay = GetPreyCountsByRegion(contender);
            if (!string.IsNullOrEmpty(preyCountsDisplay))
            {
                temp.Add(preyCountsDisplay);
            }

            return temp;
        }

        public static IList<string> GetHuntInfo(GamePlayer player)
        {
            var result = new List<string>();

            // Block Minstrels from viewing hunt information
            if (player.CharacterClass?.ID == (int)eCharacterClass.Minstrel)
            {
                result.Add("=== CONTENDER SYSTEM ===");
                result.Add("");
                result.Add("Minstrels are not permitted to participate in the hunt.");
                return result;
            }

            var reputation = ContenderReputation.GetOrCreateReputation(player);
            var currentRank = reputation.GetCurrentRank();
            var progress = reputation.GetRankProgress();
            var progressPercent = (int)(progress * 100);
            var killsToNext = reputation.GetKillsToNextRank();

            // Header
            result.Add("=== CONTENDER STATISTICS ===");
            result.Add("");

            // Core stats (matching Huntmaster format)
            result.Add($"Rank: {reputation.GetRankTitle()}");
            result.Add($"Total Kills: {reputation.TotalKills}");
            result.Add($"Total Deaths: {reputation.TotalDeaths}");
            result.Add($"Current Streak: {reputation.KillStreak}");
            result.Add($"Best Streak: {reputation.BestStreak}");
            result.Add($"Successful Hunts: {reputation.SuccessfulHunts}");
            result.Add($"Skill: {ContenderReputation.GetSkillOrdinal(reputation):F0}");

            // Rank progress
            if (killsToNext > 0)
            {
                result.Add("");
                result.Add($"Next Rank: {reputation.GetNextRankName()}");
                result.Add($"Progress: {progressPercent}% ({killsToNext} kills needed)");
            }
            else
            {
                result.Add("");
                result.Add("You have achieved the highest rank!");
            }

            // KDR and bonuses
            double kdr = reputation.TotalDeaths > 0
                ? Math.Round((double)reputation.TotalKills / reputation.TotalDeaths, 2)
                : reputation.TotalKills;

            result.Add($"Kill/Death Ratio: {kdr}");
            result.Add($"Hunt Rank Bonus: +{((reputation.GetRankMultiplier() - 1.0) * 100):F0}% to contender RP");

            // Current hunt status section
            result.Add("");
            result.Add("--- CURRENT HUNT STATUS ---");

            if (ContenderHuntState.PlayerIsActive(player))
            {
                ContenderBounty activeBounty = ContenderHuntState.GetBountyForContender(player);

                if (activeBounty != null)
                {
                    var huntDuration = activeBounty.GetHuntDuration();
                    result.Add($"Status: Active Hunter");
                    result.Add($"Duration: {huntDuration.Minutes}m {huntDuration.Seconds}s");

                    result.Add(activeBounty.Size > 1
                        ? $"Band: {activeBounty.GetDisplayName()}: {string.Join(", ", activeBounty.Members.Select(m => m.Name))}"
                        : "Hunting alone");

                    if (activeBounty.PreyUnit != null)
                    {
                        string preyZone = ContenderService.GetAnchor(activeBounty.PreyUnit)?.CurrentZone?.Description ?? "parts unknown";
                        result.Add($"Target: {activeBounty.PreyUnit.GetDisplayName()} in {preyZone}");
                    }
                    else
                    {
                        result.Add($"Target: Awaiting assignment");
                    }
                }
                else
                {
                    result.Add("Status: Active Hunter");
                }
            }
            else if (ContenderHuntState.IsPlayerQueued(player))
            {
                result.Add("Status: Queued (awaiting matching)");
            }
            else
            {
                result.Add("Status: Not participating");
                result.Add("");
                result.Add("Use '/contender join' to enter the hunt!");
            }

            // Prey availability section
            result.Add("");
            result.Add("--- PREY AVAILABILITY ---");

            int albionCount = CountValidPreyInRegion(player, 239);
            int midgardCount = CountValidPreyInRegion(player, 240);
            int hiberniaCount = CountValidPreyInRegion(player, 241);

            string preyLabel = "prey";
            result.Add($"Albion Frontier: {albionCount} {preyLabel}");
            result.Add($"Midgard Frontier: {midgardCount} {preyLabel}");
            result.Add($"Hibernia Frontier: {hiberniaCount} {preyLabel}");

            // Calling cards section
            result.Add("");
            result.Add("--- CALLING CARDS ---");

            var unlockedCards = reputation.GetUnlockedCallingCards();
            result.Add($"Unlocked: {unlockedCards.Count}");

            if (!string.IsNullOrEmpty(reputation.SelectedCallingCard))
            {
                result.Add($"Active: \"{reputation.SelectedCallingCard}\"");
            }
            else
            {
                result.Add("Active: None selected");
                if (unlockedCards.Count > 0)
                {
                    result.Add("Use '/contender message' to select one");
                }
            }

            // Current cycle stats section
            result.Add("");
            result.Add("--- CURRENT CYCLE ---");

            ContenderRewards.TryGetCycleStats(player, out ContenderCycleStats cycleStats);

            // Calculate time remaining until cycle end
            long timeRemainingMs = ContenderService.GetCycleTimeRemaining();
            int minutesRemaining = (int)(timeRemainingMs / 60000);
            int secondsRemaining = (int)((timeRemainingMs % 60000) / 1000);

            if (cycleStats != null && cycleStats.ParticipatedThisCycle)
            {
                result.Add($"Fights This Cycle: {cycleStats.ValidParticipationsThisCycle}");
                result.Add($"Wins This Cycle: {cycleStats.KillsThisCycle}");
                result.Add($"Time Until Cycle End: {minutesRemaining}m {secondsRemaining}s");
            }
            else
            {
                result.Add("Not yet active this cycle");
                result.Add($"Time Until Cycle End: {minutesRemaining}m {secondsRemaining}s");
            }

            // Related commands section
            result.Add("");
            result.Add("--- RELATED COMMANDS ---");
            result.Add("/contender prey - View current target");
            result.Add("/contender cards - View nearby calling cards");
            result.Add("/contender message - Change calling card");
            result.Add("/contender reputation - Full reputation details");

            result.Add("");
            result.Add("===========================");

            return result;
        }

        private static string GetPreyCountsByRegion(GamePlayer contender)
        {
            var albionCount = CountValidPreyInRegion(contender, 239);
            var midgardCount = CountValidPreyInRegion(contender, 240);
            var hiberniaCount = CountValidPreyInRegion(contender, 241);

            string preyType = "prey";

            return $"\nAVAILABLE {preyType.ToUpper()} BY FRONTIER:\n" +
                   $"Albion Frontier: {albionCount}\n" +
                   $"Midgard Frontier: {midgardCount}\n" +
                   $"Hibernia Frontier: {hiberniaCount}\n\n" +
                   $"Targets are only assigned within your current frontier.";
        }

        private static int CountValidPreyInRegion(GamePlayer contender, ushort regionId)
        {
            eRealm excludeRealm = contender.Realm;
            // SECONDARY QUEUE DISABLED - Normal hunters count only active hunters (opt-in only)
            List<ContenderBounty> bountySnapshot = ContenderHuntState.SnapshotBounties();

            var activeContenders = bountySnapshot
                .Where(b => ContenderMatchmaker.IsValidPreyUnit(b) && !b.IsPaused && b.PrimaryRealm != excludeRealm)
                .Count(b => ContenderService.GetAnchor(b)?.CurrentRegionID == regionId);

            return activeContenders;
        }
    }
}
