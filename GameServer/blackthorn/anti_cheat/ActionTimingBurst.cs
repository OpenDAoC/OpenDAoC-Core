using System;
using System.Collections.Generic;

namespace DOL.GS.AntiCheat
{
    /// <summary>
    /// Several different skills, styles or spells built by the client almost at the
    /// same moment, which is what one key bound to many actions produces.
    /// </summary>
    public sealed record ActionTimingBurst(
        ActionTimingKey[] Actions,
        int[] GapsMs,
        string SessionId,
        bool AllAccepted)
    {
        public const string Separator = " → ";

        /// <summary>Key hold per action in ms, -1 where the client did not report one. Empty without key telemetry.</summary>
        public int[] HoldsMs { get; init; } = Array.Empty<int>();
        /// <summary>Actions the client tied to a key press.</summary>
        public int KeyPressCount { get; init; }
        /// <summary>Of those, presses Windows marked as synthetic input.</summary>
        public int InjectedCount { get; init; }

        public int SpanMs
        {
            get
            {
                int total = 0;
                foreach (int gap in GapsMs)
                    total += gap;
                return total;
            }
        }

        /// <summary>Every step is as fast as a no-pause key script: at most three client clock ticks.</summary>
        public bool IsTight
        {
            get
            {
                foreach (int gap in GapsMs)
                    if (gap > ActionTimingBurstTracker.TightStepMs) return false;
                return true;
            }
        }

        /// <summary>Ordered identity, kept to show how often the order changes.</summary>
        public string Signature => string.Join(Separator, Array.ConvertAll(Actions, action => action.ToString()));

        /// <summary>Order-independent identity: this is the pattern that is assessed.</summary>
        public string SetKey
        {
            get
            {
                string[] keys = Array.ConvertAll(Actions, action => action.ToString());
                Array.Sort(keys, StringComparer.Ordinal);
                return string.Join("\n", keys);
            }
        }
    }

    /// <summary>
    /// Cuts one session's skill and spell stream into bursts. A burst ends at the first
    /// pause longer than <see cref="MaximumStepMs"/> or when an action repeats, so a key
    /// held down or spammed yields the same burst again and again instead of one long run.
    /// Commands are skipped: they neither join nor break a burst.
    /// </summary>
    public sealed class ActionTimingBurstTracker
    {
        // Measured on the 1.127 client (GetTickCount, ~16 ms ticks, one quickbar action per frame):
        // a key script holding each key 20 ms steps 0-47 ms; one waiting 30-60 ms steps 15-79 ms.
        public const int MaximumStepMs = 80;
        public const int TightStepMs = 50;
        public const int MinimumActions = 2;
        public const int MaximumActions = 8;
        private readonly List<ActionTimingSample> _samples = new(MaximumActions);
        private readonly List<int> _gaps = new(MaximumActions - 1);
        private readonly List<int> _holds = new(MaximumActions);

        /// <summary>
        /// The hold of the action sent with <paramref name="packetSequence"/>, reported by the
        /// client with the action after it. Call before <see cref="Record"/> for that later action.
        /// </summary>
        public void SetHold(ushort packetSequence, int holdMs)
        {
            int last = _samples.Count - 1;
            if (last >= 0 && _samples[last].PacketSequence == packetSequence)
                _holds[last] = holdMs;
        }

        /// <summary>Returns the burst this sample closed, or null.</summary>
        public ActionTimingBurst Record(ActionTimingSample sample)
        {
            if (sample.Action.Kind == ActionTimingKind.Command)
                return null;
            if (!sample.ClientTimestampMs.HasValue)
                return Finish();

            if (_samples.Count is > 0 and < MaximumActions)
            {
                ActionTimingSample last = _samples[^1];
                uint gap = unchecked(sample.ClientTimestampMs.Value - last.ClientTimestampMs.Value);
                if (gap <= MaximumStepMs
                    && string.Equals(last.SessionId, sample.SessionId, StringComparison.Ordinal)
                    && !Contains(sample.Action))
                {
                    _samples.Add(sample);
                    _holds.Add(-1);
                    _gaps.Add((int)gap);
                    return null;
                }
            }

            ActionTimingBurst completed = Finish();
            _samples.Add(sample);
            _holds.Add(-1);
            return completed;
        }

