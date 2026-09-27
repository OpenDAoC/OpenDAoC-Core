using System;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Keeps an account from helping one realm's RvR objective within twelve hours of earning realm
    /// points for another. A contribution made inside that window is simply not counted; one made
    /// once the window has passed counts as normal, even towards the same objective.
    ///
    /// When each realm last paid the account realm points is kept on its account settings. It is
    /// stamped on every gain but written at most every few minutes, so a restart can shorten a
    /// window by that much and no more.
    /// </summary>
    public static class RvrObjectiveRealmLockout
    {
        public static readonly TimeSpan Window = TimeSpan.FromHours(12);

        private static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(5);

        /// <summary>Stamps the realm the player fought for. Called for every realm point gain.</summary>
        public static void RecordRealmPoints(BTPlayer player)
        {
            DBAccountSettings settings = player.AccountSettings;

            if (settings == null)
                return;

            DateTime now = DateTime.UtcNow;
            DateTime previous;

            switch (player.Realm)
            {
                case eRealm.Albion:
                    previous = settings.LastRealmPointsAlbion;
                    settings.LastRealmPointsAlbion = now;
                    break;
                case eRealm.Midgard:
                    previous = settings.LastRealmPointsMidgard;
                    settings.LastRealmPointsMidgard = now;
                    break;
                case eRealm.Hibernia:
                    previous = settings.LastRealmPointsHibernia;
                    settings.LastRealmPointsHibernia = now;
                    break;
                default:
                    return;
            }

            if (now - previous < SaveInterval)
                return;

            settings.Dirty = true;
            GameServer.Database.SaveObject(settings);
        }

        /// <summary>
        /// Whether the player's account earned realm points for a realm other than
        /// <paramref name="objectiveRealm"/> too recently to help its objective, and if so which
        /// realm and for how much longer.
        /// </summary>
        public static bool IsLockedOut(BTPlayer player, eRealm objectiveRealm, out eRealm lockingRealm, out TimeSpan remaining)
        {
            DBAccountSettings settings = player?.AccountSettings;

            if (settings == null)
            {
                lockingRealm = eRealm.None;
                remaining = TimeSpan.Zero;
                return false;
            }

            return TryGetLockout(
                lastAlbion: settings.LastRealmPointsAlbion,
                lastMidgard: settings.LastRealmPointsMidgard,
                lastHibernia: settings.LastRealmPointsHibernia,
                objectiveRealm: objectiveRealm,
                now: DateTime.UtcNow,
                lockingRealm: out lockingRealm,
                remaining: out remaining);
        }

        /// <summary>
        /// The rule on its own: the other realm whose window ends last, if any window is still open.
        /// A time of <see cref="DateTime.MinValue"/> means the realm has never paid the account.
        /// </summary>
        public static bool TryGetLockout(
            DateTime lastAlbion,
            DateTime lastMidgard,
            DateTime lastHibernia,
            eRealm objectiveRealm,
            DateTime now,
            out eRealm lockingRealm,
            out TimeSpan remaining)
        {
            lockingRealm = eRealm.None;
            remaining = TimeSpan.Zero;

            Consider(eRealm.Albion, lastAlbion, objectiveRealm, now, ref lockingRealm, ref remaining);
            Consider(eRealm.Midgard, lastMidgard, objectiveRealm, now, ref lockingRealm, ref remaining);
            Consider(eRealm.Hibernia, lastHibernia, objectiveRealm, now, ref lockingRealm, ref remaining);

            return lockingRealm is not eRealm.None;
        }

        public static string DescribeRemaining(TimeSpan remaining)
        {
            int totalMinutes = Math.Max(1, (int) Math.Ceiling(remaining.TotalMinutes));
            int hours = totalMinutes / 60;
            int minutes = totalMinutes % 60;

            return hours > 0 ? $"{hours}h {minutes}m" : $"{minutes}m";
        }

        private static void Consider(eRealm realm, DateTime last, eRealm objectiveRealm, DateTime now, ref eRealm lockingRealm, ref TimeSpan remaining)
        {
            if (realm == objectiveRealm || last == DateTime.MinValue)
                return;

            TimeSpan left = last + Window - now;

            if (left > remaining)
            {
                remaining = left;
                lockingRealm = realm;
            }
        }
    }
}
