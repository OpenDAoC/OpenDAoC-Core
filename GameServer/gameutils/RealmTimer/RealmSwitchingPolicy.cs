using System;

namespace DOL.GS
{
    public readonly record struct RealmTimerSnapshot(int Realm, DateTime LastCombatAt)
    {
        public static RealmTimerSnapshot Empty => new RealmTimerSnapshot(0, DateTime.MinValue);

        public bool HasTimer => Realm != 0 && LastCombatAt != DateTime.MinValue;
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
        /// Whether the timer should be stamped again for a player standing in RvR. An expired or
        /// missing timer always is; an active one for the player's own realm is kept current once it
        /// is older than the refresh interval, so the wait counts from when they were last in RvR.
        /// </summary>
        public static bool ShouldStampTimer(RealmTimerSnapshot timer, eRealm playerRealm, DateTime now, int timerMinutes, TimeSpan refreshInterval)
        {
            if (GetTimeLeftOnTimer(timer, now, timerMinutes) <= 0)
                return true;

            return timer.Realm == (int)playerRealm && now - timer.LastCombatAt >= refreshInterval;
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
