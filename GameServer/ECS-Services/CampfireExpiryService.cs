using System.Collections.Generic;
using System.Threading;
using DOL.Logging;
using ECS.Debug;

namespace DOL.GS
{
    /// <summary>
    /// Shared expiry service for all temporary campfires.
    /// </summary>
    public sealed class CampfireExpiryService : GameServiceBase
    {
        private static readonly Logger log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly List<CampfireWorldObject> _campfires = new();
        private readonly List<CampfireWorldObject> _activeCampfiresBuffer = new();
        private readonly List<CampfireWorldObject> _expiredCampfiresBuffer = new();
        private readonly Lock _campfireLock = new();
        private long _nextSweepTick;

        public static CampfireExpiryService Instance { get; }

        static CampfireExpiryService()
        {
            Instance = new();
        }

        public void Register(CampfireWorldObject campfire)
        {
            if (campfire == null)
                return;

            lock (_campfireLock)
            {
                if (!_campfires.Contains(campfire))
                    _campfires.Add(campfire);
            }
        }

        public void Unregister(CampfireWorldObject campfire)
        {
            if (campfire == null)
                return;

            lock (_campfireLock)
            {
                _campfires.Remove(campfire);
            }
        }

        public override void Tick()
        {
            if (!GameServiceUtils.ShouldTick(_nextSweepTick))
                return;

            _nextSweepTick = GameLoop.GameLoopTime + 1000;

            try
            {
                TickMonitor monitor = new();
                SweepExpiredCampfires();

                if (monitor.IsLongTick(out long elapsedMs))
                {
                    Diagnostics.RecordLongOperation("campfire-expiry", ServiceName, elapsedMs, $"Campfires={EntityCount}");

                    if (log.IsWarnEnabled)
                        log.Warn($"Long {ServiceName}.{nameof(Tick)} Time: {elapsedMs}ms");
                }
            }
            catch (System.Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"{ServiceName}.{nameof(Tick)} failed.", e);
            }
        }

        private void SweepExpiredCampfires()
        {
            long now = GameLoop.GameLoopTime;
            _expiredCampfiresBuffer.Clear();
            _activeCampfiresBuffer.Clear();

            lock (_campfireLock)
            {
                EntityCount = _campfires.Count;

                for (int i = _campfires.Count - 1; i >= 0; i--)
                {
                    CampfireWorldObject campfire = _campfires[i];

                    if (campfire == null || campfire.ObjectState != GameObject.eObjectState.Active)
                    {
                        _campfires.RemoveAt(i);
                        continue;
                    }

                    if (campfire.ExpireTick <= now)
                    {
                        _campfires.RemoveAt(i);
                        _expiredCampfiresBuffer.Add(campfire);
                        continue;
                    }

                    _activeCampfiresBuffer.Add(campfire);
                }
            }

            for (int i = 0; i < _activeCampfiresBuffer.Count; i++)
                _activeCampfiresBuffer[i].SyncBonuses();

            for (int i = 0; i < _expiredCampfiresBuffer.Count; i++)
                _expiredCampfiresBuffer[i].Delete();
        }
    }
}
