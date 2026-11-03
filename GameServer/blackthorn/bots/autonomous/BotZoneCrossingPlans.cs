using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace DOL.GS.Bots
{
    /// <summary>A party can straddle several zones; each side must retain its own pending request.</summary>
    internal sealed class BotZoneCrossingPlans
    {
        // A party normally needs only a few route plans. Keep a bounded history so
        // visiting many zones/components cannot retain every completed plan forever.
        private const int MaxCompletedPlans = 128;
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(BotZoneCrossingPlans));
        private sealed class Plan
        {
            internal Vector3 Goal;
            internal long Revision;
            internal long LastUsed;
            internal bool HasResult;
            internal BotZoneNavigation.CrossingResult Result;
            internal long RetryAt;
            internal Task<BotZoneNavigation.CrossingResult> Task;
            internal CancellationTokenSource Cancellation;

            internal void Cancel()
            {
                Cancellation?.Cancel();
                Cancellation?.Dispose();
                // Observe a fault even when a superseded request no longer has a caller.
                if (Task != null)
                    _ = Task.ContinueWith(static completed => { _ = completed.Exception; }, CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        private readonly Dictionary<(Zone Zone, ulong Component), Plan> _plans = new();
        private readonly Func<Zone, Vector3, Vector3, IPathfindingMgr, CancellationToken, Task<BotZoneNavigation.CrossingResult>> _search;

        internal BotZoneCrossingPlans() : this(BotZoneNavigation.FindCrossingRequest) { }
        internal BotZoneCrossingPlans(Func<Zone, Vector3, Vector3, IPathfindingMgr, CancellationToken, Task<BotZoneNavigation.CrossingResult>> search) => _search = search;

        internal bool IsPending(Zone zone)
        {
            foreach (var pair in _plans)
                if (pair.Key.Zone == zone && pair.Value.Task is { IsCompleted: false })
                    return true;
            return false;
        }

        internal void Clear()
        {
            foreach (Plan plan in _plans.Values)
                plan.Cancel();
            _plans.Clear();
        }

        internal bool TryGet(Zone zone, Vector3 position, Vector3 goal, IPathfindingMgr pathing, long now, bool background, out BotZoneNavigation.Portal crossing)
        {
            long revision = pathing.GetNavigationRevision(zone);
            pathing.TryGetConnectivityComponent(zone, position, out ulong component, out _);
            var key = (zone, component);
            if (!_plans.TryGetValue(key, out Plan plan) || plan.Goal != goal || plan.Revision != revision)
            {
                plan?.Cancel();
                plan = new Plan { Goal = goal, Revision = revision, LastUsed = now };
                _plans[key] = plan;
                TrimCompletedPlans(key);
            }
            else
                plan.LastUsed = now;
            if (plan.Task != null)
            {
                if (!plan.Task.IsCompleted)
                {
                    crossing = default;
                    return false;
                }
                plan.Result = plan.Task.IsCompletedSuccessfully ? plan.Task.Result : default;
                if (plan.Task.Exception != null)
                    Log.Warn($"Zone route search failed in zone {zone.ID}", plan.Task.Exception.GetBaseException());
                plan.Task = null;
                plan.Cancellation?.Dispose();
                plan.Cancellation = null;
                plan.HasResult = true;
                plan.RetryAt = now + 5000;
            }
            if (plan.HasResult && (plan.Result.Found || now < plan.RetryAt))
            {
                crossing = plan.Result.Crossing;
                return plan.Result.Found;
            }
            if (background)
            {
                plan.Cancellation = new CancellationTokenSource();
                plan.Task = _search(zone, position, goal, pathing, plan.Cancellation.Token);
                crossing = default;
                return false;
            }
            bool found = BotZoneNavigation.TryFindCrossing(zone, position, goal, pathing, out crossing);
            plan.Result = new BotZoneNavigation.CrossingResult(found, crossing);
            plan.HasResult = true;
            plan.RetryAt = now + 5000;
            return found;
        }

        private void TrimCompletedPlans((Zone Zone, ulong Component) currentKey)
        {
            while (_plans.Count > MaxCompletedPlans)
            {
                (Zone Zone, ulong Component) oldestKey = default;
                Plan oldest = null;
                foreach (var pair in _plans)
                {
                    if (pair.Key.Equals(currentKey)
                        || (pair.Value.Task != null && !pair.Value.Task.IsCompleted))
                        continue;
                    if (oldest == null || pair.Value.LastUsed < oldest.LastUsed)
                    {
                        oldestKey = pair.Key;
                        oldest = pair.Value;
                    }
                }

                if (oldest == null)
                    return;

                oldest.Cancel();
                _plans.Remove(oldestKey);
            }
        }
    }
}
