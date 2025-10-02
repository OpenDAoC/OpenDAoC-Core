using System.Reflection;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Service to handle async-to-sync bridge for trigger write operations.
    /// This ensures that trigger modifications from async quest generation
    /// are safely posted to the game loop thread.
    /// </summary>
    public sealed class TriggerWriteService : GameServiceBase
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public static TriggerWriteService Instance { get; }

        static TriggerWriteService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            ProcessPostedActionsParallel();
        }
    }
}