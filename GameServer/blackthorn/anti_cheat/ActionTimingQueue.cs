using System.Collections.Concurrent;
using System.Threading;

namespace DOL.GS.AntiCheat
{
    /// <summary>Caps memory during database outages. Drops are counted, never blocked on a gameplay thread.</summary>
    public sealed class ActionTimingQueue<T>
    {
        private readonly ConcurrentQueue<T> _queue = new();
        private readonly int _capacity;
        private int _count;
        private long _dropped;
        public ActionTimingQueue(int capacity = 50_000) => _capacity = capacity;
        public bool IsEmpty => _queue.IsEmpty;
        public long Dropped => Interlocked.Read(ref _dropped);
        public bool Enqueue(T value)
        {
            if (Interlocked.Increment(ref _count) > _capacity)
            {
                Interlocked.Decrement(ref _count);
                Interlocked.Increment(ref _dropped);
                return false;
            }
            _queue.Enqueue(value);
            return true;
        }
        public bool TryDequeue(out T value)
        {
            if (!_queue.TryDequeue(out value)) return false;
            Interlocked.Decrement(ref _count);
            return true;
        }
    }
}
