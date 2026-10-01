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
    /// Kill handling, unit engagement resolution and skill rating updates for the contender hunt.
    /// </summary>
    public static class ContenderEngagement
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public static void PreyKillsContender(ContenderBounty bounty, GamePlayer killer, GamePlayer victim)
        {
            if (bounty?.PreyUnit == null || bounty.Leader == null) return;

            GamePlayer contender = victim;
            GamePlayer prey = killer;
            bool unitScale = bounty.Size > 1 || bounty.PreyUnit.Size > 1;

            if (unitScale)
            {
                string unitLocation = $"{prey.CurrentZone.Description}";

                List<ContenderBounty> unitBounties = ContenderHuntState.SnapshotBounties();

                foreach (var activeBounty in unitBounties)
                {
                    ContenderMessages.MessageUnit(activeBounty, ContenderMessages.GetPreyVictoryBroadcast(prey.Realm, prey.Name, contender.Name, unitLocation), eChatType.CT_System);
                }

                return;
            }

            // Calculate damage as percentage of target's max HP
            double contenderDamagePercent = prey.XPGainers.TryGetValue(contender, out double contenderDamage)
                ? contenderDamage / prey.MaxHealth
                : 0;

            double preyDamagePercent = contender.XPGainers.TryGetValue(prey, out double preyDamage)
                ? preyDamage / contender.MaxHealth
                : 0;

            var addIns = new HashSet<GamePlayer>();
            CollectAddIns(bounty, bounty.PreyUnit, addIns);
            GetAddInFactors(bounty, bounty.PreyUnit, addIns, out double hunterFactor, out double preyFactor);

            string locationMessage = $"{prey.CurrentZone.Description}";

            // Broadcast: Prey defeated their hunter (to both normal and stealth hunters)
            List<ContenderBounty> allBounties = ContenderHuntState.SnapshotBounties();

            foreach (var activeBounty in allBounties)
            {
                ContenderMessages.MessageUnit(activeBounty, ContenderMessages.GetPreyVictoryBroadcast(prey.Realm, prey.Name, contender.Name, locationMessage), eChatType.CT_System);
            }

            // Award full reward to prey for successful defense (with rank bonus)
            var preyRankMultiplier = ContenderReputation.GetRankMultiplier(prey);
            var hunterRankMultiplier = ContenderReputation.GetRankMultiplier(contender);

            // Prey gets full base reward for successful defense, scaled by damage and rank bonus
            int preyReward = ContenderRewards.CalculateRPReward(bounty.Reward, preyDamagePercent, preyRankMultiplier, preyFactor);
            prey.GainRealmPoints(preyReward, false, false);
            prey.Out.SendMessage(
                $"You receive {preyReward} realm points for defeating your hunter! (Rank bonus: {preyRankMultiplier:F2}x){ContenderRewards.GetAddInNote(preyFactor)}",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);

            // Contender gets partial reward for their efforts, scaled by damage and rank bonus
            int contenderReward = ContenderRewards.CalculateRPReward(bounty.Reward, contenderDamagePercent, hunterRankMultiplier, 0.5 * hunterFactor);
            contender.GainRealmPoints(contenderReward, false, false);
            contender.Out.SendMessage(
                $"Your hunt fails, but you receive {contenderReward} realm points for your efforts! (Rank bonus: {hunterRankMultiplier:F2}x){ContenderRewards.GetAddInNote(hunterFactor)}",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);

            log.Info($"[CONTENDER] RP Awards - Prey {prey.Name} defeated {contender.Name}: Prey={preyReward} RP (damage={preyDamagePercent:F2}, rank={preyRankMultiplier:F2}, addInFactor={preyFactor:F2}), Contender={contenderReward} RP (damage={contenderDamagePercent:F2}, rank={hunterRankMultiplier:F2}, addInFactor={hunterFactor:F2})");

            ApplyRatingUpdate([prey], [contender], addIns.Where(p => p.Realm == prey.Realm).ToList(), addIns.Where(p => p.Realm == contender.Realm).ToList());
            ContenderReputation.UpdateCombatReputation(contender, prey, false, addIns.Count == 0);
        }

        public static void ContenderKillsPrey(ContenderBounty bounty, GamePlayer killer, GamePlayer victim)
        {
            if (bounty?.PreyUnit == null || bounty.Leader == null) return;

            GamePlayer contender = killer;
            GamePlayer prey = victim;
            bool unitScale = bounty.Size > 1 || bounty.PreyUnit.Size > 1;

            if (unitScale)
            {
                string unitLocation = $"{prey.CurrentZone.Description}";

                List<ContenderBounty> unitBounties = ContenderHuntState.SnapshotBounties();

                foreach (var activeBounty in unitBounties)
                {
                    ContenderMessages.MessageUnit(activeBounty, ContenderMessages.GetContenderVictoryBroadcast(contender.Realm, contender.Name, prey.Name, unitLocation), eChatType.CT_System);
                }

                ContenderCallingCards.CreateDeathLocation(contender, prey, new Point3D(prey.X, prey.Y, prey.Z), prey.CurrentZone.ID, prey.CurrentRegionID);
                return;
            }

            // Calculate damage as percentage of target's max HP
            double contenderDamagePercent = prey.XPGainers.TryGetValue(contender, out double contenderDamage)
                ? contenderDamage / prey.MaxHealth
                : 0;

            double preyDamagePercent = contender.XPGainers.TryGetValue(prey, out double preyDamage)
                ? preyDamage / contender.MaxHealth
                : 0;

            var addIns = new HashSet<GamePlayer>();
            CollectAddIns(bounty, bounty.PreyUnit, addIns);
            GetAddInFactors(bounty, bounty.PreyUnit, addIns, out double hunterFactor, out double preyFactor);

            string locationMessage = $"{prey.CurrentZone.Description}";

            // Broadcast: Contender successfully hunted their prey (to both normal and stealth hunters)
            List<ContenderBounty> allBounties = ContenderHuntState.SnapshotBounties();

            foreach (var activeBounty in allBounties)
            {
                ContenderMessages.MessageUnit(activeBounty, ContenderMessages.GetContenderVictoryBroadcast(contender.Realm, contender.Name, prey.Name, locationMessage), eChatType.CT_System);
            }

            // Streamlined RP award system - base reward scaled by participation and rank bonus
            var hunterRankMultiplier = ContenderReputation.GetRankMultiplier(contender);
            var preyRankMultiplier = ContenderReputation.GetRankMultiplier(prey);

            // Contender gets full base reward for successful hunt, scaled by damage and rank bonus
            int contenderReward = ContenderRewards.CalculateRPReward(bounty.Reward, contenderDamagePercent, hunterRankMultiplier, hunterFactor);
            if (contenderReward > 0)
            {
                contender.GainRealmPoints(contenderReward, false, false);
                contender.Out.SendMessage(
                    $"You receive {contenderReward} realm points for slaying your prey! (Rank bonus: {hunterRankMultiplier:F2}x){ContenderRewards.GetAddInNote(hunterFactor)}",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }

            // Prey gets partial reward for defensive efforts, scaled by damage and rank bonus
            int preyReward = ContenderRewards.CalculateRPReward(bounty.Reward, preyDamagePercent, preyRankMultiplier, 0.75 * preyFactor);
            if (preyReward > 0)
            {
                prey.GainRealmPoints(preyReward, false, false);
                prey.Out.SendMessage(
                    $"You receive {preyReward} realm points for a valiant defense! (Rank bonus: {preyRankMultiplier:F2}x){ContenderRewards.GetAddInNote(preyFactor)}",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }

            log.Info($"[CONTENDER] RP Awards - Contender {contender.Name} killed {prey.Name}: Contender={contenderReward} RP (damage={contenderDamagePercent:F2}, rank={hunterRankMultiplier:F2}, addInFactor={hunterFactor:F2}), Prey={preyReward} RP (damage={preyDamagePercent:F2}, rank={preyRankMultiplier:F2}, addInFactor={preyFactor:F2})");

            ApplyRatingUpdate([contender], [prey], addIns.Where(p => p.Realm == contender.Realm).ToList(), addIns.Where(p => p.Realm == prey.Realm).ToList());

            bounty.PreyUnit = null;

            // Update reputation system and create death location
            ContenderReputation.UpdateCombatReputation(contender, prey, true, addIns.Count == 0);
            ContenderCallingCards.CreateDeathLocation(contender, prey, new Point3D(prey.X, prey.Y, prey.Z), prey.CurrentZone.ID, prey.CurrentRegionID);
        }

        /// <summary>
        /// Adds every player in either side's combat sessions who belongs to neither unit but shares a realm with one of them.
        /// Third-realm players are hostile to both sides and are not counted.
        /// </summary>
        private static void CollectAddIns(ContenderBounty hunterUnit, ContenderBounty preyUnit, HashSet<GamePlayer> addIns)
        {
            foreach (GamePlayer member in hunterUnit.Members.Concat(preyUnit.Members))
            {
                if (member == null) continue;

                foreach (GamePlayer participant in member.GetCombatSessionParticipants())
                {
                    if (hunterUnit.Contains(participant) || preyUnit.Contains(participant))
                        continue;

                    if (participant.Realm == hunterUnit.PrimaryRealm || participant.Realm == preyUnit.PrimaryRealm)
                        addIns.Add(participant);
                }
            }
        }

        /// <summary>
        /// Reward factor per side. The win chance each side's add-ins gained over the matched fight reduces that side's
        /// rewards, reaching zero at CONTENDER_ADDIN_ZERO_SHIFT.
        /// </summary>
        private static void GetAddInFactors(ContenderBounty hunterUnit, ContenderBounty preyUnit, IReadOnlyCollection<GamePlayer> addIns, out double hunterFactor, out double preyFactor)
        {
            hunterFactor = 1.0;
            preyFactor = 1.0;

            if (addIns.Count == 0)
                return;

            var hunterAddIns = addIns.Where(p => p.Realm == hunterUnit.PrimaryRealm).ToList();
            var preyAddIns = addIns.Where(p => p.Realm == preyUnit.PrimaryRealm).ToList();

            double matched = SkillModel.PredictWin([BuildTeam(hunterUnit.Members), BuildTeam(preyUnit.Members)]).First();
            double fought = SkillModel.PredictWin([BuildTeam(hunterUnit.Members, hunterAddIns), BuildTeam(preyUnit.Members, preyAddIns)]).First();
            double shift = fought - matched;

            hunterFactor = GetAddInFactor(shift);
            preyFactor = GetAddInFactor(-shift);
        }

        private static double GetAddInFactor(double shift)
        {
            if (shift <= 0)
                return 1.0;

            return Math.Clamp(1.0 - shift / Properties.CONTENDER_ADDIN_ZERO_SHIFT, 0.0, 1.0);
        }

        /// <summary>
        /// Tracks contact between a hunter unit and its prey unit and resolves the engagement on a wipe or a contact timeout.
        /// Solo-versus-solo hunts keep the per-kill path and never reach here.
        /// </summary>
        internal static void UpdateEngagement(ContenderBounty bounty, long currentTime)
        {
            ContenderBounty prey = bounty.PreyUnit;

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
                    log.Info($"[CONTENDER] Engagement started: {bounty.GetDisplayName()} vs {prey.GetDisplayName()}");
                }

                bounty.EngagementLastContact = currentTime;
            }

            if (bounty.EngagementStart == 0)
                return;

            CollectAddIns(bounty, prey, bounty.EngagementAddIns);

            bool preyWiped = prey.Members.All(m => !m.IsAlive);
            bool huntersWiped = bounty.Members.All(m => !m.IsAlive);

            if (preyWiped || huntersWiped)
            {
                ResolveEngagement(bounty, preyWiped);
                return;
            }

            if (currentTime - bounty.EngagementLastContact > Properties.CONTENDER_ENGAGEMENT_TIMEOUT * 1000L)
            {
                log.Info($"[CONTENDER] Engagement between {bounty.GetDisplayName()} and {prey.GetDisplayName()} timed out with no result");
                bounty.ResetEngagement();
            }
        }

        private static void ResolveEngagement(ContenderBounty bounty, bool preyWiped)
        {
            ContenderBounty prey = bounty.PreyUnit;

            if (prey == null)
            {
                bounty.ResetEngagement();
                return;
            }

            GetAddInFactors(bounty, prey, bounty.EngagementAddIns, out double hunterFactor, out double preyFactor);
            double winChance = ContenderMatchmaker.GetWinProbability(bounty, prey);

            log.Info($"[CONTENDER] Engagement resolved: {bounty.GetDisplayName()} (size {bounty.Size}) vs {prey.GetDisplayName()} (size {prey.Size}) - " +
                     $"{(preyWiped ? "hunters win" : "prey win")}, addIns={bounty.EngagementAddIns.Count}, hunterFactor={hunterFactor:F2}, preyFactor={preyFactor:F2}, win={winChance:P0}");

            ContenderBounty winners = preyWiped ? bounty : prey;
            ContenderBounty losers = preyWiped ? prey : bounty;

            ContenderRewards.PayEngagementSide(bounty.EngagedHunters, (preyWiped ? 1.0 : 0.5) * hunterFactor, prey.Size, bounty.Size,
                preyWiped ? $"Your band has slain {prey.GetDisplayName()}!" : "Your hunt fails.", hunterFactor);

            ContenderRewards.PayEngagementSide(bounty.EngagedPrey, (preyWiped ? 0.75 : 1.0) * preyFactor, bounty.Size, prey.Size,
                preyWiped ? "Your band mounts a valiant defense." : $"Your band has slain your hunters, {bounty.GetDisplayName()}!", preyFactor);

            ApplyRatingUpdate(winners.Members, losers.Members,
                bounty.EngagementAddIns.Where(p => p.Realm == winners.PrimaryRealm).ToList(),
                bounty.EngagementAddIns.Where(p => p.Realm == losers.PrimaryRealm).ToList());

            if (bounty.EngagementAddIns.Count == 0)
            {
                foreach (GamePlayer member in winners.Members)
                    ContenderReputation.CreditWin(member, winners == bounty);

                foreach (GamePlayer member in losers.Members)
                    ContenderReputation.CreditLoss(member);
            }

            if (preyWiped)
            {
                string location = ContenderService.GetAnchor(prey)?.CurrentZone?.Description ?? "the frontier";

                List<ContenderBounty> allBounties = ContenderHuntState.SnapshotBounties();

                foreach (var activeBounty in allBounties)
                {
                    ContenderMessages.MessageUnit(activeBounty,
                        ContenderMessages.GetContenderVictoryBroadcast(bounty.PrimaryRealm, bounty.GetDisplayName(), prey.GetDisplayName(), location),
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

        /// <summary>
        /// Rates the fight as it was fought, add-ins included at the default rating. Only unit members are written back.
        /// </summary>
        private static void ApplyRatingUpdate(IList<GamePlayer> winners, IList<GamePlayer> losers, IReadOnlyCollection<GamePlayer> winnerAddIns, IReadOnlyCollection<GamePlayer> loserAddIns)
        {
            var result = SkillModel.Rate([BuildTeam(winners, winnerAddIns), BuildTeam(losers, loserAddIns)]).ToList();

            if (result.Count < 2)
                return;

            WriteBackRatings(winners, result[0].Players);
            WriteBackRatings(losers, result[1].Players);
        }

        private static void WriteBackRatings(IList<GamePlayer> members, IEnumerable<IRating> ratings)
        {
            var updated = ratings.ToList();

            for (int i = 0; i < members.Count && i < updated.Count; i++)
            {
                CombatReputation rep = ContenderReputation.GetOrCreateReputation(members[i]);
                rep.SkillMu = updated[i].Mu;
                rep.SkillSigma = updated[i].Sigma;
            }
        }

        // ============= SKILL RATING =============

        private static PlackettLuce _skillModel;

        // Built on first use so the server property is loaded before Beta is read.
        internal static PlackettLuce SkillModel => _skillModel ??= new PlackettLuce { Beta = Properties.CONTENDER_SKILL_BETA };

        internal static Team BuildTeam(IEnumerable<GamePlayer> members, IEnumerable<GamePlayer> addIns = null)
        {
            var players = members.Select(m =>
            {
                CombatReputation rep = ContenderReputation.GetOrCreateReputation(m);
                return SkillModel.Rating(rep.SkillMu, rep.SkillSigma);
            }).ToList();

            if (addIns != null)
                players.AddRange(addIns.Select(_ => SkillModel.Rating()));

            return new Team { Players = players };
        }
    }
}
