using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;
using OpenSkillSharp.Models;
using OpenSkillSharp.Rating;

namespace DOL.GS
{
    /// <summary>
    /// Kill handling, unit engagement resolution and skill rating updates for the predator hunt.
    /// </summary>
    public static class PredatorEngagement
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public static void PreyKillsPredator(PredatorBounty bounty, GamePlayer killer, GamePlayer victim)
        {
            if (bounty?.PreyUnit == null || bounty.Leader == null) return;

            GamePlayer predator = victim;
            GamePlayer prey = killer;
            bool unitScale = bounty.Size > 1 || bounty.PreyUnit.Size > 1;

            if (unitScale)
            {
                string unitLocation = $"{prey.CurrentZone.Description}";

                List<PredatorBounty> unitBounties = PredatorHuntState.SnapshotBounties();

                foreach (var activeBounty in unitBounties)
                {
                    PredatorMessages.MessageUnit(activeBounty, PredatorMessages.GetPreyVictoryBroadcast(prey.Realm, prey.Name, predator.Name, unitLocation), eChatType.CT_System);
                }

                CheckUnitKillForOutsiders(bounty, killer, victim);
                return;
            }

            // Calculate damage as percentage of target's max HP
            double predatorDamagePercent = prey.XPGainers.TryGetValue(predator, out double predatorDamage)
                ? predatorDamage / prey.MaxHealth
                : 0;

            double preyDamagePercent = predator.XPGainers.TryGetValue(prey, out double preyDamage)
                ? preyDamage / predator.MaxHealth
                : 0;

            string locationMessage = $"{prey.CurrentZone.Description}";

            // Broadcast: Prey defeated their hunter (to both normal and stealth hunters)
            List<PredatorBounty> allBounties = PredatorHuntState.SnapshotBounties();

            foreach (var activeBounty in allBounties)
            {
                PredatorMessages.MessageUnit(activeBounty, PredatorMessages.GetPreyVictoryBroadcast(prey.Realm, prey.Name, predator.Name, locationMessage), eChatType.CT_System);
            }

            // Award full reward to prey for successful defense (with rank bonus)
            var preyRankMultiplier = PredatorReputation.GetRankMultiplier(prey);
            var hunterRankMultiplier = PredatorReputation.GetRankMultiplier(predator);

            // Prey gets full base reward for successful defense, scaled by damage and rank bonus
            int preyReward = PredatorRewards.CalculateRPReward(bounty.Reward, preyDamagePercent, preyRankMultiplier);
            prey.GainRealmPoints(preyReward, false, false);
            prey.Out.SendMessage(
                $"You receive {preyReward} realm points for defeating your hunter! (Rank bonus: {preyRankMultiplier:F2}x)",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);

            // Predator gets partial reward for their efforts, scaled by damage and rank bonus
            int predatorReward = PredatorRewards.CalculateRPReward(bounty.Reward, predatorDamagePercent, hunterRankMultiplier, 0.5);
            predator.GainRealmPoints(predatorReward, false, false);
            predator.Out.SendMessage(
                $"Your hunt fails, but you receive {predatorReward} realm points for your efforts! (Rank bonus: {hunterRankMultiplier:F2}x)",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);

            log.Info($"[PREDATOR] RP Awards - Prey {prey.Name} defeated {predator.Name}: Prey={preyReward} RP (damage={preyDamagePercent:F2}, rank={preyRankMultiplier:F2}), Predator={predatorReward} RP (damage={predatorDamagePercent:F2}, rank={hunterRankMultiplier:F2})");

            // Update reputation system
            PredatorReputation.UpdateCombatReputation(predator, prey, false);
        }

