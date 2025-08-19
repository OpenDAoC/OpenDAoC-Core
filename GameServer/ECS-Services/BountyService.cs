namespace DOL.GS
{
    public sealed class BountyService : GameServiceBase
    {
        private static BountyManager BountyManager = new();
        private static long _updateInterval = ServerProperties.Properties.BOUNTY_CHECK_INTERVAL * 1000;
        private static long _nextUpdate;

        public static BountyService Instance { get; }

        static BountyService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            if (GameServiceUtils.ShouldTick(_nextUpdate))
            {
                _nextUpdate += _updateInterval;
                BountyManager.CheckExpiringBounty();
            }
        }
    }
}
