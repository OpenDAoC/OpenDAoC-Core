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

    public readonly record struct ActionTimingKey(ActionTimingKind Kind, byte Primary, byte Secondary, string Name = null)
    {
        public override string ToString() => Kind switch
        {
            ActionTimingKind.Skill => $"K:{Primary:X2}:{Secondary:X2}",
            ActionTimingKind.Spell => $"P:{Primary:X2}:{Secondary:X2}",
            ActionTimingKind.Command => $"C:{Name ?? "<unknown>"}",
            _ => $"?:{Primary:X2}:{Secondary:X2}"
        };
    }

    public readonly record struct ActionTimingSample(
        long ServerTimestampMs,
        uint? ClientTimestampMs,
        ushort PacketSequence,
        ActionTimingKey Action);

    public sealed record ActionTimingDetectorOptions(
        int MaximumBurstGapMs = 30,
        int MinimumBurstActions = 3,
        double AlertScore = 8,
        double ScoreDecayPerMinute = 0.25,
        int RepeatedSignatureWindowMs = 300_000,
        int AlertCooldownMs = 600_000,
        int MaximumClientClockStepMs = 5_000);

    public sealed record ActionTimingObservation(
        bool Accepted,
        bool BurstCompleted,
        bool AlertRaised,
        double Score,
        int BurstSize,
        int BurstDurationMs,
        bool UsedClientClock,
        string Signature,
        string Reason);

    /// <summary>
    /// Scores repeated, super-human action packet bursts. This is deliberately an
    /// audit detector, not an enforcement mechanism: network batching and a
    /// client-provided clock can both produce misleading individual samples.
    /// </summary>
    public sealed class ActionTimingDetector
    {
        private const int MaximumRememberedSignatures = 32;
        private readonly ActionTimingDetectorOptions _options;
        private readonly List<ActionTimingKey> _burst = new(8);
        private readonly Dictionary<string, long> _recentSignatures = new(StringComparer.Ordinal);
        private ActionTimingSample? _previous;
        private long _burstStartServerMs;
        private uint? _burstStartClientMs;
        private bool _burstUsesClientClock;
        private int _lastScoredBurstSize;
        private long _lastScoreUpdateMs;
        private long _lastAlertMs = long.MinValue;
        private double _score;

        public ActionTimingDetector(ActionTimingDetectorOptions options = null)
        {
            _options = options ?? new ActionTimingDetectorOptions();
            if (_options.MaximumBurstGapMs < 1)
                throw new ArgumentOutOfRangeException(nameof(options), "Maximum burst gap must be positive.");
            if (_options.MinimumBurstActions < 3)
                throw new ArgumentOutOfRangeException(nameof(options), "At least three actions are required for a burst.");
            if (_options.AlertScore <= 0)
                throw new ArgumentOutOfRangeException(nameof(options), "Alert score must be positive.");
        }

        public double Score => _score;

        public ActionTimingObservation Record(ActionTimingSample sample)
        {
            if (_previous is { } previous)
            {
                if (sample.ServerTimestampMs < previous.ServerTimestampMs)
                {
                    ResetBurst(sample);
                    return Observation(false, false, 0, 0, false, null, "server clock moved backwards");
                }

                DecayScore(sample.ServerTimestampMs);
                int serverGap = SaturatingDifference(sample.ServerTimestampMs, previous.ServerTimestampMs);
                bool clientClockUsable = TryGetClientGap(previous, sample, out int clientGap);
                int effectiveGap = clientClockUsable ? clientGap : serverGap;

                if (effectiveGap <= _options.MaximumBurstGapMs)
                {
                    _burst.Add(sample.Action);
                    _burstUsesClientClock &= clientClockUsable;
                    _previous = sample;
                    ScoreNewBurstAction(clientClockUsable);
                    int duration = CurrentBurstDuration(sample);
                    bool alert = TryRaiseAlert(sample.ServerTimestampMs);
                    return Observation(true, false, _burst.Count, duration, _burstUsesClientClock, Signature(_burst),
                        alert ? "suspicion threshold reached" : "action joined current burst", alert);
                }

                ActionTimingObservation completed = CompleteBurst(sample.ServerTimestampMs);
                StartBurst(sample);
                return completed;
            }

            _lastScoreUpdateMs = sample.ServerTimestampMs;
            StartBurst(sample);
            return Observation(true, false, 1, 0, sample.ClientTimestampMs.HasValue, null, "first action");
        }

        private ActionTimingObservation CompleteBurst(long nowMs)
        {
            int size = _burst.Count;
            int duration = PreviousBurstDuration();
            string signature = size >= _options.MinimumBurstActions ? Signature(_burst) : null;
            bool repeated = false;

            if (signature != null)
            {
                if (_recentSignatures.TryGetValue(signature, out long previousAt)
                    && nowMs - previousAt <= _options.RepeatedSignatureWindowMs)
                {
                    _score += 2.5;
                    repeated = true;
                }

                RememberSignature(signature, nowMs);
            }

            bool alert = TryRaiseAlert(nowMs);
            return Observation(true, true, size, duration, _burstUsesClientClock, signature,
                repeated ? "repeated burst signature" : signature != null ? "rapid action burst" : "normal action spacing", alert);
        }

        private void ScoreNewBurstAction(bool clientClockUsable)
        {
            if (_burst.Count < _options.MinimumBurstActions || _burst.Count <= _lastScoredBurstSize)
                return;

            // Client timing avoids false positives caused solely by TCP receive
            // batching. Server-only bursts still accrue evidence, but more slowly.
            if (_burst.Count == _options.MinimumBurstActions)
                _score += clientClockUsable ? 1.5 : 1.0;
            else
                _score += clientClockUsable ? 0.75 : 0.5;

            _lastScoredBurstSize = _burst.Count;
        }

        private bool TryRaiseAlert(long nowMs)
        {
            if (_score < _options.AlertScore)
                return false;

            if (_lastAlertMs != long.MinValue && nowMs - _lastAlertMs < _options.AlertCooldownMs)
                return false;

            _lastAlertMs = nowMs;
            return true;
        }

        private void StartBurst(ActionTimingSample sample)
        {
            _burst.Clear();
            _burst.Add(sample.Action);
            _burstStartServerMs = sample.ServerTimestampMs;
            _burstStartClientMs = sample.ClientTimestampMs;
            _burstUsesClientClock = sample.ClientTimestampMs.HasValue;
            _lastScoredBurstSize = 0;
            _previous = sample;
        }

        private void ResetBurst(ActionTimingSample sample)
        {
            _score = 0;
            _recentSignatures.Clear();
            _lastScoreUpdateMs = sample.ServerTimestampMs;
            StartBurst(sample);
        }

        private bool TryGetClientGap(ActionTimingSample previous, ActionTimingSample current, out int gap)
        {
            gap = 0;
            if (!previous.ClientTimestampMs.HasValue || !current.ClientTimestampMs.HasValue)
                return false;

            uint modularGap = unchecked(current.ClientTimestampMs.Value - previous.ClientTimestampMs.Value);
            if (modularGap > _options.MaximumClientClockStepMs)
                return false;

            gap = (int)modularGap;
            return true;
        }

        private int CurrentBurstDuration(ActionTimingSample sample)
        {
            if (_burstUsesClientClock && _burstStartClientMs.HasValue && sample.ClientTimestampMs.HasValue)
            {
                uint clientDuration = unchecked(sample.ClientTimestampMs.Value - _burstStartClientMs.Value);
                if (clientDuration <= int.MaxValue)
                    return (int)clientDuration;
            }

            return SaturatingDifference(sample.ServerTimestampMs, _burstStartServerMs);
        }

        private int PreviousBurstDuration()
        {
            if (_previous is not { } previous)
                return 0;

            return CurrentBurstDuration(previous);
        }

        private void DecayScore(long nowMs)
        {
            if (nowMs <= _lastScoreUpdateMs)
                return;

            double elapsedMinutes = (nowMs - _lastScoreUpdateMs) / 60_000.0;
            _score = Math.Max(0, _score - elapsedMinutes * _options.ScoreDecayPerMinute);
            _lastScoreUpdateMs = nowMs;
        }

        private void RememberSignature(string signature, long nowMs)
        {
            if (!_recentSignatures.ContainsKey(signature) && _recentSignatures.Count >= MaximumRememberedSignatures)
            {
                string oldestKey = null;
                long oldestAt = long.MaxValue;
                foreach ((string key, long value) in _recentSignatures)
                {
                    if (value < oldestAt)
                    {
                        oldestAt = value;
                        oldestKey = key;
                    }
                }

                if (oldestKey != null)
                    _recentSignatures.Remove(oldestKey);
            }

            _recentSignatures[signature] = nowMs;
        }

        private static string Signature(List<ActionTimingKey> actions) => string.Join(">", actions);

        private static int SaturatingDifference(long later, long earlier)
        {
            long difference = later - earlier;
            return difference >= int.MaxValue ? int.MaxValue : (int)Math.Max(0, difference);
        }

        private ActionTimingObservation Observation(
            bool accepted,
            bool completed,
            int size,
            int duration,
            bool usedClientClock,
            string signature,
            string reason,
            bool alert = false) =>
            new(accepted, completed, alert, _score, size, duration, usedClientClock, signature, reason);
    }
}
