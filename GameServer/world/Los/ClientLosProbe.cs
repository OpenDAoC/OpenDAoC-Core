using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Explicit diagnostic-only comparison with the legacy client. No result from this
    /// service is consumed by gameplay. Ordinary LoS checks never send client requests.
    /// </summary>
    public static class ClientLosProbe
    {
        private static readonly ConditionalWeakTable<GamePlayer, PlayerState> _players = new();

        public enum ProbeStatus { Completed, TimedOut, Cancelled }

        public sealed record Result(long ProbeId, ushort SourceObjectId, ushort TargetObjectId,
            bool ServerHasLineOfSight, bool? ClientHasLineOfSight, ProbeStatus Status, long ElapsedMilliseconds)
        {
            public bool? Matches => ClientHasLineOfSight.HasValue
                ? ServerHasLineOfSight == ClientHasLineOfSight.Value : null;
        }

        public static Session Begin(GamePlayer player)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (player.Client == null || player.Client.ClientState != GameClient.eClientState.Playing)
                throw new InvalidOperationException("A client LoS probe requires a connected in-game player.");
            if (player.Client.Account == null || player.Client.Account.PrivLevel < 3)
                throw new InvalidOperationException("Client LoS probes require an admin test character.");

            return Begin(player, (source, target) => SendRequest(player, source, target), () => Environment.TickCount64);
        }

        internal static Session Begin(GamePlayer player, Action<ushort, ushort> sendRequest, Func<long> clock)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(sendRequest);
            ArgumentNullException.ThrowIfNull(clock);
            PlayerState state = _players.GetValue(player, static _ => new PlayerState());
            lock (state.Gate)
            {
                if (state.Active != null)
                    throw new InvalidOperationException("This player already has an active client LoS probe session.");
                Session session = new(player, state, sendRequest, clock);
                state.Active = session;
                return session;
            }
        }

        public static bool IsActive(GamePlayer player)
        {
            if (player == null || !_players.TryGetValue(player, out PlayerState state))
                return false;
            lock (state.Gate)
                return state.Active != null;
        }

        public static bool TryHandleResponse(GamePlayer player, ushort sourceId, ushort targetId, bool visible)
        {
            if (player == null || !_players.TryGetValue(player, out PlayerState state))
                return false;
            lock (state.Gate)
                return state.Active?.Receive(sourceId, targetId, visible) == true;
        }

        private static void SendRequest(GamePlayer player, ushort source, ushort target)
        {
            // Identical to the old gameplay request format. The protocol has no nonce.
            using var packet = GameLoop.GetObjectForTick<GSTCPPacketOut>().Init(AbstractPacketLib.GetPacketCode(eServerPackets.CheckLOSRequest));
            packet.WriteShort(source);
            packet.WriteShort(target);
            packet.WriteShort(0);
            packet.WriteShort(0);
            player.Out.SendTCP(packet);
        }

        internal sealed class PlayerState
        {
            public readonly Lock Gate = new();
            // Retain pairs across sessions for this player object, so a late reply from
            // a disposed session cannot masquerade as a response in the next one.
            public readonly HashSet<uint> UsedPairs = new();
            public Session Active;
            public long NextProbeId;
        }

        public sealed class Session : IDisposable
        {
            private readonly GamePlayer _player;
            private readonly PlayerState _state;
            private readonly Action<ushort, ushort> _send;
            private readonly Func<long> _clock;
            private bool _disposed;
            private bool _pending;
            private long _probeId;
            private ushort _sourceId;
            private ushort _targetId;
            private bool _serverVisible;
            private long _started;
            private int _timeoutMs;
            private Result _result;

            internal Session(GamePlayer player, PlayerState state, Action<ushort, ushort> send, Func<long> clock)
            {
                _player = player;
                _state = state;
                _send = send;
                _clock = clock;
            }

            public long Request(GameObject source, GameObject target, int timeoutMs = 5000)
            {
                ArgumentNullException.ThrowIfNull(source);
                ArgumentNullException.ThrowIfNull(target);
                if (_player.CurrentRegion == null || !ReferenceEquals(source.CurrentRegion, _player.CurrentRegion) ||
                    !ReferenceEquals(target.CurrentRegion, _player.CurrentRegion) ||
                    source.ObjectState != GameObject.eObjectState.Active || target.ObjectState != GameObject.eObjectState.Active)
                    throw new ArgumentException("Probe endpoints must be active in the observing player's region.");

                return Request(source.ObjectID, target.ObjectID, ServerLineOfSight.HasLineOfSight(source, target), timeoutMs);
            }

            internal long Request(ushort sourceId, ushort targetId, bool serverVisible, int timeoutMs = 5000)
            {
                if (sourceId == 0 || targetId == 0)
                    throw new ArgumentException("Probe endpoints need nonzero object IDs.");
                if (timeoutMs <= 0 || timeoutMs > 60000)
                    throw new ArgumentOutOfRangeException(nameof(timeoutMs));
                lock (_state.Gate)
                {
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    Expire();
                    if (_pending)
                        throw new InvalidOperationException("Only one client LoS request may be outstanding.");
                    uint pair = ((uint)sourceId << 16) | targetId;
                    if (!_state.UsedPairs.Add(pair))
                        throw new InvalidOperationException("This object-ID pair has already been probed. Use fresh endpoints to distinguish late replies.");

                    _probeId = ++_state.NextProbeId;
                    _sourceId = sourceId;
                    _targetId = targetId;
                    _serverVisible = serverVisible;
                    _started = _clock();
                    _timeoutMs = timeoutMs;
                    _result = null;
                    _pending = true;
                    try
                    {
                        _send(sourceId, targetId);
                    }
                    catch
                    {
                        Complete(ProbeStatus.Cancelled, null);
                        throw;
                    }
                    return _probeId;
                }
            }

            public Result Poll()
            {
                lock (_state.Gate)
                {
                    Expire();
                    return _result;
                }
            }

            internal bool Receive(ushort sourceId, ushort targetId, bool visible)
            {
                // Caller holds the player's gate. Expiration happens before correlation.
                Expire();
                if (_disposed || !_pending || sourceId != _sourceId || targetId != _targetId)
                    return false;
                Complete(ProbeStatus.Completed, visible);
                return true;
            }

            private void Expire()
            {
                if (_pending && _clock() - _started >= _timeoutMs)
                    Complete(ProbeStatus.TimedOut, null);
            }

            private void Complete(ProbeStatus status, bool? clientVisible)
            {
                _result = new(_probeId, _sourceId, _targetId, _serverVisible, clientVisible, status, Math.Max(0, _clock() - _started));
                _pending = false;
            }

            public void Dispose()
            {
                lock (_state.Gate)
                {
                    if (_disposed)
                        return;
                    if (_pending)
                        Complete(ProbeStatus.Cancelled, null);
                    _disposed = true;
                    if (ReferenceEquals(_state.Active, this))
                        _state.Active = null;
                }
            }
        }
    }
}
