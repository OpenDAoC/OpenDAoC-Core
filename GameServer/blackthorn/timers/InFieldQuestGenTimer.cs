using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.GameEvents;
using DOL.GS.Quests;
using Google.Api;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;

namespace Blackthorn.GS
{
    public class InFieldQuestGenTimer
    { 
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
 
        public static bool ENABLE_DEBUG = false;
         
 
        static InFieldQuestGenTimer()
        {
            var timer = new System.Timers.Timer(1000 * 30);

            timer.Elapsed += OnElapsed;
            timer.AutoReset = true;
            timer.Start();
            OnElapsed(null, null); //initial trigger so there's some data


        } 
        private static async void OnElapsed(object sender, ElapsedEventArgs e)
        {
            log.Info($"InFieldQuestGenTimer fired");

            //  CreateMobTypeQuests.Create();
            if (GameServer.Instance.ServerStatus != DOL.EGameServerStatus.GSS_Open)
            {
                log.Info($"InFieldQuestGenTimer, server isnt running yet");
                return;
            }
            RoamingQuestManager.Tick();


        }
        public static void Init() { } // Dummy call to trigger constructor

        public static void Debug(string msg)
        {
            if (QuestGenBase.ENABLE_DEBUG)
            {
                log.Info($"InFieldQuestGenTimer {msg}");
            }
        }

        public static void Error(string msg)
        {
            log.Info($"InFieldQuestGenTimer {msg}");
        } 
         
    } 
}
