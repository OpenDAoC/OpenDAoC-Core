using DOL.Events;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class TimerManager
    {
        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            //Call the dummy methods on each timer, this'll start the actual timers (static classes need to be accessed for the constructor to run)
            LauncherVersionTimer.Init();
            QuestGenTimer.Init();
            RealmTaskTimer.Init();
            InFieldQuestGenTimer.Init();
            DailyQuestRotationTimer.Init();
            RealmStandingTimer.Init();
            BlackthornLauncher.BlackthornWebSocket.InitializeCleanup();
        }
        public static void Init() { } // Dummy call to trigger constructor
    }
}
