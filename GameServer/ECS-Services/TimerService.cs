using System;
using System.Reflection;
using System.Threading;
using DOL.Logging;
using ECS.Debug;

namespace DOL.GS
{
    public sealed class TimerService : GameServiceBase
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private ServiceObjectView<ECSGameTimer> _view;

        public static TimerService Instance { get; }

        static TimerService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            ProcessPostedActionsParallel();

            try
            {
                _view = ServiceObjectStore.UpdateAndGetView<ECSGameTimer>(GameLoop.GameLoopTime);
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"{nameof(ServiceObjectStore.UpdateAndGetView)} failed. Skipping this tick.", e);

                return;
            }

            GameLoop.ExecuteView(_view, TickInternal);

            if (Diagnostics.CheckServiceObjectCount)
                Diagnostics.PrintServiceObjectCount(ServiceName, ref EntityCount, _view.TotalValidCount);
        }

        private static void TickInternal(ECSGameTimer timer)
        {
            try
            {
                if (Diagnostics.CheckServiceObjectCount)
                    Interlocked.Increment(ref Instance.EntityCount);

                // A timer callback commonly closes over its owner. Delete the owner before
                // the next timer tick so the callback cannot keep a disconnected player (or
                // bot) rooted until its normal interval/expiry.
                // Respawn timers opt out: a dead NPC stays Deleted while it waits to respawn.
                if (!timer.RunsWhileOwnerDeleted && timer.Owner?.ObjectState is GameObject.eObjectState.Deleted)
                {
                    timer.Stop();
                    return;
                }

                if (!GameServiceUtils.ShouldTick(timer.NextTick))
                    return;

                TickMonitor monitor = new();
                timer.Tick();

                if (monitor.IsLongTick(out long elapsedMs))
                {
                    string callback = $"{timer.CallbackInfo?.DeclaringType}:{timer.CallbackInfo?.Name}";
                    Diagnostics.RecordLongOperation("timer", callback, elapsedMs, timer.Owner?.Name);

                    if (log.IsWarnEnabled)
                        log.Warn($"Long {Instance.ServiceName}.{nameof(Tick)} for Timer Callback: {callback}  Owner: {timer.Owner?.Name} Time: {elapsedMs}ms");
                }
            }
            catch (Exception e)
            {
                GameServiceUtils.HandleServiceException(e, Instance.ServiceName, timer, timer.Owner);
            }
        }
    }

    public class ECSGameTimer : IShardedServiceObject<ECSGameTimer>
    {
        public delegate int ECSTimerCallback(ECSGameTimer timer);

        public GameObject Owner { get; }
        public ServiceObjectId ServiceObjectId { get; }
        public ECSTimerCallback Callback { private get; set; }
        public int Interval { get; set; }
        public long NextTick
        {
            get => ServiceObjectId.NextTickMs;
            private set => ServiceObjectId.NextTickMs = value;
        }
        public bool IsAlive { get; private set; }
        /// <summary>Keep ticking while the owner is Deleted (respawn timers of dead objects).</summary>
        public bool RunsWhileOwnerDeleted { get; init; }
        public int TimeUntilElapsed => (int) (NextTick - GameLoop.GameLoopTime);
        public MethodInfo CallbackInfo => Callback?.GetMethodInfo();

        public ECSGameTimer(GameObject timerOwner)
        {
            Owner = timerOwner;
            ServiceObjectId = ServiceObjectFactory.CreateId(this);
        }

        public ECSGameTimer(GameObject timerOwner, ECSTimerCallback callback) : this(timerOwner)
        {
            Callback = callback;
        }

        public ECSGameTimer(GameObject timerOwner, ECSTimerCallback callback, int interval) : this(timerOwner, callback)
        {
            Interval = interval;
            Start(interval);
        }

        public void Start()
        {
            // Use half-second intervals by default.
            Start(Interval <= 0 ? 500 : Interval);
        }

        public void Start(int interval)
        {
            Interval = interval;
            NextTick = GameLoop.GameLoopTime + interval;

            if (ServiceObjectId.Register())
                IsAlive = true;
        }

        public void Stop()
        {
            if (ServiceObjectId.Unregister())
                IsAlive = false;
        }

        public void Tick()
        {
            if (Callback != null)
                Interval = Callback.Invoke(this);

            // A callback that stopped its own timer (without restarting it) is done, whatever it returned.
            // Rescheduling would re-add the timer and cancel the pending removal.
            if (Interval <= 0 || !IsAlive)
            {
                Stop();
                return;
            }

            NextTick += Interval;
        }

        public PropertyCollection Properties
        {
            get
            {
                if (field == null)
                {
                    lock (this)
                    {
                        field ??= new();
                    }
                }

                return field;
            }
        }
    }

    public abstract class ECSGameTimerWrapperBase : ECSGameTimer
    {
        public ECSGameTimerWrapperBase(GameObject owner) : base(owner)
        {
            Callback = new ECSTimerCallback(OnTick);
        }

        protected abstract int OnTick(ECSGameTimer timer);
    }
}
