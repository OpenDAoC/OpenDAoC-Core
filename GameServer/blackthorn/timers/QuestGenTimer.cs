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
    public class QuestGenTimer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);


        static QuestGenTimer()
        {
            var timer = new Timer(1000 * 30);
            timer.Elapsed += OnElapsed;
            timer.AutoReset = true;
            timer.Start();
            OnElapsed(null, null); //initial trigger so there's some data

        }
        private static async void OnElapsed(object sender, ElapsedEventArgs e)
        {
            log.Info($"QuestGenTimer fired"); 

        }
        public static void Init() { } // Dummy call to trigger constructor
    }
}
