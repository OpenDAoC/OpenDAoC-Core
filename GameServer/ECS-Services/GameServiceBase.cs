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

        public int EntityCount; // Used for diagnostics.
        private readonly ConcurrentBag<PostedAction> _actionPool = new();
        private readonly ConcurrentQueue<PostedAction> _actions = new();
        private readonly List<PostedAction> _work = new();
        private bool _hasActions;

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

            if (!_actionPool.TryTake(out PostedAction pooledAction))
                pooledAction = new();

            bool collectDiagnostics = Diagnostics.IsPerfCountersEnabled;
            ApiEndpointProfiler.ApiEndpointAttribution apiAttribution = ApiEndpointProfiler.CaptureCurrentAttribution();
            pooledAction.Init(
                this,
                action,
                state,
                Invoker<TState>.Invoke,
                collectDiagnostics ? CreateDiagnosticName(action, diagnosticName, callerFilePath, callerLineNumber) : null,
                collectDiagnostics && IsAsyncDelegate(action),
                collectDiagnostics || apiAttribution != null ? Stopwatch.GetTimestamp() : 0,
                apiAttribution);
            _actions.Enqueue(pooledAction);
            Volatile.Write(ref _hasActions, true);
        }

        public void ProcessPostedActions()
        {
            if (!Interlocked.Exchange(ref _hasActions, false))
                return;

            while (_actions.TryDequeue(out PostedAction action))
                ProcessPostedActionInternal(action);
        }

        protected void ProcessPostedActionsParallel()
        {
            if (!Interlocked.Exchange(ref _hasActions, false))
                return;

            while (_actions.TryDequeue(out PostedAction action))
                _work.Add(action);

            if (_work.Count <= 0)
                return;

            GameLoop.ExecuteForEach(_work, _work.Count, ProcessPostedActionInternal);
            _work.Clear();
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

                GameServiceBase service = action.Service;
                action.Reset();
                service._actionPool.Add(action);
            }
        }

        public virtual void BeginTick() { }
        public virtual void Tick() { }
        public virtual void EndTick() { }

        private static class Invoker<T>
        {
            public static readonly Action<object, object> Invoke = static (action, state) => ((Action<T>) action)((T) state);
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

        private sealed class PostedAction
        {
            private object _action;
            private object _state;
            private Action<object, object> _invoker;
            private long _postedTimestamp;

            public GameServiceBase Service { get; private set; }
            public string DiagnosticName { get; private set; }
            public bool IsAsyncDelegate { get; private set; }
            public ApiEndpointProfiler.ApiEndpointAttribution ApiAttribution { get; private set; }

            public void Init<TState>(
                GameServiceBase service,
                object action,
                TState state,
                Action<object, object> invoker,
                string diagnosticName,
                bool isAsyncDelegate,
                long postedTimestamp,
                ApiEndpointProfiler.ApiEndpointAttribution apiAttribution)
            {
                Service = service;
                _action = action;
                _state = state;
                _invoker = invoker;
                DiagnosticName = diagnosticName;
                IsAsyncDelegate = isAsyncDelegate;
                _postedTimestamp = postedTimestamp;
                ApiAttribution = apiAttribution;
            }

            public void Invoke()
            {
                _invoker(_action, _state);
            }

            public double GetQueueElapsedMilliseconds()
            {
                return (Stopwatch.GetTimestamp() - _postedTimestamp) * 1000.0 / Stopwatch.Frequency;
            }

            public bool HasDiagnostics => _postedTimestamp != 0;

            public void Reset()
            {
                Service = null;
                _action = null;
                _state = null;
                _invoker = null;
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
