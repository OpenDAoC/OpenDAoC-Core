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
    public static class PredatorMatchmaker
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public static void MatchPlayers()
        {
            List<PredatorBounty> bountySnapshot = PredatorHuntState.SnapshotBounties();

            var unassignedPredators = bountySnapshot
                .Where(b => PredatorService.IsUnitValid(b) && b.PreyUnit == null && !b.IsPaused && !b.IsAbandoning)
                .GroupBy(b => b.PrimaryRealm)
                .ToDictionary(g => g.Key, g => g.ToList());

            var totalUnassigned = unassignedPredators.Values.SelectMany(list => list).Count();
            var totalActive = bountySnapshot.Count(b => PredatorService.IsUnitValid(b) && !b.IsPaused);

            if (totalUnassigned == 0)
            {
                // No unassigned hunters need prey
                log.Debug($"[PREDATOR] MatchPlayers: No unassigned hunters ({totalActive} total active)");
                return;
            }

            log.Info($"[PREDATOR] MatchPlayers: {totalUnassigned} unassigned hunters out of {totalActive} total active");

            if (unassignedPredators.Count < 2)
            {
                // Need at least 2 realms to create cross-realm matches
                // Try to assign from all active predators instead
                log.Info($"[PREDATOR] Only {unassignedPredators.Count} realm(s) have unassigned hunters, using fallback assignment");
                AssignPreyFromAllActivePredators(unassignedPredators);
                return;
            }

            // Create assignments for unassigned hunters only
            log.Info($"[PREDATOR] Creating cross-realm assignments for {unassignedPredators.Count} realms");
            CreateOptimalCrossRealmChains(unassignedPredators);
        }

        private static void CreateOptimalCrossRealmChains(Dictionary<eRealm, List<PredatorBounty>> predatorsByRealm, bool fullReset = false)
        {
            var realms = predatorsByRealm.Keys.ToList();

            if (fullReset)
            {
                // Clear existing prey assignments to rebuild optimal chains
                foreach (var bounty in PredatorHuntState.SnapshotBounties())
                {
                    bounty.PreyUnit = null;
                }
            }

            // Assign prey for each realm from the other two realms randomly
            foreach (var currentRealm in realms)
            {
                var hunters = predatorsByRealm[currentRealm];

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
                        continue;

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
                                log.Info($"[PREDATOR] Allowing mutual hunt {hunter.Leader.Name} <-> {assignedPrey.Leader.Name} (only available pair)");

                            PredatorMessages.MessageUnit(hunter,
                                PredatorMessages.GetAssignmentMessage(hunter.PrimaryRealm, assignedPrey.GetDisplayName(), PredatorService.GetAnchor(assignedPrey).CurrentZone.Description),
                                eChatType.CT_ScreenCenterSmaller_And_CT_System);

                            log.Info($"[PREDATOR] Assigned {assignedPrey.GetDisplayName()} (size {assignedPrey.Size}) as prey for {hunter.GetDisplayName()} (size {hunter.Size}), win={GetWinProbability(hunter, assignedPrey):P0}");
                        }
                    }
                }
            }
        }

        private static PredatorBounty SelectOptimalPreyRandomly(PredatorBounty hunter, List<PredatorBounty> availablePrey)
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

        private static void AssignPreyFromAllActivePredators(Dictionary<eRealm, List<PredatorBounty>> unassignedPredatorsByRealm)
        {
            var allUnassignedHunters = unassignedPredatorsByRealm.Values
                .SelectMany(list => list)
                .ToList();

            foreach (var hunter in allUnassignedHunters)
            {
                var availablePrey = GetExpandedPreyPool(hunter);

                if (!availablePrey.Any())
                    continue;

                var bestPrey = SelectOptimalPreyRandomly(hunter, availablePrey);
                if (bestPrey != null)
                {
                    bool isMutualHunt = WouldCreateMutualHunt(hunter, bestPrey);
                    bool allowMutualHunt = availablePrey.Count == 1;

                    if (!isMutualHunt || allowMutualHunt)
                    {
                        hunter.AssignPrey(bestPrey);

                        if (isMutualHunt && allowMutualHunt)
                            log.Info($"[PREDATOR] Allowing mutual hunt (fallback) {hunter.Leader.Name} <-> {bestPrey.Leader.Name} (only available pair)");

                        PredatorMessages.MessageUnit(hunter,
                            PredatorMessages.GetAssignmentMessage(hunter.PrimaryRealm, bestPrey.GetDisplayName(), PredatorService.GetAnchor(bestPrey).CurrentZone.Description),
                            eChatType.CT_ScreenCenterSmaller_And_CT_System);

                        log.Info($"[PREDATOR] Single-realm assigned {bestPrey.GetDisplayName()} (size {bestPrey.Size}) as prey for {hunter.GetDisplayName()} (size {hunter.Size}), win={GetWinProbability(hunter, bestPrey):P0}");
                    }
                }
            }
        }

        private static bool WouldCreateMutualHunt(PredatorBounty hunter, PredatorBounty potentialPrey)
        {
            // Check if the potential prey is already hunting the hunter
            return PredatorHuntState.IsHunting(potentialPrey, hunter);
        }

        internal static PredatorBounty FindBestPreyMatchFallback(PredatorBounty bounty)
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

        private static double CalculateBalancedPreyScore(PredatorBounty hunterUnit, PredatorBounty potentialPreyUnit)
        {
            // Check if either unit is offline or invalid
            if (!PredatorService.IsUnitValid(hunterUnit))
            {
                PredatorRoster.RemovePlayer(hunterUnit.Leader);
                return -9999;
            }

            if (!IsValidPreyUnit(potentialPreyUnit))
            {
                PredatorRoster.RemovePlayer(potentialPreyUnit.Leader);
                return -9999;
            }

            GamePlayer hunter = PredatorService.GetAnchor(hunterUnit);
            GamePlayer potentialPrey = PredatorService.GetAnchor(potentialPreyUnit);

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
            if (PredatorHuntState.IsHunting(potentialPreyUnit, hunterUnit))
                score -= 1000;

            // Light penalty if the prey is already being hunted (we want balanced distribution)
            if (PredatorHuntState.IsBeingHunted(potentialPreyUnit))
                score -= 100; // Reduced from 500 to allow better distribution

            // Bonus if the prey isn't hunting anyone yet
            if (!PredatorHuntState.HasActivePrey(potentialPreyUnit))
                score += 150;

            // Bigger bonus if the prey isn't being hunted yet
            if (!PredatorHuntState.IsBeingHunted(potentialPreyUnit))
                score += 200;

            // Penalty based on how many hunters this prey already has
            int hunterCount = PredatorHuntState.GetHuntersFor(potentialPreyUnit).Count;
            score -= hunterCount * 50;

            // Strength term - an even fight costs nothing, a lopsided one is penalised
            double p = GetWinProbability(hunterUnit, potentialPreyUnit);
            score -= Math.Abs(p - 0.5) * 2 * Properties.PREDATOR_STRENGTH_WEIGHT;

            // Add randomness to prevent static patterns (smaller range to preserve locality priority)
            score += Util.RandomDouble() * 25;

            return score;
        }

        private static List<PredatorBounty> GetExpandedPreyPool(PredatorBounty hunterUnit)
        {
            if (hunterUnit?.Leader == null)
                return new List<PredatorBounty>();

            eRealm excludeRealm = hunterUnit.PrimaryRealm;
            ushort hunterRegion = PredatorService.GetAnchor(hunterUnit).CurrentRegionID;

            List<PredatorBounty> bountySnapshot = PredatorHuntState.SnapshotBounties();

            // SECONDARY QUEUE DISABLED - Only return active predators (opt-in only)
            var activePredators = bountySnapshot
                .Where(b => b != hunterUnit && IsValidPreyUnit(b) && !b.IsPaused && b.PrimaryRealm != excludeRealm)
                .Where(b => PredatorService.GetAnchor(b).CurrentRegionID == hunterRegion)
                .Where(b => UnitsSizeCompatible(hunterUnit, b))
                .ToList();

            return activePredators;
        }

        /// <summary>
        /// Hard size gates for matching: the size gap cap, plus solos only facing solos when strict.
        /// </summary>
        public static bool UnitsSizeCompatible(PredatorBounty a, PredatorBounty b)
        {
            if (a == null || b == null)
                return false;

            if (Math.Abs(a.Size - b.Size) > Properties.PREDATOR_MAX_SIZE_GAP)
                return false;

            if (Properties.PREDATOR_SOLO_STRICT && (a.Size == 1 || b.Size == 1) && a.Size != b.Size)
                return false;

            return true;
        }

        internal static bool IsValidPreyUnit(PredatorBounty unit)
        {
            return PredatorService.IsUnitValid(unit) && !PredatorZones.IsPlayerOutOfBounds(PredatorService.GetAnchor(unit));
        }

        /// <summary>
        /// Modelled chance that the hunter unit beats the prey unit.
        /// </summary>
        internal static double GetWinProbability(PredatorBounty hunterUnit, PredatorBounty preyUnit)
        {
            if (hunterUnit == null || preyUnit == null)
                return 0.5;

            return PredatorEngagement.SkillModel.PredictWin([PredatorEngagement.BuildTeam(hunterUnit.Members), PredatorEngagement.BuildTeam(preyUnit.Members)]).First();
        }
    }
}
