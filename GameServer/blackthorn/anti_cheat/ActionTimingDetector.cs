using System;
using System.Collections.Generic;

namespace DOL.GS.AntiCheat
{
    public enum ActionTimingKind : byte
    {
        Skill,
        Spell,
        Command
    }

    public enum ActionTimingOutcome : byte
    {
        Unknown,
        Rejected,
        Accepted
    }

    public readonly record struct ActionTimingKey(ActionTimingKind Kind, byte Primary, byte Secondary, string Name = null, string StableId = null)
    {
        public override string ToString() => StableId ?? PacketKey;
        public string PacketKey => Kind switch
        {
            ActionTimingKind.Skill => $"K:{Primary:X2}:{Secondary:X2}",
            ActionTimingKind.Spell => $"P:{Primary:X2}:{Secondary:X2}",
            ActionTimingKind.Command => $"C:{Name ?? "<unknown>"}",
            _ => $"?:{Primary:X2}:{Secondary:X2}"
        };

        public bool Equals(ActionTimingKey other) => StableId != null || other.StableId != null
            ? string.Equals(StableId, other.StableId, StringComparison.Ordinal)
            : Kind == other.Kind && Primary == other.Primary && Secondary == other.Secondary && Name == other.Name;

        public override int GetHashCode() => StableId != null
            ? StringComparer.Ordinal.GetHashCode(StableId)
            : HashCode.Combine(Kind, Primary, Secondary, Name);
    }

    /// <summary>
    /// What a client with key telemetry reports about the key behind an action. The hold belongs to
    /// the PREVIOUS stamped action (a key is still down when its own action is sent); the
    /// source flags belong to this one. Holds use window message time, about 16 ms steps.
    /// </summary>
    public readonly record struct ActionTimingKeyTelemetry(
        int PreviousHoldMs,
        bool FromKey,
        bool FromMouse,
        bool InjectedKnown,
        bool Injected);

    /// <summary>How long the key behind an earlier action was held.</summary>
    public readonly record struct ActionTimingHold(ActionTimingKey Action, int HoldMs);

    public readonly record struct ActionTimingSample(
        long ServerTimestampMs,
        uint? ClientTimestampMs,
        ushort PacketSequence,
        string SessionId,
        ActionTimingKey Action,
        ActionTimingOutcome Outcome,
        ActionTimingKeyTelemetry? Key = null);

    public readonly record struct ActionTimingPair(
        ActionTimingKey Initiator,
        ActionTimingKey Follower,
        int GapMs,
        bool UsedClientClock,
        bool SequenceContinuous,
        string SessionId,
        bool BothAccepted);

    public sealed record ActionTimingChain(
        ActionTimingKey[] Actions,
        int[] GapsMs,
        string SessionId,
        bool AllAccepted)
    {
        public int TotalDurationMs
        {
            get
            {
                int total = 0;
                foreach (int gap in GapsMs)
                    total += gap;
                return total;
            }
        }
    }

    public sealed record ActionTimingFeature(
        ActionTimingSample Sample,
        ActionTimingPair? Pair,
        ActionTimingChain CompletedChain = null,
        ActionTimingBurst CompletedBurst = null,
        ActionTimingHold? PreviousHold = null);

    public sealed record ActionTimingPatternEvidence(
        ActionTimingKey Initiator,
        ActionTimingKey Follower,
        int InitiatorCount,
        int PairCount,
        int AcceptedPairCount,
        int SessionCount,
        double CouplingRate,
        double MeanGapMs,
        double GapStandardDeviationMs,
        int MinimumGapMs,
        int MaximumGapMs);

    public sealed record ActionTimingRiskAssessment(
        bool HasSufficientEvidence,
        bool AutomationLikeCoupling,
        double EvidenceScore,
        string Reason);

    /// <summary>
    /// Converts one ordered action stream into timing features. The interface
    /// deliberately does not make enforcement decisions; longitudinal evidence
    /// is accumulated and calibrated separately.
    /// </summary>
    public sealed class ActionTimingAnalyzer
    {
        public const int MaximumPairGapMs = 350;
        public const int MinimumChainActions = 3;
        public const int MaximumChainActions = 8;
        private const int MaximumClientClockStepMs = 5_000;
        private ActionTimingSample? _previous;
        private readonly List<ActionTimingSample> _chainSamples = new(MaximumChainActions);
        private readonly List<int> _chainGaps = new(MaximumChainActions - 1);