        public static void PredatorKillsPrey(PredatorBounty bounty, GamePlayer killer, GamePlayer victim)
        {
            if (bounty?.PreyUnit == null || bounty.Leader == null) return;

            GamePlayer predator = killer;
            GamePlayer prey = victim;
            bool unitScale = bounty.Size > 1 || bounty.PreyUnit.Size > 1;

            if (unitScale)
            {
                string unitLocation = $"{prey.CurrentZone.Description}";

                List<PredatorBounty> unitBounties = PredatorHuntState.SnapshotBounties();

                foreach (var activeBounty in unitBounties)
                {
                    PredatorMessages.MessageUnit(activeBounty, PredatorMessages.GetPredatorVictoryBroadcast(predator.Realm, predator.Name, prey.Name, unitLocation), eChatType.CT_System);
                }

                CheckUnitKillForOutsiders(bounty, killer, victim);
                PredatorCallingCards.CreateDeathLocation(predator, prey, new Point3D(prey.X, prey.Y, prey.Z), prey.CurrentZone.ID, prey.CurrentRegionID);
                return;
            }

            // Calculate damage as percentage of target's max HP
            double predatorDamagePercent = prey.XPGainers.TryGetValue(predator, out double predatorDamage)
                ? predatorDamage / prey.MaxHealth
                : 0;

            double preyDamagePercent = predator.XPGainers.TryGetValue(prey, out double preyDamage)
                ? preyDamage / predator.MaxHealth
                : 0;

            string locationMessage = $"{prey.CurrentZone.Description}";

            // Broadcast: Predator successfully hunted their prey (to both normal and stealth hunters)
            List<PredatorBounty> allBounties = PredatorHuntState.SnapshotBounties();

            foreach (var activeBounty in allBounties)
            {
                PredatorMessages.MessageUnit(activeBounty, PredatorMessages.GetPredatorVictoryBroadcast(predator.Realm, predator.Name, prey.Name, locationMessage), eChatType.CT_System);
            }

            // Streamlined RP award system - base reward scaled by participation and rank bonus
            var hunterRankMultiplier = PredatorReputation.GetRankMultiplier(predator);
            var preyRankMultiplier = PredatorReputation.GetRankMultiplier(prey);

            // Predator gets full base reward for successful hunt, scaled by damage and rank bonus
            int predatorReward = PredatorRewards.CalculateRPReward(bounty.Reward, predatorDamagePercent, hunterRankMultiplier);
            if (predatorReward > 0)
            {
                predator.GainRealmPoints(predatorReward, false, false);
                predator.Out.SendMessage(
                    $"You receive {predatorReward} realm points for slaying your prey! (Rank bonus: {hunterRankMultiplier:F2}x)",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }

            // Prey gets partial reward for defensive efforts, scaled by damage and rank bonus
            int preyReward = PredatorRewards.CalculateRPReward(bounty.Reward, preyDamagePercent, preyRankMultiplier, 0.75);
            if (preyReward > 0)
            {
                prey.GainRealmPoints(preyReward, false, false);
                prey.Out.SendMessage(
                    $"You receive {preyReward} realm points for a valiant defense! (Rank bonus: {preyRankMultiplier:F2}x)",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }

            log.Info($"[PREDATOR] RP Awards - Predator {predator.Name} killed {prey.Name}: Predator={predatorReward} RP (damage={predatorDamagePercent:F2}, rank={hunterRankMultiplier:F2}), Prey={preyReward} RP (damage={preyDamagePercent:F2}, rank={preyRankMultiplier:F2})");

            bounty.PreyUnit = null;

            // Update reputation system and create death location
            PredatorReputation.UpdateCombatReputation(predator, prey, true);
            PredatorCallingCards.CreateDeathLocation(predator, prey, new Point3D(prey.X, prey.Y, prey.Z), prey.CurrentZone.ID, prey.CurrentRegionID);
        }

        /// <summary>
        /// Players in either side's combat session who belong to neither unit.
        /// </summary>
        private static int CountEngagementOutsiders(PredatorBounty hunterUnit, PredatorBounty preyUnit)
        {
            var outsiders = new HashSet<GamePlayer>();

            foreach (GamePlayer member in hunterUnit.Members.Concat(preyUnit.Members))
            {
                if (member == null) continue;

                foreach (GamePlayer participant in member.GetCombatSessionParticipants())
                {
                    if (!hunterUnit.Contains(participant) && !preyUnit.Contains(participant))
                        outsiders.Add(participant);
                }
            }

            return outsiders.Count;
        }

        /// <summary>
        /// A unit-scale kill with a third party in the combat session is treated as suspicious and taints the engagement.
        /// </summary>
        private static void CheckUnitKillForOutsiders(PredatorBounty hunterUnit, GamePlayer killer, GamePlayer victim)
        {
            PredatorBounty preyUnit = hunterUnit?.PreyUnit;
            if (preyUnit == null) return;

            bool hasOutsider = killer.GetCombatSessionParticipants()
                .Concat(victim.GetCombatSessionParticipants())
                .Any(p => !hunterUnit.Contains(p) && !preyUnit.Contains(p));

            if (!hasOutsider)
                return;

            hunterUnit.EngagementTainted = true;
            PredatorAbuseTracker.TrackSuspiciousKill(killer, victim);
        }

        /// <summary>
        /// Tracks contact between a hunter unit and its prey unit and resolves the engagement on a wipe or a contact timeout.
        /// Solo-versus-solo hunts keep the per-kill path and never reach here.
        /// </summary>
        internal static void UpdateEngagement(PredatorBounty bounty, long currentTime)
        {
            PredatorBounty prey = bounty.PreyUnit;

            if (prey == null)
                return;

            if (bounty.Size <= 1 && prey.Size <= 1)
                return;

            bool contact = false;

            foreach (GamePlayer member in bounty.Members)
            {
                if (member == null) continue;

                if (member.GetCombatSessionParticipants().Any(prey.Contains))
                {
                    contact = true;

                    if (!bounty.EngagementResolved)
                        bounty.EngagedHunters.Add(member);
                }
            }

            foreach (GamePlayer member in prey.Members)
            {
                if (member == null) continue;

                if (member.GetCombatSessionParticipants().Any(bounty.Contains))
                {
                    contact = true;

                    if (!bounty.EngagementResolved)
                        bounty.EngagedPrey.Add(member);
                }
            }

            if (bounty.EngagementResolved)
            {
                if (!contact)
                    bounty.EngagementResolved = false;

                return;
            }

            if (contact)
            {
                if (bounty.EngagementStart == 0)
                {
                    bounty.EngagementStart = currentTime;
                    log.Info($"[PREDATOR] Engagement started: {bounty.GetDisplayName()} vs {prey.GetDisplayName()}");
                }

                bounty.EngagementLastContact = currentTime;
            }

            if (bounty.EngagementStart == 0)
                return;

            if (CountEngagementOutsiders(bounty, prey) > 0)
                bounty.EngagementTainted = true;

            bool preyWiped = prey.Members.All(m => !m.IsAlive);
            bool huntersWiped = bounty.Members.All(m => !m.IsAlive);

            if (preyWiped || huntersWiped)
            {
                ResolveEngagement(bounty, preyWiped);
                return;
            }

            if (currentTime - bounty.EngagementLastContact > Properties.PREDATOR_ENGAGEMENT_TIMEOUT * 1000L)
            {
                log.Info($"[PREDATOR] Engagement between {bounty.GetDisplayName()} and {prey.GetDisplayName()} timed out with no result");
                bounty.ResetEngagement();
            }
        }

        private static void ResolveEngagement(PredatorBounty bounty, bool preyWiped)
        {
            PredatorBounty prey = bounty.PreyUnit;

            if (prey == null)
            {
                bounty.ResetEngagement();
                return;
            }

            int outsiders = CountEngagementOutsiders(bounty, prey);
            double winChance = PredatorMatchmaker.GetWinProbability(bounty, prey);

            log.Info($"[PREDATOR] Engagement resolved: {bounty.GetDisplayName()} (size {bounty.Size}) vs {prey.GetDisplayName()} (size {prey.Size}) - " +
                     $"{(preyWiped ? "hunters win" : "prey win")}, tainted={bounty.EngagementTainted}, outsiders={outsiders}, win={winChance:P0}");

            if (bounty.EngagementTainted)
            {
                bounty.ResetEngagementState();
                bounty.EngagementResolved = true;

                if (prey.PreyUnit == bounty)
                {
                    prey.ResetEngagementState();
                    prey.EngagementResolved = true;
                }

                return;
            }

            PredatorBounty winners = preyWiped ? bounty : prey;
            PredatorBounty losers = preyWiped ? prey : bounty;

            PredatorRewards.PayEngagementSide(bounty.EngagedHunters, preyWiped ? 1.0 : 0.5, prey.Size, bounty.Size,
                preyWiped ? $"Your band has slain {prey.GetDisplayName()}!" : "Your hunt fails.");

            PredatorRewards.PayEngagementSide(bounty.EngagedPrey, preyWiped ? 0.75 : 1.0, bounty.Size, prey.Size,
                preyWiped ? "Your band mounts a valiant defense." : $"Your band has slain your hunters, {bounty.GetDisplayName()}!");

            ApplyRatingUpdate(winners, losers);

            foreach (GamePlayer member in winners.Members)
                PredatorReputation.CreditWin(member, winners == bounty);

            foreach (GamePlayer member in losers.Members)
                PredatorReputation.CreditLoss(member);

            if (preyWiped)
            {
                string location = PredatorService.GetAnchor(prey)?.CurrentZone?.Description ?? "the frontier";

                List<PredatorBounty> allBounties = PredatorHuntState.SnapshotBounties();

                foreach (var activeBounty in allBounties)
                {
                    PredatorMessages.MessageUnit(activeBounty,
                        PredatorMessages.GetPredatorVictoryBroadcast(bounty.PrimaryRealm, bounty.GetDisplayName(), prey.GetDisplayName(), location),
                        eChatType.CT_System);
                }

                bounty.PreyUnit = null;
            }

            bounty.ResetEngagementState();
            bounty.EngagementResolved = true;

            if (prey.PreyUnit == bounty)
            {
                prey.ResetEngagementState();
                prey.EngagementResolved = true;
            }
        }

        private static void ApplyRatingUpdate(PredatorBounty winners, PredatorBounty losers)
        {
            var result = SkillModel.Rate([BuildTeam(winners.Members), BuildTeam(losers.Members)]).ToList();

            if (result.Count < 2)
                return;

            WriteBackRatings(winners.Members, result[0].Players);
            WriteBackRatings(losers.Members, result[1].Players);
        }

        internal static void WriteBackRatings(IList<GamePlayer> members, IEnumerable<IRating> ratings)
        {
            var updated = ratings.ToList();

            for (int i = 0; i < members.Count && i < updated.Count; i++)
            {
                CombatReputation rep = PredatorReputation.GetOrCreateReputation(members[i]);
                rep.SkillMu = updated[i].Mu;
                rep.SkillSigma = updated[i].Sigma;
            }
        }

        // ============= SKILL RATING =============

        private static PlackettLuce _skillModel;

        // Built on first use so the server property is loaded before Beta is read.
        internal static PlackettLuce SkillModel => _skillModel ??= new PlackettLuce { Beta = Properties.PREDATOR_SKILL_BETA };

        internal static Team BuildTeam(IEnumerable<GamePlayer> members)
        {
            return new Team
            {
                Players = members.Select(m =>
                {
                    CombatReputation rep = PredatorReputation.GetOrCreateReputation(m);
                    return SkillModel.Rating(rep.SkillMu, rep.SkillSigma);
                }).ToList()
            };
        }
    }
}
