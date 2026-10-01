using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Cross-realm prey assignment and the size/strength gates that govern it.
    /// </summary>
    public static class ContenderMatchmaker
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public static void MatchPlayers()
        {
            List<ContenderBounty> bountySnapshot = ContenderHuntState.SnapshotBounties();

            var unassignedContenders = bountySnapshot
                .Where(b => ContenderService.IsUnitValid(b) && b.PreyUnit == null && !b.IsPaused && !b.IsAbandoning)
                .GroupBy(b => b.PrimaryRealm)
                .ToDictionary(g => g.Key, g => g.ToList());

            var totalUnassigned = unassignedContenders.Values.SelectMany(list => list).Count();
            var totalActive = bountySnapshot.Count(b => ContenderService.IsUnitValid(b) && !b.IsPaused);

            if (totalUnassigned == 0)
            {
                // No unassigned hunters need prey
                log.Debug($"[CONTENDER] MatchPlayers: No unassigned hunters ({totalActive} total active)");
                return;
            }

            log.Info($"[CONTENDER] MatchPlayers: {totalUnassigned} unassigned hunters out of {totalActive} total active");

            if (unassignedContenders.Count < 2)
            {
                // Need at least 2 realms to create cross-realm matches
                // Try to assign from all active contenders instead
                log.Info($"[CONTENDER] Only {unassignedContenders.Count} realm(s) have unassigned hunters, using fallback assignment");
                AssignPreyFromAllActiveContenders(unassignedContenders);
                return;
            }

            // Create assignments for unassigned hunters only
            log.Info($"[CONTENDER] Creating cross-realm assignments for {unassignedContenders.Count} realms");
            CreateOptimalCrossRealmChains(unassignedContenders);
        }

        private static void CreateOptimalCrossRealmChains(Dictionary<eRealm, List<ContenderBounty>> contendersByRealm, bool fullReset = false)
        {
            var realms = contendersByRealm.Keys.ToList();

            if (fullReset)
            {
                // Clear existing prey assignments to rebuild optimal chains
                foreach (var bounty in ContenderHuntState.SnapshotBounties())
                {
                    bounty.PreyUnit = null;
                }
            }

            // Assign prey for each realm from the other two realms randomly
            foreach (var currentRealm in realms)
            {
                var hunters = contendersByRealm[currentRealm];

                if (!hunters.Any())
                    continue;

                // Randomize hunters
                hunters = hunters.OrderBy(_ => Guid.NewGuid()).ToList();

                // Assign prey to hunters from this realm - each hunter gets prey from THEIR OWN region
                for (int i = 0; i < hunters.Count; i++)
                {
                    var hunter = hunters[i];
                    if(hunter.PreyUnit != null)
                        continue; // Skip if already assigned prey

                    // Get available prey for THIS specific hunter's region (not the first hunter's region)
                    var availablePrey = GetExpandedPreyPool(hunter);

                    if (!availablePrey.Any())
                    {
                        NotifyPreyInOtherRegions(hunter);
                        continue;
                    }

                    // Randomize available prey
                    availablePrey = availablePrey.OrderBy(_ => Guid.NewGuid()).ToList();

                    // Try to find a suitable prey using weighted random selection
                    var assignedPrey = SelectOptimalPreyRandomly(hunter, availablePrey);

                    if (assignedPrey != null)
                    {
                        bool isMutualHunt = WouldCreateMutualHunt(hunter, assignedPrey);
                        bool allowMutualHunt = availablePrey.Count == 1;

                        if (!isMutualHunt || allowMutualHunt)
                        {
                            hunter.AssignPrey(assignedPrey);

                            if (isMutualHunt && allowMutualHunt)
                                log.Info($"[CONTENDER] Allowing mutual hunt {hunter.Leader.Name} <-> {assignedPrey.Leader.Name} (only available pair)");

                            ContenderMessages.MessageUnit(hunter,
                                ContenderMessages.GetAssignmentMessage(hunter.PrimaryRealm, assignedPrey.GetDisplayName(), ContenderService.GetAnchor(assignedPrey).CurrentZone.Description),
                                eChatType.CT_ScreenCenterSmaller_And_CT_System);

                            log.Info($"[CONTENDER] Assigned {assignedPrey.GetDisplayName()} (size {assignedPrey.Size}) as prey for {hunter.GetDisplayName()} (size {hunter.Size}), win={GetWinProbability(hunter, assignedPrey):P0}");
                        }
                    }
                }
            }
        }

        private static ContenderBounty SelectOptimalPreyRandomly(ContenderBounty hunter, List<ContenderBounty> availablePrey)
        {
            if (!availablePrey.Any())
                return null;

            // Score all potential prey and create weighted selection
            var scoredPrey = availablePrey.Select(prey => new
                {
                    Player = prey,
                    Score = CalculateBalancedPreyScore(hunter, prey)
                })
                .Where(x => x.Score > -999) // Filter out invalid players
                .ToList();

            if (!scoredPrey.Any())
                return null;

            // Normalize scores to positive values for weighted selection
            double minScore = scoredPrey.Min(x => x.Score);
            var normalizedPrey = scoredPrey.Select(x => new
            {
                x.Player,
                Weight = Math.Max(1, x.Score - minScore + 100) // Ensure positive weights
            }).ToList();

            // Weighted random selection - higher scores have better chance
            double totalWeight = normalizedPrey.Sum(x => x.Weight);
            double randomValue = Util.RandomDouble() * totalWeight;

            double currentWeight = 0;
            foreach (var prey in normalizedPrey)
            {
                currentWeight += prey.Weight;
                if (randomValue <= currentWeight)
                {
                    return prey.Player;
                }
            }

            // Fallback to first valid prey if weighted selection fails
            return normalizedPrey.First().Player;
        }

        private static void AssignPreyFromAllActiveContenders(Dictionary<eRealm, List<ContenderBounty>> unassignedContendersByRealm)
        {
            var allUnassignedHunters = unassignedContendersByRealm.Values
                .SelectMany(list => list)
                .ToList();

            foreach (var hunter in allUnassignedHunters)
            {
                var availablePrey = GetExpandedPreyPool(hunter);

                if (!availablePrey.Any())
                {
                    NotifyPreyInOtherRegions(hunter);
                    continue;
                }

                var bestPrey = SelectOptimalPreyRandomly(hunter, availablePrey);
                if (bestPrey != null)
                {
                    bool isMutualHunt = WouldCreateMutualHunt(hunter, bestPrey);
                    bool allowMutualHunt = availablePrey.Count == 1;

                    if (!isMutualHunt || allowMutualHunt)
                    {
                        hunter.AssignPrey(bestPrey);

                        if (isMutualHunt && allowMutualHunt)
                            log.Info($"[CONTENDER] Allowing mutual hunt (fallback) {hunter.Leader.Name} <-> {bestPrey.Leader.Name} (only available pair)");

                        ContenderMessages.MessageUnit(hunter,
                            ContenderMessages.GetAssignmentMessage(hunter.PrimaryRealm, bestPrey.GetDisplayName(), ContenderService.GetAnchor(bestPrey).CurrentZone.Description),
                            eChatType.CT_ScreenCenterSmaller_And_CT_System);

                        log.Info($"[CONTENDER] Single-realm assigned {bestPrey.GetDisplayName()} (size {bestPrey.Size}) as prey for {hunter.GetDisplayName()} (size {hunter.Size}), win={GetWinProbability(hunter, bestPrey):P0}");
                    }
                }
            }
        }

        private static bool WouldCreateMutualHunt(ContenderBounty hunter, ContenderBounty potentialPrey)
        {
            // Check if the potential prey is already hunting the hunter
            return ContenderHuntState.IsHunting(potentialPrey, hunter);
        }

        internal static ContenderBounty FindBestPreyMatchFallback(ContenderBounty bounty)
        {
            var availableUnits = GetExpandedPreyPool(bounty)
                .Where(u => u != bounty)
                .ToList();

            if (!availableUnits.Any())
                return null;

            var scoredPrey = availableUnits.Select(unit => new
            {
                Player = unit,
                Score = CalculateBalancedPreyScore(bounty, unit)
            }).ToList();

            return scoredPrey.OrderByDescending(x => x.Score).First().Player;
        }

        private static double CalculateBalancedPreyScore(ContenderBounty hunterUnit, ContenderBounty potentialPreyUnit)
        {
            // Check if either unit is offline or invalid
            if (!ContenderService.IsUnitValid(hunterUnit))
            {
                ContenderRoster.RemovePlayer(hunterUnit.Leader);
                return -9999;
            }

            if (!IsValidPreyUnit(potentialPreyUnit))
            {
                ContenderRoster.RemovePlayer(potentialPreyUnit.Leader);
                return -9999;
            }

            GamePlayer hunter = ContenderService.GetAnchor(hunterUnit);
            GamePlayer potentialPrey = ContenderService.GetAnchor(potentialPreyUnit);

            double score = 100; // Base score

            // LOCALITY BONUSES - Prioritize same zone/region matches heavily
            bool sameZone = hunter.CurrentZone?.ID == potentialPrey.CurrentZone?.ID;
            bool sameRegion = hunter.CurrentRegionID == potentialPrey.CurrentRegionID;

            if (sameZone)
                score += 1000; // Same zone = MASSIVE bonus (prioritize local fights)
            else if (sameRegion)
                score += 500; // Same region but different zone = Large bonus
            else
                score -= 200; // Cross-region = Penalty (only use as last resort)

            // Heavily penalize if the prey is already hunting the hunter (mutual hunt)
            if (ContenderHuntState.IsHunting(potentialPreyUnit, hunterUnit))
                score -= 1000;

            // Light penalty if the prey is already being hunted (we want balanced distribution)
            if (ContenderHuntState.IsBeingHunted(potentialPreyUnit))
                score -= 100; // Reduced from 500 to allow better distribution

            // Bonus if the prey isn't hunting anyone yet
            if (!ContenderHuntState.HasActivePrey(potentialPreyUnit))
                score += 150;

            // Bigger bonus if the prey isn't being hunted yet
            if (!ContenderHuntState.IsBeingHunted(potentialPreyUnit))
                score += 200;

            // Penalty based on how many hunters this prey already has
            int hunterCount = ContenderHuntState.GetHuntersFor(potentialPreyUnit).Count;
            score -= hunterCount * 50;

            // Strength term - an even fight costs nothing, a lopsided one is penalised
            double p = GetWinProbability(hunterUnit, potentialPreyUnit);
            score -= Math.Abs(p - 0.5) * 2 * Properties.CONTENDER_STRENGTH_WEIGHT;

            // Add randomness to prevent static patterns (smaller range to preserve locality priority)
            score += Util.RandomDouble() * 25;

            return score;
        }

        private static List<ContenderBounty> GetExpandedPreyPool(ContenderBounty hunterUnit)
        {
            if (hunterUnit?.Leader == null)
                return new List<ContenderBounty>();

            ushort hunterRegion = ContenderService.GetAnchor(hunterUnit).CurrentRegionID;

            return GetMatchablePrey(hunterUnit)
                .Where(b => ContenderService.GetAnchor(b).CurrentRegionID == hunterRegion)
                .ToList();
        }

        /// <summary>
        /// Every enemy unit the hunter could be matched with, in any region.
        /// </summary>
        private static IEnumerable<ContenderBounty> GetMatchablePrey(ContenderBounty hunterUnit)
        {
            eRealm excludeRealm = hunterUnit.PrimaryRealm;

            return ContenderHuntState.SnapshotBounties()
                .Where(b => b != hunterUnit && IsValidPreyUnit(b) && !b.IsPaused && b.PrimaryRealm != excludeRealm)
                .Where(b => UnitsMatchable(hunterUnit, b));
        }

        /// <summary>
        /// Tells a unit with no prey in its region where matchable enemies are, once per region it waits in.
        /// </summary>
        private static void NotifyPreyInOtherRegions(ContenderBounty hunterUnit)
        {
            if (hunterUnit?.Leader == null)
                return;

            GamePlayer anchor = ContenderService.GetAnchor(hunterUnit);

            if (hunterUnit.OtherRegionNoticeRegion == anchor.CurrentRegionID)
                return;

            List<string> regions = GetMatchablePrey(hunterUnit)
                .Select(b => ContenderService.GetAnchor(b).CurrentRegion)
                .Where(r => r != null && r.ID != anchor.CurrentRegionID)
                .Select(r => r.Description)
                .Distinct()
                .ToList();

            if (regions.Count == 0)
                return;

            hunterUnit.OtherRegionNoticeRegion = anchor.CurrentRegionID;
            ContenderMessages.MessageUnit(hunterUnit,
                $"No opponents match you in {anchor.CurrentRegion.Description}, but there are opponents for you in {string.Join(", ", regions)}.",
                eChatType.CT_Important);
        }

        /// <summary>
        /// Hard gate for matching: neither unit's predicted win chance may fall below the configured minimum.
        /// </summary>
        public static bool UnitsMatchable(ContenderBounty a, ContenderBounty b)
        {
            if (a == null || b == null)
                return false;

            double p = GetWinProbability(a, b);

            return p >= Properties.CONTENDER_MIN_WIN_CHANCE && p <= 1 - Properties.CONTENDER_MIN_WIN_CHANCE;
        }

        internal static bool IsValidPreyUnit(ContenderBounty unit)
        {
            return ContenderService.IsUnitValid(unit) && !ContenderZones.IsPlayerOutOfBounds(ContenderService.GetAnchor(unit));
        }

        /// <summary>
        /// Modelled chance that the hunter unit beats the prey unit.
        /// </summary>
        internal static double GetWinProbability(ContenderBounty hunterUnit, ContenderBounty preyUnit)
        {
            if (hunterUnit == null || preyUnit == null)
                return 0.5;

            return ContenderEngagement.SkillModel.PredictWin([ContenderEngagement.BuildTeam(hunterUnit.Members), ContenderEngagement.BuildTeam(preyUnit.Members)]).First();
        }
    }
}
