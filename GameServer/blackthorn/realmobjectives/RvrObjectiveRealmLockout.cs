using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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

        /// <summary>
        /// When each account's stamp for each realm was last written. The stamp itself moves on
        /// every gain, so the write is paced against this rather than against the previous gain,
        /// which a steady stream of kills would keep forever recent.
        /// </summary>
        private static readonly ConcurrentDictionary<(string accountName, eRealm realm), DateTime> _lastSavedAt = new();
        private static readonly System.Threading.Timer CleanupTimer = new(
            _ => CleanupExpiredSaveStamps(), null, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10));

        /// <summary>Stamps the realm the player fought for. Called for every realm point gain.</summary>
        public static void RecordRealmPoints(BTPlayer player)
        {
            DBAccountSettings settings = player.AccountSettings;

            if (settings == null)
                return;

            DateTime now = DateTime.UtcNow;

            switch (player.Realm)
            {
                case eRealm.Albion:
                    settings.LastRealmPointsAlbion = now;
                    break;
                case eRealm.Midgard:
                    settings.LastRealmPointsMidgard = now;
                    break;
                case eRealm.Hibernia:
                    settings.LastRealmPointsHibernia = now;
                    break;
                default:
                    return;
            }

            (string, eRealm) key = (settings.AccountName, player.Realm);

            if (_lastSavedAt.TryGetValue(key, out DateTime lastSaved) && now - lastSaved < SaveInterval)
                return;

            _lastSavedAt[key] = now;
            settings.Dirty = true;
            GameServer.Database.SaveObject(settings);
        }

        private static void CleanupExpiredSaveStamps()
        {
            DateTime cutoff = DateTime.UtcNow - Window;
            foreach (KeyValuePair<(string accountName, eRealm realm), DateTime> entry in _lastSavedAt)
            {
                if (entry.Value <= cutoff)
                    _lastSavedAt.TryRemove(entry.Key, out _);
            }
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
