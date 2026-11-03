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
    public class RealmTaskTimer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        static RealmTaskTimer()
        {
            var timer = new Timer(1000 * 60 * 1);
            timer.Elapsed += OnElapsed;
            timer.AutoReset = true;
            timer.Start();
            OnElapsed(null, null); //initial trigger so there's some data

        }
        private static async void OnElapsed(object sender, ElapsedEventArgs e)
        {
            log.Info($"RealmTaskTimer fired");

            List<eRealm> realms = new List<eRealm>() { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };
            foreach (var realm in realms)
            {
                log.Info($"RealmTaskTimer checking {realm}");
                var objectives = RealmWideTask.GetRealmObjectives(realm);
                if (objectives == null || objectives.Count == 0 || objectives.All(A => A.IsComplete))
                {
                    RealmWideTaskManager.CreateRandomObjectivesForRealm(realm);
                    log.Info($"RealmTaskTimer created for {realm}");
                }
            }
        }
        public static void Init() { } // Dummy call to trigger constructor
    }
}
