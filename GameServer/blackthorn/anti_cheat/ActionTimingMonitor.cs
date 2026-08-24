using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.AntiCheat
{
    public static class ActionTimingMonitor
    {
        private const int CapturePairThreshold = 5;
        private const int RecentFeatureLimit = 64;
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConditionalWeakTable<GameClient, ClientState> States = new();
        private static readonly object ControlledAccountsLock = new();
        private static string _controlledAccountsSetting = string.Empty;
        private static HashSet<string> _controlledAccounts = new(StringComparer.OrdinalIgnoreCase);

        public static void Record(
            GameClient client,
            GSPacketIn packet,
            ActionTimingKind kind,
            byte primary,
            byte secondary,
            string name = null,
            int minimumBasePayloadSize = ActionTimingPacketTelemetry.SkillAndSpellBasePayloadSize,
            ActionTimingOutcome outcome = ActionTimingOutcome.Unknown)
        {
            if (!Properties.ACTION_TIMING_DETECTION_ENABLED || client?.Player == null)
                return;

            uint? clientTimestamp = ActionTimingPacketTelemetry.TryReadClientTimestamp(
                packet,
                out uint timestamp,
                minimumBasePayloadSize)
                ? timestamp
                : null;
            if (!clientTimestamp.HasValue)
                return;

            long serverTimestamp = MonotonicMilliseconds();
            DateTime observedAtUtc = DateTime.UtcNow;
            var action = new ActionTimingKey(kind, primary, secondary, name);
            ClientState state = States.GetValue(client, static _ => new ClientState());
            var sample = new ActionTimingSample(
                serverTimestamp,
                clientTimestamp,
                packet.Sequence,
                state.SessionId,
                action,
                outcome);
            ActionTimingFeature feature;

            lock (state.SyncRoot)
            {
                feature = state.Analyzer.Record(sample);
                state.Remember(observedAtUtc, feature);
                ActionTimingPersistenceService.Record(client, observedAtUtc, feature);

                if (state.CaptureId == null && IsControlledTestAccount(client.Account?.Name))
                {
                    state.BeginCapture(client, observedAtUtc, "controlled test account");
                }
                else if (state.CaptureId == null && state.PopulationSample)
                {
                    state.BeginCapture(client, observedAtUtc, "one-percent population sample");
                }
                else if (state.CaptureId == null
                    && feature.Pair is { } pair
                    && state.CountPair(pair) >= CapturePairThreshold)
                {
                    state.BeginCapture(client, observedAtUtc, "repeated ordered action pair");
                }
                else if (state.CaptureId != null)
                {
                    state.WriteCaptureEvent(observedAtUtc, feature);
                }
            }

            if (Properties.ACTION_TIMING_TIMESTAMP_LOGGING_ENABLED)
            {
                Log.Info(
                    $"[ActionTimingTimestamp] account='{client.Account?.Name ?? "<unknown>"}' " +
                    $"character='{client.Player.Name ?? "<unknown>"}' action='{action}' sequence={packet.Sequence} " +
                    $"outcome={outcome} clientTimestampMs={(clientTimestamp.HasValue ? clientTimestamp.Value.ToString() : "<missing>")} " +
                    $"serverTimestampMs={serverTimestamp} packetDataBytes={packet.Length}");
            }
        }

        private static long MonotonicMilliseconds() =>
            Stopwatch.GetTimestamp() * 1_000L / Stopwatch.Frequency;

        private static bool IsControlledTestAccount(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return false;

            string setting = Properties.ACTION_TIMING_CONTROLLED_TEST_ACCOUNTS ?? string.Empty;
            if (!string.Equals(setting, _controlledAccountsSetting, StringComparison.Ordinal))
            {
                lock (ControlledAccountsLock)
                {
                    if (!string.Equals(setting, _controlledAccountsSetting, StringComparison.Ordinal))
                    {
                        _controlledAccounts = new HashSet<string>(
                            setting.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                            StringComparer.OrdinalIgnoreCase);
                        _controlledAccountsSetting = setting;
                    }
                }
            }

            return _controlledAccounts.Contains(accountName);
        }

        private sealed class ClientState
        {
            private readonly Queue<RecentFeature> _recent = new(RecentFeatureLimit);
            private readonly Dictionary<PairKey, int> _pairCounts = new();
            private int _captureOrdinal;

            public ClientState()
            {
                SessionId = Guid.NewGuid().ToString("N");
                PopulationSample = unchecked((uint)StringComparer.Ordinal.GetHashCode(SessionId)) % 100 == 0;
            }

            public object SyncRoot { get; } = new();
            public string SessionId { get; }
            public bool PopulationSample { get; }
            public ActionTimingAnalyzer Analyzer { get; } = new();
            public string CaptureId { get; private set; }

            public void Remember(DateTime observedAtUtc, ActionTimingFeature feature)
            {
                if (_recent.Count == RecentFeatureLimit)
                    _recent.Dequeue();
                _recent.Enqueue(new RecentFeature(observedAtUtc, feature));
            }

            public int CountPair(ActionTimingPair pair)
            {
                var key = new PairKey(pair.Initiator, pair.Follower);
                _pairCounts.TryGetValue(key, out int count);
                count++;
                _pairCounts[key] = count;
                return count;
            }

            public void BeginCapture(GameClient client, DateTime observedAtUtc, string reason)
            {
                CaptureId = ActionTimingPersistenceService.BeginCapture(
                    client,
                    SessionId,
                    observedAtUtc,
                    reason,
                    PopulationSample);
                if (CaptureId == null)
                    return;

                foreach (RecentFeature previous in _recent)
                    WriteCaptureEvent(previous.ObservedAtUtc, previous.Feature);
            }

            public void WriteCaptureEvent(DateTime observedAtUtc, ActionTimingFeature feature)
            {
                ActionTimingPersistenceService.RecordCaptureEvent(
                    CaptureId,
                    _captureOrdinal++,
                    observedAtUtc,
                    feature);
            }

            private readonly record struct PairKey(ActionTimingKey Initiator, ActionTimingKey Follower);
            private readonly record struct RecentFeature(DateTime ObservedAtUtc, ActionTimingFeature Feature);
        }
    }
}