        /// <summary>End a stream without joining the next character or incomplete packet to it.</summary>
        public ActionTimingChain Finish()
        {
            _previous = null;
            return CompleteChain();
        }

        public ActionTimingFeature Record(ActionTimingSample sample)
        {
            ActionTimingPair? pair = null;
            ActionTimingChain completedChain = null;
            if (!sample.ClientTimestampMs.HasValue)
            {
                completedChain = CompleteChain();
                _previous = null;
                return new ActionTimingFeature(sample, null, completedChain);
            }

            if (_previous is { } previous
                && string.Equals(previous.SessionId, sample.SessionId, StringComparison.Ordinal)
                && sample.ServerTimestampMs >= previous.ServerTimestampMs
                && TryGetClientGap(previous, sample, out int gap))
            {
                if (gap <= MaximumPairGapMs)
                {
                    pair = new ActionTimingPair(
                        previous.Action,
                        sample.Action,
                        gap,
                        true,
                        sample.PacketSequence == unchecked((ushort)(previous.PacketSequence + 1)),
                        sample.SessionId ?? string.Empty,
                        previous.Outcome == ActionTimingOutcome.Accepted && sample.Outcome == ActionTimingOutcome.Accepted);
                }
            }

            if (pair is { } adjacentPair)
            {
                if (_chainSamples.Count == 0)
                    _chainSamples.Add(_previous.Value);
                _chainSamples.Add(sample);
                _chainGaps.Add(adjacentPair.GapMs);

                if (_chainSamples.Count == MaximumChainActions)
                    completedChain = CompleteChain();
            }
            else
            {
                completedChain = CompleteChain();
                _chainSamples.Add(sample);
            }

            _previous = sample;
            return new ActionTimingFeature(sample, pair, completedChain);
        }

        private ActionTimingChain CompleteChain()
        {
            ActionTimingChain result = null;
            if (_chainSamples.Count >= MinimumChainActions)
            {
                var actions = new ActionTimingKey[_chainSamples.Count];
                bool allAccepted = true;
                for (int i = 0; i < _chainSamples.Count; i++)
                {
                    actions[i] = _chainSamples[i].Action;
                    allAccepted &= _chainSamples[i].Outcome == ActionTimingOutcome.Accepted;
                }

                result = new ActionTimingChain(
                    actions,
                    _chainGaps.ToArray(),
                    _chainSamples[0].SessionId ?? string.Empty,
                    allAccepted);
            }

            _chainSamples.Clear();
            _chainGaps.Clear();
            return result;
        }

        private static bool TryGetClientGap(ActionTimingSample previous, ActionTimingSample current, out int gap)
        {
            gap = 0;
            if (!previous.ClientTimestampMs.HasValue || !current.ClientTimestampMs.HasValue)
                return false;

            uint modularGap = unchecked(current.ClientTimestampMs.Value - previous.ClientTimestampMs.Value);
            if (modularGap > MaximumClientClockStepMs)
                return false;

            gap = (int)modularGap;
            return true;
        }

    }

    /// <summary>
    /// In-memory adapter used by tests and capture decisions. Production writes
    /// the same action and pair deltas to five-minute database buckets.
    /// </summary>
    public sealed class ActionTimingEvidenceAccumulator
    {
        private readonly Dictionary<ActionTimingKey, ActionTotals> _actions = new();
        private readonly Dictionary<PairKey, PairTotals> _pairs = new();

