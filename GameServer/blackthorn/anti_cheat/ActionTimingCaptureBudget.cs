using System;
using System.Collections.Generic;

namespace DOL.GS.AntiCheat
{
    /// <summary>Shared across characters and connections; restored from today's capture headers at startup.</summary>
    public sealed class ActionTimingCaptureBudget
    {
        public const int DailyCaptureLimit = 8;
        private readonly object _sync = new();
        private readonly Dictionary<string, AccountBudget> _accounts = new(StringComparer.OrdinalIgnoreCase);
        private DateTime _day;

        public ActionTimingCaptureBudget(DateTime day, IEnumerable<KeyValuePair<string, string>> existing)
        {
            _day = day.Date;
            foreach (var entry in existing)
            {
                if (!_accounts.TryGetValue(entry.Key, out var budget))
                    _accounts.Add(entry.Key, budget = new AccountBudget());
                // Count every persisted capture, even historical duplicates.
                budget.Count++;
                budget.Patterns.Add(entry.Value);
            }
        }

        private sealed class AccountBudget
        {
            public int Count;
            public HashSet<string> Patterns { get; } = new(StringComparer.Ordinal);
        }

        public bool TryReserve(string account, string pattern, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(account)) return false;
            lock (_sync)
            {
                if (now.Date < _day) return false;
                if (now.Date > _day) { _accounts.Clear(); _day = now.Date; }
                if (!_accounts.TryGetValue(account, out var budget))
                {
                    if (_accounts.Count >= 100_000) return false;
                    _accounts.Add(account, budget = new AccountBudget());
                }
                if (budget.Count >= DailyCaptureLimit || budget.Patterns.Contains(pattern)) return false;
                budget.Count++;
                budget.Patterns.Add(pattern);
                return true;
            }
        }
    }
}
