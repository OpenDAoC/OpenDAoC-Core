using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Where a party's time goes (fighting, pulling, waiting, resting, travelling...), added up once a
    /// tick: what to make faster to kill more a minute. Since the server started; read by GM commands
    /// from other threads, so it locks.
    /// </summary>
    public sealed class TimeLog
    {
        private readonly object _lock = new();
        private readonly Dictionary<string, long> _milliseconds = new();
        private long _last = -1;

        /// <summary>Counts the time since the last call to <paramref name="what"/>.</summary>
        public void Add(string what, long now)
        {
            lock (_lock)
            {
                // A long gap (paused, or the first call) isn't counted: at most a second at a time.
                long elapsed = _last < 0 ? 0 : Math.Clamp(now - _last, 0, 1000);
                _last = now;
                if (elapsed > 0)
                    _milliseconds[what] = _milliseconds.GetValueOrDefault(what) + elapsed;
            }
        }

        public Dictionary<string, long> Snapshot()
        {
            lock (_lock)
                return new Dictionary<string, long>(_milliseconds);
        }

        /// <summary>"fighting 41%, pulling 12%, ...", largest first.</summary>
        public static string Describe(Dictionary<string, long> times, int top = 8)
        {
            long total = times.Values.Sum();
            if (total <= 0)
                return "nothing yet";
            return string.Join(", ", times.OrderByDescending(entry => entry.Value).Take(top)
                .Select(entry => $"{entry.Key} {entry.Value * 100.0 / total:0}%"));
        }
    }
}