        /// <summary>End the stream without joining the next character or session to it.</summary>
        public ActionTimingBurst Finish()
        {
            ActionTimingBurst result = null;
            if (_samples.Count >= MinimumActions)
            {
                var actions = new ActionTimingKey[_samples.Count];
                bool allAccepted = true;
                int keyPresses = 0, injected = 0;
                for (int i = 0; i < _samples.Count; i++)
                {
                    actions[i] = _samples[i].Action;
                    allAccepted &= _samples[i].Outcome == ActionTimingOutcome.Accepted;
                    if (_samples[i].Key is { FromKey: true } key)
                    {
                        keyPresses++;
                        if (key.Injected) injected++;
                    }
                }

                result = new ActionTimingBurst(actions, _gaps.ToArray(), _samples[0].SessionId ?? string.Empty, allAccepted)
                {
                    HoldsMs = _holds.ToArray(),
                    KeyPressCount = keyPresses,
                    InjectedCount = injected
                };
            }

            _samples.Clear();
            _gaps.Clear();
            _holds.Clear();
            return result;
        }

        private bool Contains(ActionTimingKey action)
        {
            foreach (ActionTimingSample sample in _samples)
                if (sample.Action == action) return true;
            return false;
        }
    }

    public sealed record ActionTimingBurstAssessment(
        string SetKey,
        string Signature,
        int ActionCount,
        int BurstCount,
        double TightRate,
        double DominantOrderShare,
        double Coverage,
        double SyntheticShare,
        double MeanSpanMs,
        double Score,
        bool HasSufficientEvidence,
        bool OneKeyLike,
        string Reason);

    /// <summary>
    /// Shadow model for "one key sends many actions, repeatedly". It ranks for GM review
    /// and never blocks or punishes. A burst pattern is the SET of actions: the order they
    /// arrive in does not matter, so a script that shuffles its keys is the same pattern.
    /// What marks a script is that the whole set arrives together nearly every time any of
    /// it is used. A hand cannot do that: keys that land in one client frame collapse into
    /// one action, and slower presses fall outside the burst window.
    /// </summary>
    public static class ActionTimingBurstModel
    {
        public const string Version = "burst-v4-shadow";
        public const int MinimumBurstCount = 20;
        public const int SaturationBurstCount = 50;
        public const double MinimumTightRate = 0.9;
        /// <summary>Two keys can be rolled by hand, so a pair needs a higher share than three or more.</summary>
        public const double MinimumPairCoverage = 0.9;
        public const double MinimumCoverage = 0.8;
        /// <summary>Below this share of one order, the keys are being shuffled.</summary>
        public const double ShuffledOrderShare = 0.8;
        /// <summary>
        /// Share of a set's key presses Windows reported as synthetic input that flags it by itself.
        /// A key script that loses keys to the one-action-per-frame limit never reaches the coverage
        /// bar; a hand never produces synthetic presses.
        /// </summary>
        public const double MinimumSyntheticShare = 0.9;
        /// <summary>
        /// Remote-desktop and accessibility tools also produce synthetic presses, but they relay a
        /// person's keys with a person's hold times. The synthetic route therefore also needs the
        /// keys to be held for less than this, as key scripts do (people: about 50-150 ms).
        /// </summary>
        public const int ShortHoldMs = 40;
        public const double MinimumShortHoldShare = 0.9;

        /// <param name="burstCount">Bursts made of exactly these actions, in any order.</param>
        /// <param name="tightCount">Of those, bursts where every step was at most <see cref="ActionTimingBurstTracker.TightStepMs"/> ms.</param>
        /// <param name="dominantOrderCount">Of those, bursts in the most common order.</param>
        /// <param name="referenceMemberCount">Total uses, inside or outside bursts, of the action picked by <see cref="ReferenceCount"/>.</param>
        /// <summary>
        /// The use count coverage is measured against. For a pair it is the less-used action.
        /// For three or more it is the second least-used, so at least two actions must almost
        /// never appear without the whole set. A hand mashing three keys loses one of them
        /// often, which would otherwise make the lost key look bound to the burst.
        /// </summary>
        public static int ReferenceCount(int[] memberUseCounts)
        {
            if (memberUseCounts.Length == 0) return 0;
            int[] sorted = (int[])memberUseCounts.Clone();
            Array.Sort(sorted);
            return sorted[Math.Min(1, Math.Max(0, sorted.Length - 2))];
        }

