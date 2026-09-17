using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Builds the text windows the predator commands show: hunt status, current prey and hunt statistics.
    /// </summary>
    public static class PredatorStatusBuilder
    {
        public static IList<string> GetStatus()
        {
            List<string> temp = new List<string>();
            List<PredatorBounty> bountySnapshot = PredatorHuntState.SnapshotBounties();

            temp.Add($"Active Hunters: {bountySnapshot.Count} | Queued: {PredatorHuntState.QueuedCount()} | Unhunted: {PredatorHuntState.GetUnhunted().Count} | Overhunted: {PredatorHuntState.GetOverhunted().Count} \n");

            foreach (var activeBounty in bountySnapshot)
            {
                temp.Add($"Predator: {activeBounty.GetDisplayName()} | Prey: {activeBounty.PreyUnit?.GetDisplayName()} | Reward: {activeBounty.Reward}");
            }

            return temp;
        }

        public static IList<string> GetActivePrey(GamePlayer predator)
        {
            if (!PredatorHuntState.PlayerIsActive(predator)) return null;

            // Normal hunter - full tracking
            List<string> temp = new List<string>();

            PredatorBounty activeBounty = PredatorHuntState.GetBountyForPredator(predator);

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
                GamePlayer prey = PredatorService.GetNearestLivingMember(activeBounty.PreyUnit, predator) ?? PredatorService.GetAnchor(activeBounty.PreyUnit);
                var trackingStage = activeBounty.GetCurrentTrackingStage();
                var trackingDuration = activeBounty.GetPreyTrackingDuration();
                var stageDescription = PredatorTracking.GetTrackingStageDescription(trackingStage);

                var directionInfo = prey.CurrentZone == predator.CurrentZone ?
                    $" ({PredatorTracking.GetCardinalDirection(prey.GetHeading(predator))})" : "";

                var rankTitle = PredatorReputation.GetRankTitle(prey);
                var nearbyLocations = PredatorCallingCards.GetNearbyDeathLocations(predator, 3000);

                var baseInfo = $"TARGET: {activeBounty.PreyUnit.GetDisplayName()} ({prey.RaceName})\n" +
                              $"LOCATION: {prey.CurrentZone.Description}{directionInfo}\n" +
                              $"TRACKING: {stageDescription} {trackingDuration.Minutes}m {trackingDuration.Seconds}s\n" +
                              $"RANK: {rankTitle}\n" +
                              $"\n" +
                              PredatorTracking.GetDetailedTrackingInfo(activeBounty, predator, prey);

                if (nearbyLocations.Any())
                {
                    baseInfo += $"\n\nECHOES OF THE HUNT:";
                    foreach (var location in nearbyLocations.Take(3)) // Limit to 3 most recent
                    {
                        var distance = predator.GetDistanceTo(location.Location);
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

            var preyCountsDisplay = GetPreyCountsByRegion(predator);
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
                result.Add("=== PREDATOR SYSTEM ===");
                result.Add("");
                result.Add("Minstrels are not permitted to participate in the hunt.");
                return result;
            }

            var reputation = PredatorReputation.GetOrCreateReputation(player);
            var currentRank = reputation.GetCurrentRank();
            var progress = reputation.GetRankProgress();
            var progressPercent = (int)(progress * 100);
            var killsToNext = reputation.GetKillsToNextRank();

            // Header
            result.Add("=== PREDATOR STATISTICS ===");
            result.Add("");

            // Core stats (matching Huntmaster format)
            result.Add($"Rank: {reputation.GetRankTitle()}");
            result.Add($"Total Kills: {reputation.TotalKills}");
            result.Add($"Total Deaths: {reputation.TotalDeaths}");
            result.Add($"Current Streak: {reputation.KillStreak}");
            result.Add($"Best Streak: {reputation.BestStreak}");
            result.Add($"Successful Hunts: {reputation.SuccessfulHunts}");
            result.Add($"Skill: {PredatorReputation.GetSkillOrdinal(reputation):F0}");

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
            result.Add($"Hunt Rank Bonus: +{((reputation.GetRankMultiplier() - 1.0) * 100):F0}% to predator RP");

            // Current hunt status section
            result.Add("");
            result.Add("--- CURRENT HUNT STATUS ---");

            if (PredatorHuntState.PlayerIsActive(player))
            {
                PredatorBounty activeBounty = PredatorHuntState.GetBountyForPredator(player);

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
                        string preyZone = PredatorService.GetAnchor(activeBounty.PreyUnit)?.CurrentZone?.Description ?? "parts unknown";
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
            else if (PredatorHuntState.IsPlayerQueued(player))
            {
                result.Add("Status: Queued (awaiting matching)");
            }
            else
            {
                result.Add("Status: Not participating");
                result.Add("");
                result.Add("Use '/predator join' to enter the hunt!");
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
                    result.Add("Use '/predator message' to select one");
                }
            }

            // Current cycle stats section
            result.Add("");
            result.Add("--- CURRENT CYCLE ---");

            PredatorRewards.TryGetCycleStats(player, out PredatorCycleStats cycleStats);

            // Calculate time remaining until cycle end
            long timeRemainingMs = PredatorService.GetCycleTimeRemaining();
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
            result.Add("/predator prey - View current target");
            result.Add("/predator cards - View nearby calling cards");
            result.Add("/predator message - Change calling card");
            result.Add("/predator reputation - Full reputation details");

            result.Add("");
            result.Add("===========================");

            return result;
        }

        private static string GetPreyCountsByRegion(GamePlayer predator)
        {
            var albionCount = CountValidPreyInRegion(predator, 239);
            var midgardCount = CountValidPreyInRegion(predator, 240);
            var hiberniaCount = CountValidPreyInRegion(predator, 241);

            string preyType = "prey";

            return $"\nAVAILABLE {preyType.ToUpper()} BY FRONTIER:\n" +
                   $"Albion Frontier: {albionCount}\n" +
                   $"Midgard Frontier: {midgardCount}\n" +
                   $"Hibernia Frontier: {hiberniaCount}\n\n" +
                   $"Targets are only assigned within your current frontier.";
        }

        private static int CountValidPreyInRegion(GamePlayer predator, ushort regionId)
        {
            eRealm excludeRealm = predator.Realm;
            // SECONDARY QUEUE DISABLED - Normal hunters count only active hunters (opt-in only)
            List<PredatorBounty> bountySnapshot = PredatorHuntState.SnapshotBounties();

            var activePredators = bountySnapshot
                .Where(b => PredatorMatchmaker.IsValidPreyUnit(b) && !b.IsPaused && b.PrimaryRealm != excludeRealm)
                .Count(b => PredatorService.GetAnchor(b)?.CurrentRegionID == regionId);

            return activePredators;
        }
    }
}
