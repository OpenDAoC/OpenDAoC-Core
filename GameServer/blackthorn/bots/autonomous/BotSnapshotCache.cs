using System;
using System.Collections.Generic;

namespace DOL.GS.Bots
{
    /// <summary>Shares one in-progress computation per key without holding a global lock during work.</summary>
    internal sealed class BotSnapshotCache<TKey, TValue>
    {
        private readonly int _milliseconds;
        private readonly Dictionary<TKey, (long At, Lazy<TValue> Value)> _entries = new();
        private readonly List<TKey> _expired = new();

        internal BotSnapshotCache(int milliseconds) => _milliseconds = milliseconds;

        private bool IsStale(long at, long now) => now < at || now - at >= _milliseconds;

        // Keep closure allocation in the miss path; putting the lambda in
        // GetOrCreate would lift its state parameters even on cache hits.
        private static Lazy<TValue> Pending<TState>(TState state, Func<TState, TValue> create)
        {
            // Do not let a completed Lazy keep its input state alive for the lifetime of the cache
            // entry. Scan inputs include the viewer GamePlayer; ranked inputs include a snapshot list.
            PendingState<TState> pending = new(state, create);
            return new(pending.Run);
        }

        private sealed class PendingState<TState>
        {
            private TState _state;
            private Func<TState, TValue> _create;

            internal PendingState(TState state, Func<TState, TValue> create)
            {
                _state = state;
                _create = create;
            }

            internal TValue Run()
            {
                try { return _create(_state); }
                finally
                {
                    // Lazy invokes this once, including when the factory throws. Releasing both
                    // fields prevents an idle cache entry from retaining the request graph.
                    _state = default;
                    _create = null;
                }
            }
        }

        internal TValue GetOrCreate<TState>(TKey key, long now, TState state, Func<TState, TValue> create)
        {
            Lazy<TValue> value;
            lock (_entries)
            {
                if (!_entries.TryGetValue(key, out var entry) || IsStale(entry.At, now))
                {
                    foreach (var pair in _entries)
                        if (IsStale(pair.Value.At, now)) _expired.Add(pair.Key);
                    foreach (TKey expired in _expired) _entries.Remove(expired);
                    _expired.Clear();
                    entry = (now, Pending(state, create));
                    _entries[key] = entry;
                }
                value = entry.Value;
            }

            try { return value.Value; }
            catch
            {
                // Failed snapshots may be retried. An old waiter must not remove a
                // replacement created after expiry or an explicit cache clear.
                lock (_entries)
                    if (_entries.TryGetValue(key, out var entry) && ReferenceEquals(entry.Value, value))
                        _entries.Remove(key);
                throw;
            }
        }

        internal void Clear()
        {
            lock (_entries)
            {
                _entries.Clear();
                _expired.Clear();
            }
        }
    }
}