        public static ActionTimingBurstAssessment Evaluate(
            string setKey,
            string signature,
            int actionCount,
            int burstCount,
            int tightCount,
            int dominantOrderCount,
            int referenceMemberCount,
            long spanSumMs,
            int keyPressCount = 0,
            int injectedCount = 0,
            int holdCount = 0,
            int shortHoldCount = 0)
        {
            double tightRate = burstCount == 0 ? 0 : tightCount / (double)burstCount;
            double order = burstCount == 0 ? 0 : Math.Min(1, dominantOrderCount / (double)burstCount);
            double coverage = referenceMemberCount == 0 ? 0 : Math.Min(1, burstCount / (double)referenceMemberCount);
            double meanSpan = burstCount == 0 ? 0 : spanSumMs / (double)burstCount;
            bool sufficient = burstCount >= MinimumBurstCount;
            double repetition = Math.Min(1, burstCount / (double)SaturationBurstCount);
            double synthetic = keyPressCount == 0 ? 0 : Math.Min(1, injectedCount / (double)keyPressCount);
            double shortHolds = holdCount == 0 ? 0 : Math.Min(1, shortHoldCount / (double)holdCount);
            // Synthetic presses only count when most of the set's actions came with key telemetry
            // and the keys were held as briefly as a script holds them.
            bool syntheticKeys = keyPressCount >= burstCount && synthetic >= MinimumSyntheticShare
                && holdCount >= burstCount && shortHolds >= MinimumShortHoldShare;
            bool together = coverage >= (actionCount <= 2 ? MinimumPairCoverage : MinimumCoverage);
            double score = Math.Round(100 * repetition * (Math.Max(coverage, syntheticKeys ? synthetic : 0) * 0.6 + tightRate * 0.4), 3);
            bool oneKeyLike = sufficient && (together || syntheticKeys);

            string reason;
            if (!sufficient)
                reason = $"insufficient evidence ({burstCount}/{MinimumBurstCount} bursts)";
            else if (!oneKeyLike)
                reason = "these actions are often used apart";
            else
                reason = $"{actionCount} actions sent together {burstCount} times"
                    + (syntheticKeys ? " by short synthetic key presses" : string.Empty)
                    + (tightRate >= MinimumTightRate ? ", at key-script speed" : ", with short pauses")
                    + (order < ShuffledOrderShare ? ", in shuffled order" : ", in the same order");
            return new ActionTimingBurstAssessment(setKey, signature, actionCount, burstCount, tightRate, order,
                coverage, synthetic, meanSpan, score, sufficient, oneKeyLike, reason);
        }
    }

    /// <summary>
    /// One character session's burst totals. Mirrors what DBEditor rebuilds from the
    /// burst and action buckets, so the server can start a raw capture at the right time.
    /// </summary>
    public sealed class ActionTimingBurstEvidence
    {
        private const int MaximumGroups = 1024;
        private readonly Dictionary<ActionTimingKey, int> _actionCounts = new();
        private readonly Dictionary<string, Totals> _sets = new(StringComparer.Ordinal);

        /// <summary>Count one skill or spell use. Call after <see cref="Record(ActionTimingBurst)"/> for the burst it closed.</summary>
        public void Count(ActionTimingSample sample)
        {
            if (sample.Action.Kind == ActionTimingKind.Command || !sample.ClientTimestampMs.HasValue)
                return;
            if (_actionCounts.Count >= MaximumGroups && !_actionCounts.ContainsKey(sample.Action))
                return;
            _actionCounts.TryGetValue(sample.Action, out int count);
            _actionCounts[sample.Action] = count + 1;
        }

        public ActionTimingBurstAssessment Record(ActionTimingBurst burst)
        {
            string setKey = burst.SetKey;
            if (!_sets.TryGetValue(setKey, out Totals totals))
            {
                if (_sets.Count >= MaximumGroups) return null;
                _sets[setKey] = totals = new Totals();
            }

            totals.Count++;
            if (burst.IsTight) totals.TightCount++;
            totals.SpanSum += burst.SpanMs;
            totals.KeyPresses += burst.KeyPressCount;
            totals.Injected += burst.InjectedCount;
            foreach (int hold in burst.HoldsMs)
            {
                if (hold < 0) continue;
                totals.Holds++;
                if (hold < ActionTimingBurstModel.ShortHoldMs) totals.ShortHolds++;
            }
            string signature = burst.Signature;
            totals.Orders.TryGetValue(signature, out int orderCount);
            totals.Orders[signature] = ++orderCount;
            if (orderCount > totals.DominantCount)
            {
                totals.DominantCount = orderCount;
                totals.DominantSignature = signature;
            }

            int[] uses = new int[burst.Actions.Length];
            for (int i = 0; i < uses.Length; i++)
                _actionCounts.TryGetValue(burst.Actions[i], out uses[i]);

            return ActionTimingBurstModel.Evaluate(setKey, totals.DominantSignature, burst.Actions.Length, totals.Count,
                totals.TightCount, totals.DominantCount, ActionTimingBurstModel.ReferenceCount(uses), totals.SpanSum,
                totals.KeyPresses, totals.Injected, totals.Holds, totals.ShortHolds);
        }

        private sealed class Totals
        {
            public int Count;
            public int TightCount;
            public long SpanSum;
            public int DominantCount;
            public int KeyPresses;
            public int Injected;
            public int Holds;
            public int ShortHolds;
            public string DominantSignature;
            // At most n! orders of a set of at most 8 actions; in practice a handful.
            public Dictionary<string, int> Orders { get; } = new(StringComparer.Ordinal);
        }
    }
}
