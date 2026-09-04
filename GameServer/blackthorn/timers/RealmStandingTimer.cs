using System;
using System.Reflection;
using System.Timers;
using DOL.GS;
using DOL.GS.ServerProperties;

namespace Blackthorn.GS
{
    /// <summary>
    /// Ticks once a minute to write out pending standing points and to close any standing day that
    /// has elapsed. Minute granularity puts the rollover within a minute of the configured hour,
    /// which matches the other Blackthorn timers.
    /// </summary>
    public class RealmStandingTimer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        static RealmStandingTimer()
        {
            var timer = new System.Timers.Timer(1000 * 60);
            timer.Elapsed += OnElapsed;
            timer.AutoReset = true;
            timer.Start();
        }

        private static void OnElapsed(object sender, ElapsedEventArgs e)
        {
            if (!Properties.REALM_STANDING_ENABLED)
                return;

            if (GameServer.Instance.ServerStatus != DOL.EGameServerStatus.GSS_Open)
                return;

            try
            {
                RealmStandingService.Flush();
                RealmStandingRolloverManager.EnsureCurrent();
                RealmStandingService.EvictIdle();
            }
            catch (Exception ex)
            {
                log.Error("Realm standing tick failed.", ex);
            }
        }

        public static void Init() { } // Dummy call to trigger constructor
    }
}
