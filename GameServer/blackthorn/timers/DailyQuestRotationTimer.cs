using System;
using System.Reflection;
using System.Timers;
using DOL.GS;
using DOL.GS.ServerProperties;

namespace Blackthorn.GS
{
    /// <summary>
    /// Ticks once a minute and asks <see cref="DailyQuestRotationManager"/> to roll any realm whose
    /// rotation window has elapsed. The minute granularity means the rotation lands within a minute
    /// of the configured hour, which matches the rest of the timer code.
    /// </summary>
    public class DailyQuestRotationTimer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        static DailyQuestRotationTimer()
        {
            var timer = new System.Timers.Timer(1000 * 60);
            timer.Elapsed += OnElapsed;
            timer.AutoReset = true;
            timer.Start();
            OnElapsed(null, null); //initial trigger so there's some data
        }

        private static void OnElapsed(object sender, ElapsedEventArgs e)
        {
            if (!Properties.DAILY_QUEST_ROTATION_ENABLED)
                return;

            if (GameServer.Instance.ServerStatus != DOL.EGameServerStatus.GSS_Open)
                return;

            // The pool is read from the data quest cache, which QuestGenTimer fills shortly after open.
            if (!GameObject.IsDataQuestCacheInitialized)
                return;

            DailyQuestRotationManager.EnsureCurrent();
        }

        public static void Init() { } // Dummy call to trigger constructor
    }
}
