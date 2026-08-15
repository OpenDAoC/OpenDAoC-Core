using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.AntiCheat
{
    public static class ActionTimingMonitor
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConditionalWeakTable<GameClient, ClientState> States = new();

        public static void Record(
            GameClient client,
            GSPacketIn packet,
            ActionTimingKind kind,
            byte primary,
            byte secondary,
            string name = null,
            int minimumBasePayloadSize = ActionTimingPacketTelemetry.SkillAndSpellBasePayloadSize)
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
            var action = new ActionTimingKey(kind, primary, secondary, name);
            var sample = new ActionTimingSample(
                serverTimestamp,
                clientTimestamp,
                packet.Sequence,
                action);

            // TEMPORARY: Keep this at info level while validating the patched 1.127 client.
            // Remove after client timestamp telemetry has been confirmed in production.
            Log.Info(
                $"[ActionTimingTimestamp] account='{client.Account?.Name ?? "<unknown>"}' " +
                $"character='{client.Player.Name ?? "<unknown>"}' action='{action}' sequence={packet.Sequence} " +
                $"clientTimestampMs={(clientTimestamp.HasValue ? clientTimestamp.Value.ToString() : "<missing>")} " +
                $"serverTimestampMs={serverTimestamp} packetDataBytes={packet.Length}");

            ClientState state = States.GetValue(client, static _ => new ClientState(CreateOptions()));
            ActionTimingObservation observation;

            lock (state.SyncRoot)
            {
                observation = state.Detector.Record(sample);
                state.LastObservation = observation;
            }

            if (observation.BurstCompleted
                && observation.BurstSize >= Math.Max(3, Properties.ACTION_TIMING_MINIMUM_BURST_ACTIONS))
            {
                SuspiciousActionBurstPersistenceService.Record(client, observation);
            }

            if (!observation.AlertRaised)
                return;

            string accountName = client.Account?.Name ?? "<unknown>";
            string characterName = client.Player.Name ?? "<unknown>";
            Log.Warn(
                $"Action-timing anomaly account='{accountName}' character='{characterName}' " +
                $"score={observation.Score:F2} burstActions={observation.BurstSize} " +
                $"burstDurationMs={observation.BurstDurationMs} clientClock={observation.UsedClientClock} " +
                $"signature='{observation.Signature ?? "<pending>"}' reason='{observation.Reason}'. " +
                "Audit only; this signal must not be used as sole evidence for enforcement.");
        }

        public static bool TryGetLastObservation(GameClient client, out ActionTimingObservation observation)
        {
            observation = null;
            if (client == null || !States.TryGetValue(client, out ClientState state))
                return false;

            lock (state.SyncRoot)
            {
                observation = state.LastObservation;
                return observation != null;
            }
        }

        private static ActionTimingDetectorOptions CreateOptions() => new(
            MaximumBurstGapMs: Math.Max(1, Properties.ACTION_TIMING_MAXIMUM_BURST_GAP_MS),
            MinimumBurstActions: Math.Max(3, Properties.ACTION_TIMING_MINIMUM_BURST_ACTIONS),
            AlertScore: Math.Max(0.1, Properties.ACTION_TIMING_ALERT_SCORE),
            ScoreDecayPerMinute: Math.Max(0, Properties.ACTION_TIMING_SCORE_DECAY_PER_MINUTE),
            RepeatedSignatureWindowMs: Math.Max(1_000, Properties.ACTION_TIMING_REPEATED_SIGNATURE_WINDOW_SECONDS * 1_000),
            AlertCooldownMs: Math.Max(1_000, Properties.ACTION_TIMING_ALERT_COOLDOWN_SECONDS * 1_000));

        private static long MonotonicMilliseconds() =>
            Stopwatch.GetTimestamp() * 1_000L / Stopwatch.Frequency;

        private sealed class ClientState
        {
            public ClientState(ActionTimingDetectorOptions options)
            {
                Detector = new ActionTimingDetector(options);
            }

            public object SyncRoot { get; } = new();
            public ActionTimingDetector Detector { get; }
            public ActionTimingObservation LastObservation { get; set; }
        }
    }
}