        public void Record(ActionTimingFeature feature)
        {
            if (!_actions.TryGetValue(feature.Sample.Action, out ActionTotals actionTotals))
            {
                actionTotals = new ActionTotals();
                _actions[feature.Sample.Action] = actionTotals;
            }

            actionTotals.Count++;
            actionTotals.Sessions.Add(feature.Sample.SessionId ?? string.Empty);

            if (feature.Pair is not { } pair)
                return;

            var key = new PairKey(pair.Initiator, pair.Follower);
            if (!_pairs.TryGetValue(key, out PairTotals totals))
            {
                totals = new PairTotals();
                _pairs[key] = totals;
            }

            totals.Count++;
            if (pair.BothAccepted)
                totals.AcceptedCount++;
            totals.Sessions.Add(pair.SessionId ?? string.Empty);
            totals.GapSum += pair.GapMs;
            totals.GapSquareSum += (double)pair.GapMs * pair.GapMs;
            totals.MinimumGap = Math.Min(totals.MinimumGap, pair.GapMs);
            totals.MaximumGap = Math.Max(totals.MaximumGap, pair.GapMs);
        }

        public ActionTimingPatternEvidence GetEvidence(ActionTimingKey initiator, ActionTimingKey follower)
        {
            _actions.TryGetValue(initiator, out ActionTotals actionTotals);
            _pairs.TryGetValue(new PairKey(initiator, follower), out PairTotals pairTotals);

            int initiatorCount = actionTotals?.Count ?? 0;
            int pairCount = pairTotals?.Count ?? 0;
            double mean = pairCount == 0 ? 0 : pairTotals.GapSum / pairCount;
            double variance = pairCount == 0
                ? 0
                : Math.Max(0, pairTotals.GapSquareSum / pairCount - mean * mean);

            return new ActionTimingPatternEvidence(
                initiator,
                follower,
                initiatorCount,
                pairCount,
                pairTotals?.AcceptedCount ?? 0,
                pairTotals?.Sessions.Count ?? 0,
                initiatorCount == 0 ? 0 : pairCount / (double)initiatorCount,
                mean,
                Math.Sqrt(variance),
                pairCount == 0 ? 0 : pairTotals.MinimumGap,
                pairCount == 0 ? 0 : pairTotals.MaximumGap);
        }

        private sealed class ActionTotals
        {
            public int Count;
            public HashSet<string> Sessions { get; } = new(StringComparer.Ordinal);
        }

        private sealed class PairTotals
        {
            public int Count;
            public int AcceptedCount;
            public long GapSum;
            public double GapSquareSum;
            public int MinimumGap = int.MaxValue;
            public int MaximumGap;
            public HashSet<string> Sessions { get; } = new(StringComparer.Ordinal);
        }

        private readonly record struct PairKey(ActionTimingKey Initiator, ActionTimingKey Follower);
    }

    public static class ActionTimingRiskModel
    {
        public const string Version = "coupling-v1-shadow";
        public const int MinimumInitiatorCount = 20;
        public const int MinimumSessionCount = 2;
        public const double MinimumAutomationLikeCoupling = 0.8;
        public const double MaximumAutomationLikeGapDeviationMs = 25;

        public static ActionTimingRiskAssessment Evaluate(ActionTimingPatternEvidence evidence)
        {
            bool sufficient = evidence.InitiatorCount >= MinimumInitiatorCount
                && evidence.SessionCount >= MinimumSessionCount;
            if (!sufficient)
            {
                return new ActionTimingRiskAssessment(
                    false,
                    false,
                    0,
                    $"insufficient evidence ({evidence.InitiatorCount}/{MinimumInitiatorCount} initiators, " +
                    $"{evidence.SessionCount}/{MinimumSessionCount} sessions)");
            }

            double couplingStrength = Math.Clamp(
                (evidence.CouplingRate - 0.5) / (1 - 0.5),
                0,
                1);
            double consistency = 1 - Math.Clamp(
                evidence.GapStandardDeviationMs / 100.0,
                0,
                1);
            double acceptedRatio = evidence.PairCount == 0
                ? 0
                : evidence.AcceptedPairCount / (double)evidence.PairCount;
            double score = Math.Round(100 * (
                couplingStrength * 0.60
                + consistency * 0.25
                + acceptedRatio * 0.15), 3);
            bool automationLike = evidence.CouplingRate >= MinimumAutomationLikeCoupling
                && evidence.GapStandardDeviationMs <= MaximumAutomationLikeGapDeviationMs;

            return new ActionTimingRiskAssessment(
                true,
                automationLike,
                score,
                automationLike
                    ? "repeated directional action coupling"
                    : "evidence sufficient but coupling resembles ordinary variation");
        }
    }
}
