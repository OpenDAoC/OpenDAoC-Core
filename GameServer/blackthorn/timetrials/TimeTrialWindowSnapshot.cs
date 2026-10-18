using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DOL.GS
{
    /// <summary>
    /// What the Time Trial Guide's BTUI window shows: the trials currently open to
    /// the viewer's realm and whether each member of the viewer's group could enter.
    /// The service rechecks everything when the leader actually starts a run.
    /// </summary>
    public static class TimeTrialWindowSnapshot
    {
        // Open windows poll this every few seconds. A trial's details never change
        // (definitions load once and never reload), so each is built once and shared
        // between requests; only which trials are open and group readiness are per request.
        private static readonly ConditionalWeakTable<TimeTrialDefinition, object> _trialPayloads = new();

        public static object Build(GamePlayer viewer)
        {
            List<TimeTrialDefinition> definitions = TimeTrialService.Instance.GetCurrentTrials(viewer.Realm);
            object[] trials = new object[definitions.Count];
            for (int i = 0; i < trials.Length; i++)
                trials[i] = _trialPayloads.GetValue(definitions[i], DescribeTrial);

            GamePlayer leader = viewer.Group?.Leader ?? viewer;
            List<GamePlayer> members = viewer.Group?.GetPlayersInTheGroup() ?? new List<GamePlayer>(1) { viewer };

            // One lock on the trial service for the whole group, not one per member.
            Span<bool> inTrial = stackalloc bool[members.Count];
            TimeTrialService.Instance.GetInTrial(members, inTrial);

            MemberStatus[] group = new MemberStatus[members.Count];
            bool viewerInTrial = false;
            for (int i = 0; i < members.Count; i++)
            {
                group[i] = DescribeMember(members[i], leader, inTrial[i]);
                if (members[i] == viewer)
                    viewerInTrial = inTrial[i];
            }

            return new
            {
                success = true,
                viewer = new { name = viewer.Name, isLeader = leader == viewer, inTrial = viewerInTrial },
                returnable = DescribeReturnable(viewer),
                group,
                trials
            };
        }

        // The running trial the viewer is on the roster of but outside, or why they can't go back.
        private static object DescribeReturnable(GamePlayer viewer)
        {
            if (!TimeTrialService.Instance.TryGetReturnableRun(viewer, out TimeTrialRunState run, out string reason)
                && (run == null || viewer.CurrentRegion == run.Instance))
                return null;
            return new
            {
                displayName = run.Definition.DisplayName,
                canReturn = reason == null,
                awaitingPortal = TimeTrialService.IsAwaitingPortal(run, viewer),
                reason
            };
        }

        public sealed record MemberStatus(string Name, int Level, string ClassName, bool IsLeader, bool Ready, string Reason);

        // Mirrors TryStartTrial's per-player checks, except the per-trial minimum
        // level, which the window compares itself so one list serves every trial.
        private static MemberStatus DescribeMember(GamePlayer member, GamePlayer leader, bool inTrial)
        {
            string reason = null;
            if (member.Client == null)
                reason = "Offline";
            else if (member.Realm != leader.Realm)
                reason = "Wrong realm";
            else if (member != leader && (member.CurrentRegionID != leader.CurrentRegionID
                || !member.IsWithinRadius(leader, WorldMgr.MAX_EXPFORKILL_DISTANCE)))
                reason = "Too far from the leader";
            else if (!member.IsAlive)
                reason = "Dead";
            else if (member.InCombat)
                reason = "In combat";
            else if (inTrial)
                reason = "Already in a trial";

            return new MemberStatus(member.Name, member.Level, member.CharacterClass?.Name ?? string.Empty,
                member == leader, reason == null, reason);
        }

        private static object DescribeTrial(TimeTrialDefinition definition)
        {
            TimeTrialRules rules = definition.Rules;
            bool wave = definition.ObjectiveType == "wave_survival";
            return new
            {
                definitionId = definition.DefinitionId,
                displayName = definition.DisplayName,
                startsAtUtc = definition.StartsAtUtc == DateTime.MinValue ? (DateTime?)null : definition.StartsAtUtc,
                endsAtUtc = definition.EndsAtUtc == DateTime.MinValue ? (DateTime?)null : definition.EndsAtUtc,
                objectiveType = definition.ObjectiveType,
                description = rules.Describe(definition.ObjectiveType),
                minPlayers = rules.MinPlayers,
                maxPlayers = rules.MaxPlayers,
                minLevel = rules.MinLevel,
                mobLevel = rules.MobLevel,
                mobLevelBonus = rules.MobLevelBonus,
                timeLimitSeconds = rules.TimeLimitSeconds,
                gold = rules.Gold,
                silver = rules.Silver,
                bronze = rules.Bronze,
                meleeCleaveRadius = definition.MeleeCleaveRadius,
                missingMobPenaltySeconds = definition.ObjectiveType == "kill_all_mobs" ? rules.MissingMobPenaltySeconds : 0,
                deathExplosionDamage = rules.DeathExplosionDamage,
                deathExplosionRadius = rules.DeathExplosionRadius,
                waveCount = wave ? rules.WaveCount : 0,
                waveInitialMobs = wave ? rules.WaveInitialMobs : 0,
                waveFinalMobs = wave ? rules.GetWaveMobCount(rules.WaveCount) : 0,
                wavePreparationSeconds = wave ? rules.WavePreparationSeconds : 0,
                waveBreakSeconds = wave ? rules.WaveBreakSeconds : 0,
                waveLevelIncrease = wave ? rules.WaveLevelIncrease : 0,
                hasWaveBosses = wave && rules.WaveBossDirectorIds.Length > 0,
                mechanics = TimeTrialMechanics.Describe(definition)
            };
        }
    }
}
