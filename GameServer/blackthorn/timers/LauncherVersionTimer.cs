using DOL.GS;
using Google.Api;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Timers;

namespace Blackthorn.GS
{
    public class LauncherVersionTimer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static Timer _timer;

        public static string LauncherVersion = "unset";

        static LauncherVersionTimer()
        {
            Console.WriteLine("Static constructor called");
          // var timer = new Timer(1000 * 60 * 15);
            var timer = new Timer(1000 * 30);
            timer.Elapsed += OnElapsed;
            timer.AutoReset = true;
            timer.Start();
            OnElapsed(null, null); //initial trigger so there's some data

        }
        private static async void OnElapsed(object sender, ElapsedEventArgs e)
        {
            log.Info($"LauncherVersionTimer fired");
            LauncherVersion  = await Launcher.GetLatestLauncherVersion();
            log.Info($"LauncherVersionTimer launcher updated to {LauncherVersion}");

        }
        public static void Init() { } // Dummy call to trigger constructor
    }
}
