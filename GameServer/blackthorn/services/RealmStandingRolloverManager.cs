using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Closes standing days. Runs off the game loop on the standing timer, reads only the earning
    /// rows that are actually outstanding, and records the applied day on each account so a restart
    /// or a missed tick replays cleanly and a double tick is a no-op.
    /// </summary>
    public static class RealmStandingRolloverManager
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private static int _isRolling;

        /// <summary>How long processed earning rows are kept before being pruned.</summary>
        private const int ProcessedRetentionDays = 30;

        /// <summary>Applies every earning day that has closed. Safe to call as often as you like.</summary>
        /// <summary>Applies every earning day that has closed. Returns how many rows were applied.</summary>
        public static int EnsureCurrent()
        {
            if (!RealmStandingService.IsEnabled)
                return 0;

            if (Interlocked.CompareExchange(ref _isRolling, 1, 0) != 0)
                return 0;

            try
            {
                // Closed days are read from the database, so awards still queued must land first.
                RealmStandingService.FlushPendingSaves();

                int currentDayKey = RealmStandingService.GetCurrentDayKey();
                int applied = ProcessClosedDays(currentDayKey);

                if (applied > 0)
                {
                    log.Info($"[REALM_STANDING] Rolled over {applied} earning day row(s) before day {currentDayKey}.");
                    PruneProcessed();
                }

                return applied;
            }
            catch (Exception e)
            {
                log.Error("[REALM_STANDING] Rollover failed.", e);
                return 0;
            }
            finally
            {
                Interlocked.Exchange(ref _isRolling, 0);
            }
        }

        private static int ProcessClosedDays(int currentDayKey)
        {
            IList<DBRealmStandingDaily> rows = DOLDB<DBRealmStandingDaily>.SelectObjects(
                DB.Column(nameof(DBRealmStandingDaily.Processed)).IsEqualTo(false)
                    .And(DB.Column(nameof(DBRealmStandingDaily.EarnDay)).IsLessThan(currentDayKey)));

            if (rows == null || rows.Count == 0)
                return 0;

            int applied = 0;
            int deferred = 0;

            foreach (KeyValuePair<string, List<DBRealmStandingDaily>> account in GroupByAccount(rows))
            {
                int processed = ApplyAccountDays(account.Key, account.Value, forced: false);
                applied += processed;

                if (processed == 0)
                    deferred += account.Value.Count;
            }

            // Rows whose account would not load stay unprocessed on purpose, so their points are not
            // silently thrown away. Counting them apart keeps the tick from reporting work it never
            // did and re-running the prune every minute on the strength of it.
            if (deferred > 0)
                log.Warn($"[REALM_STANDING] Left {deferred} earning day row(s) unapplied because their account could not be loaded. They stay queued and will be retried.");

            return applied;
        }

        /// <summary>
        /// Applies one account's outstanding earning rows immediately, including the day still in
        /// progress. Used by the staff command to exercise the streak and overflow rules without
        /// waiting for a real day to close. The rows are deleted rather than marked, so the same day
        /// can be earned into and rolled again.
        /// </summary>
        public static RealmStandingResult ForceRollover(string accountName)
        {
            string normalized = RealmStandingService.NormalizeAccountName(accountName);

            if (normalized.Length == 0)
                return RealmStandingResult.Fail("Give an account name.");
            IList<DBRealmStandingDaily> rows = DOLDB<DBRealmStandingDaily>.SelectObjects(
                DB.Column(nameof(DBRealmStandingDaily.Processed)).IsEqualTo(false)
                    .And(DB.Column(nameof(DBRealmStandingDaily.AccountName)).IsEqualTo(normalized)));

            if (rows == null || rows.Count == 0)
                return RealmStandingResult.Fail($"{normalized} has no unrolled standing points.");

            List<DBRealmStandingDaily> days = new(rows);
            ApplyAccountDays(normalized, days, forced: true);

            RealmStandingState state = RealmStandingService.GetState(normalized);
            return RealmStandingResult.Ok(BuildRolloverSummary(normalized, days.Count, state));
        }

        private static string BuildRolloverSummary(string accountName, int dayCount, RealmStandingState state)
        {
            if (state == null)
                return $"Rolled over {dayCount} earning day(s) for {accountName}.";

            return $"Rolled over {dayCount} earning day(s) for {accountName}. Streak {state.EarnDayStreak}, banked {state.PendingPoints}, overflow {state.OverflowPoints} ({GlobalConstants.RealmToName((eRealm)state.OverflowRealm)}).";
        }

        private static Dictionary<string, List<DBRealmStandingDaily>> GroupByAccount(IList<DBRealmStandingDaily> rows)
        {
            Dictionary<string, List<DBRealmStandingDaily>> byAccount = new(StringComparer.OrdinalIgnoreCase);

            for (int index = 0; index < rows.Count; index++)
            {
                DBRealmStandingDaily row = rows[index];
                string accountName = RealmStandingService.NormalizeAccountName(row.AccountName);

                if (accountName.Length == 0)
                    continue;

                if (!byAccount.TryGetValue(accountName, out List<DBRealmStandingDaily> days))
                {
                    days = new List<DBRealmStandingDaily>();
                    byAccount[accountName] = days;
                }

                days.Add(row);
            }

            return byAccount;
        }

        /// <summary>
        /// Applies one account's outstanding earning days.
        ///
        /// The nightly pass and the staff command differ deliberately. The nightly pass marks rows
        /// processed and records the day on the account, so a restart or a double tick cannot bank
        /// the same day twice. The staff command deletes what it applies and records nothing, so the
        /// day still in progress can be granted into and rolled again as often as testing needs.
        /// </summary>
        private static int ApplyAccountDays(string accountName, List<DBRealmStandingDaily> days, bool forced)
        {
            RealmStandingState state = RealmStandingService.GetState(accountName);

            if (state == null || state.Account == null)
                return 0;

            days.Sort(static (left, right) => left.EarnDay.CompareTo(right.EarnDay));

            lock (state.SyncRoot)
            {
                for (int index = 0; index < days.Count; index++)
                {
                    DBRealmStandingDaily day = days[index];

                    bool applicable = !RealmStandingPolicy.IsEarnDayAlreadyApplied(forced, day.EarnDay, state.Account.LastRolloverDay)
                        && RealmStandingState.IsPlayableRealm(day.Realm)
                        && day.Points > 0;

                    if (applicable)
                        ApplyDay(state, day, forced);

                    if (forced)
                    {
                        GameServer.Database.DeleteObject(day);
                        continue;
                    }

                    day.Processed = true;
                    GameServer.Database.SaveObject(day);
                }

                if (forced)
                    ClearCachedDailyRows(state);

                state.Account.UpdatedAt = RealmStandingService.UtcNow();
                state.RebuildAllBonuses();
                RealmStandingService.SaveState(state);
            }

            return days.Count;
        }

        private static void ApplyDay(RealmStandingState state, DBRealmStandingDaily day, bool forced)
        {
            DBRealmStanding row = RealmStandingService.GetOrCreateRowForRollover(state, day.Realm);

            StandingAccountSnapshot account = new()
            {
                OverflowPoints = state.Account.OverflowPoints,
                OverflowRealm = state.Account.OverflowRealm,
                PendingPoints = state.Account.PendingPoints,
                EarnDayStreak = state.Account.EarnDayStreak,
                SwornRealm = state.Account.SwornRealm,

                // Carried so a closed day hands a flexible account its ranks outright instead of
                // arming a decision it has no way to spend, which would freeze the realm for good.
                IsFlexible = state.IsFlexible
            };

            StandingRealmSnapshot realmRow = new()
            {
                StandingPoints = row.StandingPoints,
                Rank = row.Rank,
                PendingDecision = row.PendingDecision
            };

            // The cap is the one the realm's relics set as the day is banked, not as it was earned.
            StandingRolloverSettings settings = RealmStandingService.GetSettingsForRealm((eRealm)day.Realm);
            RealmStandingPolicy.ApplyEarnDay(ref account, ref realmRow, day.Realm, day.Points, settings);

            state.Account.OverflowPoints = account.OverflowPoints;
            state.Account.OverflowRealm = (byte)account.OverflowRealm;
            state.Account.PendingPoints = account.PendingPoints;
            state.Account.EarnDayStreak = account.EarnDayStreak;

            row.StandingPoints = realmRow.StandingPoints;
            row.Rank = realmRow.Rank;
            row.PendingDecision = realmRow.PendingDecision;
            row.UpdatedAt = RealmStandingService.UtcNow();

            // Only the nightly pass records the day. Recording it here too would make the staff
            // command block its own replay of a day that is still open.
            if (!forced)
                state.Account.LastRolloverDay = day.EarnDay;
        }

        /// <summary>Drops cached earning rows that the forced rollover just deleted.</summary>
        private static void ClearCachedDailyRows(RealmStandingState state)
        {
            for (int realm = 1; realm < RealmStandingState.RealmSlots; realm++)
                state.SetTodayRow(realm, null);
        }

        private static void PruneProcessed()
        {
            DateTime cutoffUtc = RealmStandingService.UtcNow().AddDays(-ProcessedRetentionDays);
            int cutoffDayKey = RealmStandingPolicy.GetStandingDay(
                utcNow: cutoffUtc,
                rolloverHour: Properties.REALM_STANDING_ROLLOVER_HOUR,
                utcOffsetHours: Properties.REALM_STANDING_ROLLOVER_UTC_OFFSET_HOURS).DayKey;

            IList<DBRealmStandingDaily> stale = DOLDB<DBRealmStandingDaily>.SelectObjects(
                DB.Column(nameof(DBRealmStandingDaily.Processed)).IsEqualTo(true)
                    .And(DB.Column(nameof(DBRealmStandingDaily.EarnDay)).IsLessThan(cutoffDayKey)));

            if (stale == null || stale.Count == 0)
                return;

            foreach (DBRealmStandingDaily row in stale)
                GameServer.Database.DeleteObject(row);
        }
    }
}
