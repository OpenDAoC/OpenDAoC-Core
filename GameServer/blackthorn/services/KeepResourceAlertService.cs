using DOL.GS.Keeps;
using DOL.GS.ServerProperties;
using System.Collections.Generic;

namespace DOL.GS
{
    public static class KeepResourceAlertService
    {
        private static readonly object _lock = new();
        private static readonly Dictionary<AbstractGameKeep, AlertState> _states = new();

        private sealed class AlertState
        {
            public readonly HashSet<GameKeepGuard> Waiting = new();
            public int RespawnedSinceLastMessage;
            public long LastAlertTime;
        }

        public static void ReportWaiting(GameKeepGuard guard, AbstractGameKeep keep)
        {
            if (guard == null || keep == null)
                return;

            string message = null;

            lock (_lock)
            {
                if (!_states.TryGetValue(keep, out AlertState state))
                {
                    state = new AlertState();
                    _states[keep] = state;
                }

                Prune(keep, state);
                bool wasEmpty = state.Waiting.Count == 0;

                if (wasEmpty)
                    state.RespawnedSinceLastMessage = 0;

                state.Waiting.Add(guard);
                long now = GameLoop.GameLoopTime;
                int waiting = state.Waiting.Count;
                int respawned = state.RespawnedSinceLastMessage;

                if (respawned > 0)
                {
                    state.LastAlertTime = now;
                    state.RespawnedSinceLastMessage = 0;
                    message = $"{keep.Name}: {respawned} guard(s) respawned, then resources ran out again. {waiting} waiting{FormatCount(CountDown(keep, state), ", {0} more down")}.";
                }
                else if (wasEmpty)
                {
                    state.LastAlertTime = now;
                    message = $"{keep.Name} is out of resources. {waiting} guard(s) are waiting to respawn{FormatCount(CountDown(keep, state), ", {0} more are down")}.";
                }
                else if (Properties.KEEP_RESOURCE_ALERT_INTERVAL > 0 && now - state.LastAlertTime >= Properties.KEEP_RESOURCE_ALERT_INTERVAL * 60000L)
                {
                    state.LastAlertTime = now;
                    message = $"{keep.Name} is still out of resources. {waiting} guard(s) waiting{FormatCount(CountDown(keep, state), ", {0} more down")}.";
                }
            }

            if (message != null)
                KeepGuildMgr.SendMessageToGuild(message, keep.Guild);
        }

        public static void ReportRespawned(GameKeepGuard guard, AbstractGameKeep keep)
        {
            if (guard == null || keep == null)
                return;

            int respawned;
            int down;

            lock (_lock)
            {
                if (!_states.TryGetValue(keep, out AlertState state))
                    return;

                bool removed = state.Waiting.Remove(guard);
                Prune(keep, state);

                if (removed)
                    state.RespawnedSinceLastMessage++;

                if (state.Waiting.Count > 0)
                    return;

                _states.Remove(keep);

                if (!removed)
                    return;

                respawned = state.RespawnedSinceLastMessage;
                down = CountDown(keep, state);
            }

            int available = FrontierResourceStore.GetAvailable(keep, keep.Realm);
            KeepGuildMgr.SendMessageToGuild($"{keep.Name}: {respawned} waiting guard(s) respawned. {available} resource(s) left{FormatCount(down, "; {0} guard(s) still down will each need 1")}.", keep.Guild);
        }

        private static void Prune(AbstractGameKeep keep, AlertState state)
        {
            state.Waiting.RemoveWhere(guard => guard.Component?.Keep != keep || guard.ObjectState == GameObject.eObjectState.Active || !guard.IsRespawning);
        }

        private static int CountDown(AbstractGameKeep keep, AlertState state)
        {
            int count = 0;

            foreach (GameKeepGuard guard in keep.Guards.Values)
            {
                if (guard.IsResourceRespawnExempt || state.Waiting.Contains(guard))
                    continue;

                if (!guard.IsAlive && guard.ObjectState != GameObject.eObjectState.Active && guard.IsRespawning)
                    count++;
            }

            return count;
        }

        private static string FormatCount(int count, string format)
        {
            return count > 0 ? string.Format(format, count) : string.Empty;
        }
    }
}
