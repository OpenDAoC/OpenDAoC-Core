using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Events;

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

        static ActionTimingMonitor()
        {
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnLeaving);
            GameEventMgr.AddHandler(GameClientEvent.Disconnected, OnLeaving);
        }

        private static void OnLeaving(DOLEvent e, object sender, EventArgs args)
        {
            GameClient client = sender is GamePlayer player ? player.Client : sender as GameClient;
            if (client == null || !States.TryGetValue(client, out ClientState state)) return;
            lock (state.SyncRoot) state.Finish();
            States.Remove(client);
        }

        public static void FinishAll()
        {
            foreach (var entry in States)
                lock (entry.Value.SyncRoot) entry.Value.Finish();
        }

        public static void Record(
            GameClient client,
            GSPacketIn packet,
            ActionTimingKind kind,
            byte primary,
            byte secondary,
            string name = null,
            int minimumBasePayloadSize = ActionTimingPacketTelemetry.SkillAndSpellBasePayloadSize,
            ActionTimingOutcome outcome = ActionTimingOutcome.Unknown,
            Skill resolvedSkill = null)
        {
            if (!Properties.ACTION_TIMING_DETECTION_ENABLED || client?.Player == null)
                return;

            uint? clientTimestamp = ActionTimingPacketTelemetry.TryReadClientTimestamp(
                packet,
                out uint timestamp,
                minimumBasePayloadSize)
                ? timestamp
                : null;
            long serverTimestamp = MonotonicMilliseconds();
            DateTime observedAtUtc = DateTime.UtcNow;
            var action = new ActionTimingKey(kind, primary, secondary, name,
                kind == ActionTimingKind.Command ? $"C:{name ?? "<unknown>"}" : ActionTimingIdentity.Resolve(resolvedSkill) ?? $"U:{kind}:{primary:X2}:{secondary:X2}");
            ClientState state = States.GetValue(client, static _ => new ClientState());
            ActionTimingFeature feature;

            lock (state.SyncRoot)
            {
                state.EnsureCharacter(client);
                var sample = new ActionTimingSample(serverTimestamp, clientTimestamp, packet.Sequence, state.SessionId, action, outcome);
                feature = state.Analyzer.Record(sample);
                state.Remember(observedAtUtc, feature);
                ActionTimingPersistenceService.Record(client, observedAtUtc, feature);

                bool active = state.IsCaptureActive(observedAtUtc);
                bool triggered = feature.Pair is { } pair
                    && ActionTimingStoragePolicy.DifferentActions(pair.Initiator, pair.Follower)
                    && state.CountPair(pair) >= CapturePairThreshold;
                if (active)
                {
                    state.WriteCaptureEvent(observedAtUtc, feature);
                }
                else if (triggered && state.TryMarkCandidate(feature.Pair.Value, observedAtUtc))
                {
                    var candidate = feature.Pair.Value;
                    // Stable, bounded identifier is also persisted for restart-safe deduplication.
                    string signature = "pattern:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes(candidate.Initiator + "\n" + candidate.Follower)));
                    state.BeginCapture(client, observedAtUtc, signature);
                }
                else if (!state.BaselineAttempted && (state.PopulationSample || IsControlledTestAccount(client.Account?.Name)))
                {
                    state.BaselineAttempted = true;
                    state.BeginCapture(client, observedAtUtc, "baseline");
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
            private readonly HashSet<PairKey> _captureCandidates = new();
            private DateTime _candidateDay;
            private int _captureOrdinal;
            private DateTime _captureStartedAt;

            public ClientState()
            {
                SessionId = Guid.NewGuid().ToString("N");
                PopulationSample = unchecked((uint)StringComparer.Ordinal.GetHashCode(SessionId)) % 100 == 0;
            }

            public object SyncRoot { get; } = new();
            public string SessionId { get; private set; }
            public bool PopulationSample { get; }
            public ActionTimingAnalyzer Analyzer { get; } = new();
            public string CaptureId { get; private set; }
            public bool BaselineAttempted { get; set; }
            public bool IsCaptureActive(DateTime now) => CaptureId != null &&
                ActionTimingStoragePolicy.CanRecord(_captureOrdinal, _captureStartedAt, now);
            private string _characterId;
            private string _accountName;
            private string _characterName;
            private ActionTimingSample _lastSample;
            private DateTime _lastObserved;

            public void Finish() => ActionTimingPersistenceService.RecordCompletedChain(
                _accountName, _characterId, _characterName, _lastObserved, _lastSample, Analyzer.Finish());

            public void EnsureCharacter(GameClient client)
            {
                string characterId = client.Player.DBCharacter?.ObjectId ?? client.Player.InternalID ?? string.Empty;
                if (_characterId == characterId) return;
                // A capture is always owned by one character, even when a client connection is reused.
                Finish();
                _recent.Clear();
                _pairCounts.Clear();
                CaptureId = null;
                _captureOrdinal = 0;
                if (_characterId != null) SessionId = Guid.NewGuid().ToString("N");
                _characterId = characterId;
                _accountName = client.Account?.Name ?? string.Empty;
                _characterName = client.Player.Name ?? string.Empty;
            }

            public void Remember(DateTime observedAtUtc, ActionTimingFeature feature)
            {
                _lastSample = feature.Sample;
                _lastObserved = observedAtUtc;
                if (_recent.Count == RecentFeatureLimit)
                    _recent.Dequeue();
                _recent.Enqueue(new RecentFeature(observedAtUtc, feature));
            }

            public bool TryMarkCandidate(ActionTimingPair pair, DateTime now)
            {
                if (_candidateDay != now.Date) { _captureCandidates.Clear(); _candidateDay = now.Date; }
                return _captureCandidates.Count < 4096 && _captureCandidates.Add(new PairKey(pair.Initiator, pair.Follower));
            }

            public int CountPair(ActionTimingPair pair)
            {
                var key = new PairKey(pair.Initiator, pair.Follower);
                if (_pairCounts.Count >= 4096 && !_pairCounts.ContainsKey(key))
                    _pairCounts.Clear();
                _pairCounts.TryGetValue(key, out int count);
                count++;
                _pairCounts[key] = count;
                return count;
            }

            public void BeginCapture(GameClient client, DateTime observedAtUtc, string reason)
            {
                _captureStartedAt = observedAtUtc;
                CaptureId = ActionTimingPersistenceService.BeginCapture(
                    client,
                    SessionId,
                    observedAtUtc,
                    reason,
                    PopulationSample);
                if (CaptureId == null)
                    return;

                _captureOrdinal = 0;
                foreach (RecentFeature previous in _recent)
                    WriteCaptureEvent(previous.ObservedAtUtc, previous.Feature);
            }

            public void WriteCaptureEvent(DateTime observedAtUtc, ActionTimingFeature feature)
            {
                // Each new approved pattern gets its own bounded recording.
                if (!ActionTimingStoragePolicy.CanRecord(_captureOrdinal, _captureStartedAt, observedAtUtc)) return;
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
