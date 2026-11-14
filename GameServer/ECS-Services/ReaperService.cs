using System;
using System.Reflection;
using System.Threading;
using DOL.Logging;
using ECS.Debug;

namespace DOL.GS
{
    public sealed class ReaperService : GameServiceBase
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private ServiceObjectView<LivingBeingKilled> _view;

        public static ReaperService Instance { get; }

        static ReaperService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            ProcessPostedActionsParallel();

            try
            {
                _view = ServiceObjectStore.UpdateAndGetView<LivingBeingKilled>(GameLoop.GameLoopTime);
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

        private static void TickInternal(LivingBeingKilled livingBeingKilled)
        {
            try
            {
                if (Diagnostics.CheckServiceObjectCount)
                    Interlocked.Increment(ref Instance.EntityCount);

                TickMonitor monitor = new();
                // Per kind of death: the service ran 8-10 ms every second or two with no single death long enough
                // to be reported, so show which deaths cost what (count, total, max).
                long started = Diagnostics.BeginPerfCounter();
                livingBeingKilled.Killed.ProcessDeath(livingBeingKilled.Killer);
                Diagnostics.EndPerfCounter(livingBeingKilled.Killed is GamePlayer ? "Reaper.PlayerDeath" : "Reaper.NpcDeath", started);

                if (monitor.IsLongTick(out long elapsedMs))
                {
                    Diagnostics.RecordLongOperation("reaper", livingBeingKilled.Killed?.GetType().Name, elapsedMs, livingBeingKilled.ToString());

                    if (log.IsWarnEnabled)
                        log.Warn($"Long {Instance.ServiceName}.{nameof(Tick)} for {livingBeingKilled} Time: {elapsedMs}ms");
                }
            }
            catch (Exception e)
            {
                GameServiceUtils.HandleServiceException(e, Instance.ServiceName, livingBeingKilled, livingBeingKilled.Killed);
            }
            finally
            {
                if (livingBeingKilled != null)
                {
                    // Removal from the service array is deferred until the next update. Clear the
                    // object graph now so the array's tail slot cannot retain a player/NPC and killer
                    // for another tick (or indefinitely if the service stops before its next update).
                    try
                    {
                        livingBeingKilled.ServiceObjectId.Unregister();
                    }
                    finally
                    {
                        try
                        {
                            livingBeingKilled.Killed?.OnReaperServiceHandlingComplete();
                        }
                        finally
                        {
                            livingBeingKilled.ReleaseReferences();
                        }
                    }
                }
            }
        }

        public static void KillLiving(GameLiving killed, GameObject killer)
        {
            LivingBeingKilled.Create(killed, killer);
        }
    }

    // Temporary objects to be added to `ServiceObjectStore` and consumed by `ReaperService`, representing a living object being killed and waiting to be processed.
    public class LivingBeingKilled : IServiceObject<LivingBeingKilled>
    {
        public ServiceObjectId ServiceObjectId { get; }
        public GameLiving Killed { get; private set; }
        public GameObject Killer { get; private set; }

        private LivingBeingKilled(GameLiving killed, GameObject killer)
        {
            ServiceObjectId = ServiceObjectFactory.CreateId(this);
            Initialize(killed, killer);
        }

        public static void Create(GameLiving killed, GameObject killer)
        {
            LivingBeingKilled livingBeingKilled = new(killed, killer);
            livingBeingKilled.ServiceObjectId.Register();
        }

        private void Initialize(GameLiving killed, GameObject killer)
        {
            Killed = killed;
            Killer = killer;
        }

        internal void ReleaseReferences()
        {
            Killed = null;
            Killer = null;
        }

        public override string ToString()
        {
            return $"(Killed: {Killed}) (Killer: {Killer})";
        }
    }
}
