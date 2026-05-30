using DOL.GS.Scripts;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public sealed class KeepReforgeResourceSpawnService : GameServiceBase
    {
        private long _nextReconcileTick;

        public static KeepReforgeResourceSpawnService Instance { get; } = new();

        public override void Tick()
        {
            if (!Properties.ENABLE_KEEP_REFORGE)
                return;

            if (_nextReconcileTick > 0 && !GameServiceUtils.ShouldTick(_nextReconcileTick))
                return;

            ResourceGatheringSpawner.ReconcileKeepReforgeFrontierResources();

            int intervalMinutes = Properties.KEEP_REFORGE_RESOURCE_NODE_MAINTENANCE_MINUTES;
            _nextReconcileTick = intervalMinutes <= 0
                ? long.MaxValue
                : GameLoop.GameLoopTime + intervalMinutes * 60_000L;
        }
    }
}
