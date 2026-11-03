using System;

namespace DOL.GS
{
    public readonly record struct RealmTimerSnapshot(int Realm, DateTime LastCombatAt)
    {
        public static RealmTimerSnapshot Empty => new RealmTimerSnapshot(0, DateTime.MinValue);

        public bool HasTimer => Realm != 0 && LastCombatAt != DateTime.MinValue;
    }

    public enum ERealmTimerStamp
    {
        None,
        /// <summary>The timer is missing or expired and is written to the database at once.</summary>
        Start,
        /// <summary>An active timer is moved forward in memory and saved with the player.</summary>
        Refresh
    }

    public static class RealmSwitchingPolicy
    {
        public static RealmTimerSnapshot GetEffectiveTimer(RealmTimerSnapshot accountTimer, RealmTimerSnapshot deviceTimer)
        {
            return deviceTimer.HasTimer ? deviceTimer : accountTimer;
        }

        public static double GetTimeLeftOnTimer(RealmTimerSnapshot timer, DateTime now, int timerMinutes)
        {
            if (!timer.HasTimer)
                return 0;

            return timer.LastCombatAt.AddMinutes(timerMinutes).Subtract(now).TotalMinutes;
        }

        public static bool IsMainRealm(RealmTimerSnapshot timer, eRealm playerRealm)
        {
            return !timer.HasTimer || timer.Realm == (int)playerRealm;
        }

        /// <summary>
        /// How the timer should be stamped for a player standing in RvR. An expired or missing timer
        /// is started; an active one for the player's own realm is refreshed once it is older than the
        /// refresh interval, so the wait counts from when they were last in RvR.
        /// </summary>
        public static ERealmTimerStamp GetStampAction(RealmTimerSnapshot timer, eRealm playerRealm, DateTime now, int timerMinutes, TimeSpan refreshInterval)
        {
            if (GetTimeLeftOnTimer(timer, now, timerMinutes) <= 0)
                return ERealmTimerStamp.Start;

            return timer.Realm == (int)playerRealm && now - timer.LastCombatAt >= refreshInterval
                ? ERealmTimerStamp.Refresh
                : ERealmTimerStamp.None;
        }

        public static bool CanAccessRvR(bool realmSwitchingEnabled, bool isStaff, eRealm playerRealm, RealmTimerSnapshot timer, DateTime now, int timerMinutes)
        {
            if (!realmSwitchingEnabled || isStaff || !timer.HasTimer)
                return true;

            if (GetTimeLeftOnTimer(timer, now, timerMinutes) <= 0)
                return true;

            return IsMainRealm(timer, playerRealm);
        }
    }
}
