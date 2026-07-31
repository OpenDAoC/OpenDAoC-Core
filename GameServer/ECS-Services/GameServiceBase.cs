using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using DOL.Logging;
using DOL.GS.API;
using ECS.Debug;

namespace DOL.GS
{
    public abstract class GameServiceBase : IGameService
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        [ThreadStatic] private static Stack<List<PostedAction>> _spareLists;

        private List<PostedAction> _actions = new();
        private readonly Lock _lock = new();

        public int EntityCount; // Used for diagnostics.
        public string ServiceName { get; }

        protected GameServiceBase()
        {
            ServiceName = GetType().Name;
        }

        public void Post<TState>(
            Action<TState> action,
            TState state,
            string diagnosticName = null,
            [CallerFilePath] string callerFilePath = "",
            [CallerLineNumber] int callerLineNumber = 0)
        {
            // Posting across services is allowed, but can deadlock if the caller blocks on a Task.
            // Example: a Task continuation is posted to a different service while the original
            // service waits for it to complete. Since the target service cannot process posted
            // actions until it ticks, neither side can make progress.

            if (!ActionPool<TState>.Pool.TryTake(out var pooledAction))
                pooledAction = new();

            bool collectDiagnostics = Diagnostics.IsPerfCountersEnabled;
            ApiEndpointProfiler.ApiEndpointAttribution apiAttribution = ApiEndpointProfiler.CaptureCurrentAttribution();
            pooledAction.Init(
                this,
                action,
                state,
                collectDiagnostics ? CreateDiagnosticName(action, diagnosticName, callerFilePath, callerLineNumber) : null,
                collectDiagnostics && IsAsyncDelegate(action),
                collectDiagnostics || apiAttribution != null ? Stopwatch.GetTimestamp() : 0,
                apiAttribution);
            lock (_lock)
            {
                _actions.Add(pooledAction);
            }
        }

        public void ProcessPostedActions()
        {
            List<PostedAction> batch = TakeBatch();

            if (batch == null)
                return;

            try
            {
                foreach (PostedAction action in batch)
                    ProcessPostedActionInternal(action);
            }
            finally
            {
                ReturnList(batch);
            }
        }

        protected void ProcessPostedActionsParallel()
        {
            List<PostedAction> batch = TakeBatch();

            if (batch == null)
                return;

            try
            {
                GameLoop.ExecuteForEach(batch, batch.Count, ProcessPostedActionInternal);
            }
            finally
            {
                ReturnList(batch);
            }
        }

        private List<PostedAction> TakeBatch()
        {
            lock (_lock)
            {
                if (_actions.Count == 0)
                    return null;

                List<PostedAction> batch = _actions;
                _actions = RentList();
                return batch;
            }
        }

        private static List<PostedAction> RentList()
        {
            var stack = _spareLists ??= new();
            return stack.Count > 0 ? stack.Pop() : new();
        }

        private static void ReturnList(List<PostedAction> list)
        {
            list.Clear();
            (_spareLists ??= new()).Push(list);
        }

        private static void ProcessPostedActionInternal(PostedAction action)
        {
            bool collectDiagnostics = Diagnostics.IsPerfCountersEnabled && action.HasDiagnostics;
            bool collectApiCost = action.ApiAttribution != null;
            Stopwatch stopwatch = collectDiagnostics || collectApiCost ? Stopwatch.StartNew() : null;
            double queueElapsedMs = collectDiagnostics || collectApiCost ? action.GetQueueElapsedMilliseconds() : 0;

            try
            {
                using (ApiEndpointProfiler.RestoreAttribution(action.ApiAttribution))
                    action.Invoke();
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Error executing posted action in {action.Service.ServiceName}", e);
            }
            finally
            {
                try
                {
                    if (collectDiagnostics)
                    {
                        stopwatch.Stop();
                        Diagnostics.RecordPostedAction(
                            action.Service.ServiceName,
                            action.DiagnosticName,
                            stopwatch.Elapsed.TotalMilliseconds,
                            queueElapsedMs,
                            action.IsAsyncDelegate);
                    }

                    if (collectApiCost)
                    {
                        stopwatch.Stop();
                        ApiEndpointProfiler.RecordGameServiceWork(
                            action.ApiAttribution,
                            action.Service.ServiceName,
                            stopwatch.Elapsed.TotalMilliseconds,
                            queueElapsedMs);
                    }
                }
                finally
                {
                    action.ReturnToPool();
                }
            }
        }

        public virtual void BeginTick() { }
        public virtual void Tick() { }
        public virtual void EndTick() { }

        private static class ActionPool<TState>
        {
            public static ConcurrentBag<PostedAction<TState>> Pool { get; } = new();
        }

        private static string CreateDiagnosticName(Delegate action, string diagnosticName, string callerFilePath, int callerLineNumber)
        {
            if (!string.IsNullOrWhiteSpace(diagnosticName))
                return diagnosticName;

            if (!string.IsNullOrWhiteSpace(callerFilePath))
                return $"{Path.GetFileName(callerFilePath)}:{callerLineNumber}";

            MethodInfo method = action.Method;
            string declaringType = method.DeclaringType?.Name ?? "<unknown>";
            return $"{declaringType}.{method.Name}";
        }

        private static bool IsAsyncDelegate(Delegate action)
        {
            return action.Method.GetCustomAttribute<AsyncStateMachineAttribute>() != null;
        }

        private abstract class PostedAction
        {
            public GameServiceBase Service { get; protected set; }
            public abstract void Invoke();
            public abstract void ReturnToPool();

            protected long _postedTimestamp;
            public bool HasDiagnostics => _postedTimestamp != 0;
            public string DiagnosticName { get; protected set; }
            public bool IsAsyncDelegate { get; protected set; }
            public ApiEndpointProfiler.ApiEndpointAttribution ApiAttribution { get; protected set; }

            public double GetQueueElapsedMilliseconds()
            {
                return (Stopwatch.GetTimestamp() - _postedTimestamp) * 1000.0 / Stopwatch.Frequency;
            }
        }

        private sealed class PostedAction<TState> : PostedAction
        {
            private Action<TState> _action;
            private TState _state;

            public void Init(
                GameServiceBase service,
                Action<TState> action,
                TState state,
                string diagnosticName,
                bool isAsyncDelegate,
                long postedTimestamp,
                ApiEndpointProfiler.ApiEndpointAttribution apiAttribution)
            {
                Service = service;
                _action = action;
                _state = state;
                DiagnosticName = diagnosticName;
                IsAsyncDelegate = isAsyncDelegate;
                _postedTimestamp = postedTimestamp;
            }

            public override void Invoke()
            {
                _action(_state);
            }

            public override void ReturnToPool()
            {
                Service = null;
                _action = null;
                _state = default;
                ActionPool<TState>.Pool.Add(this);
                DiagnosticName = null;
                IsAsyncDelegate = false;
                _postedTimestamp = 0;
                ApiAttribution = null;
            }
        }
    }

    public interface IGameService
    {
        string ServiceName { get; }

        void Post<TState>(
            Action<TState> action,
            TState state,
            string diagnosticName = null,
            [CallerFilePath] string callerFilePath = "",
            [CallerLineNumber] int callerLineNumber = 0);

        void ProcessPostedActions();

        void BeginTick() { }
        void Tick() { }
        void EndTick() { }
    }
}
