using DOL.GS;
using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Timers;

namespace Blackthorn.GS
{
    public class LauncherVersionTimer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        public static int LauncherVersion = 0;

        // Stored as a static field to prevent the GC from collecting the timer
        private static readonly Timer _timer;

        static LauncherVersionTimer()
        {
            _timer = new Timer(1000 * 60 * 15);
            _timer.Elapsed += OnElapsed;
            _timer.AutoReset = true;
            _timer.Start();
            OnElapsed(null, null); //initial trigger so there's some data
        }

        private static async void OnElapsed(object sender, ElapsedEventArgs e)
        {
            log.Info($"LauncherVersionTimer fired");
            LauncherVersion = await Launcher.GetLatestLauncherVersion();
            log.Info($"LauncherVersionTimer launcher updated to {LauncherVersion}");
        }

        public static void Init() { } // Dummy call to trigger constructor
    }
}
