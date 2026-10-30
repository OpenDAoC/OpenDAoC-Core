using System;
using System.Collections.Generic;

namespace DOL.GS.Bots
{
    /// <summary>
    /// A party's kills over the last half hour, for its kills per minute. Every member that shares a
    /// kill is told of it one after another; the monster is counted once. Monsters die on the reaper's
    /// workers, so it locks.
    /// </summary>
    public sealed class KillRate
    {
        /// <summary>The average is over this window, or over the time tracked when shorter.</summary>
        public const int WindowMilliseconds = 30 * 60_000;

        private readonly object _lock = new();
        private readonly Queue<long> _kills = new();
        private readonly long _since;
        private object _lastEnemy;

        public KillRate(long now)
        {
            _since = now;
        }

        /// <summary>Monsters killed since tracking began (this server run).</summary>
        public int Total { get; private set; }

        /// <summary>Counts a kill; false when it is one already counted (another member of the group).</summary>
        public bool Note(object enemy, long now)
        {
            lock (_lock)
            {
                // The rest of the group hears of the same kill straight after.
                if (ReferenceEquals(enemy, _lastEnemy))
                    return false;
                _lastEnemy = enemy;
                _kills.Enqueue(now);
                Total++;
                Trim(now);
                return true;
            }
        }

        /// <summary>How long kills have been tracked, up to the window.</summary>
        public long TrackedMilliseconds(long now) => Math.Clamp(now - _since, 0, WindowMilliseconds);

        /// <summary>Kills in the window.</summary>
        public int Recent(long now)
        {
            lock (_lock)
            {
                Trim(now);
                return _kills.Count;
            }
        }

        /// <summary>Average kills a minute over the window (or the time tracked when shorter).</summary>
        public double PerMinute(long now)
        {
            long tracked = TrackedMilliseconds(now);
            return tracked <= 0 ? 0 : Recent(now) / (tracked / 60_000.0);
        }

        private void Trim(long now)
        {
            while (_kills.Count > 0 && now - _kills.Peek() > WindowMilliseconds)
                _kills.Dequeue();
        }
    }
}
