using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    /// <summary>The outcome of a standing action, shared by the commands and the launcher routes.</summary>
    public sealed class RealmStandingResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }

        public static RealmStandingResult Ok(string message)
        {
            return new RealmStandingResult { Success = true, Message = message };
        }

        public static RealmStandingResult Fail(string message)
        {
            return new RealmStandingResult { Success = false, Message = message };
        }
    }

    /// <summary>
    /// The single mutation surface for realm standing. Commands and API routes both call these
    /// methods and nothing else, so the two never drift apart.
    ///
    /// Loaded accounts are cached whole, and point awards only touch memory: the dirty set is
    /// flushed on a timer and when a player quits, which keeps grouping and world entry free of SQL.
    /// </summary>
    public static class RealmStandingService
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly ConcurrentDictionary<string, Lazy<RealmStandingState>> States = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Overridable so the rollover and its tests can drive the clock.</summary>
        public static Func<DateTime> UtcNow = () => DateTime.UtcNow;

        static RealmStandingService()
        {
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerQuit);
        }

        public static bool IsEnabled => Properties.REALM_STANDING_ENABLED;

        /// <summary>The priv level an account needs while the staff only switch is on.</summary>
        private const uint MinimumPrivLevel = (uint)ePrivLevel.GM;

        /// <summary>
        /// Whether this account may take part in realm standing at all. Every player facing entry
        /// point asks this before anything else, so a restricted account never earns a point, never
        /// hears about one, and never has a row written for it.
        /// </summary>
        public static bool IsAllowedFor(GameClient client)
        {
            if (!IsEnabled)
                return false;

            if (!Properties.REALM_STANDING_STAFF_ONLY)
                return true;

            return client?.Account != null && client.Account.PrivLevel >= MinimumPrivLevel;
        }

        public static bool IsAllowedFor(GamePlayer player)
        {
            return IsAllowedFor(player?.Client);
        }

        /// <summary>
        /// Whether this player's account holds flexible standing. Read off the state already cached
        /// on the player rather than through the account cache, so the realm timer can ask on every
        /// zone boundary without touching a dictionary or the database.
        /// </summary>
        public static bool IsFlexible(GamePlayer player)
        {
            return IsEnabled && player is BTPlayer btPlayer && btPlayer.RealmStanding?.IsFlexible == true;
        }

        /// <summary>Confuse Mind, shown as the realms blur together and the player stops choosing.</summary>
        private const ushort FlexibleEffect = 901;

        /// <summary>Cure Nearsight, shown as the player sees their own realm clearly again.</summary>
        private const ushort NeutralEffect = 14382;

        /// <summary>Soul Bane, shown as a broken oath settles on the one who broke it.</summary>
        private const ushort ForsakeEffect = 9676;

        /// <summary>
        /// Plays a standing change to everyone who can see the player. Shared by the command and
        /// the launcher route, because an oath sworn through the window should look the same to
        /// the people standing around the trainer as one sworn by typing.
        /// </summary>
        public static void PlayModeEffect(GamePlayer player, EStandingMode mode)
        {
            if (player == null)
                return;

            ushort effect = mode == EStandingMode.Flexible ? FlexibleEffect : NeutralEffect;

            foreach (GamePlayer nearby in player.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                nearby.Out.SendSpellEffectAnimation(player, player, effect, 0, false, 1);
        }

        /// <summary>
        /// Marks the one who broke an oath, to everyone who can see them. Nothing is carried to the
        /// realm they left: a forsaken oath is the player's own business, and the realm learning of
        /// it by name would be a punishment the rules do not otherwise hand out.
        /// </summary>
        public static void PlayForsakeEffect(GamePlayer player)
        {
            if (player == null)
                return;

            foreach (GamePlayer nearby in player.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                nearby.Out.SendSpellEffectAnimation(player, player, ForsakeEffect, 0, false, 1);
        }

        /// <summary>
        /// Everything a new oath does that is not the oath itself: the kneel where the player is
        /// standing, and the word of it carried to the realm that just gained them.
        /// </summary>
        public static void AnnounceOath(GamePlayer player, eRealm realm)
        {
            if (player == null)
                return;

            PlayOathEmote(player);
            BroadcastOath(player, realm);
        }

        /// <summary>
        /// Plays the kneeling emote a player binds with, in their realm's own form. Swearing an
        /// oath is the same gesture of committing yourself to a place, so it reads the same.
        /// </summary>
        public static void PlayOathEmote(GamePlayer player)
        {
            if (player == null)
                return;

            eEmote emote = player.Realm switch
            {
                eRealm.Albion => eEmote.BindAlb,
                eRealm.Midgard => eEmote.BindMid,
                eRealm.Hibernia => eEmote.BindHib,
                _ => eEmote.Bind
            };

            foreach (GamePlayer nearby in player.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (nearby?.Client == null)
                    continue;

                nearby.Out.SendEmoteAnimation(
                    player,
                    (int)nearby.Client.Version < (int)GameClient.eClientVersion.Version187 ? eEmote.Bind : emote);
            }
        }

        /// <summary>
        /// Carries a new oath to the realm that gained it, and to nobody else. The other two realms
        /// have lost nothing they held, and telling them would only mark the player out to the
        /// realms they can no longer play.
        ///
        /// Sent once to each window rather than across the middle of the screen: an oath is worth
        /// the realm knowing about, but it is not a keep falling, and it should not interrupt the
        /// fight someone is in the middle of.
        /// </summary>
        private static void BroadcastOath(GamePlayer player, eRealm realm)
        {
            string message = $"{player.Name} has sworn loyalty to {GlobalConstants.RealmToName(realm)}!";

            foreach (GamePlayer listener in ClientService.Instance.GetPlayersOfRealm(realm))
            {
                listener.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
                listener.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            // The realm hears it above, so the news entry only has to record it.
            NewsMgr.CreateNews(message, realm, eNewsType.RvRLocal, false);
        }

        /// <summary>
        /// Whether the player is standing where a standing change may be made: targeting a trainer
        /// of their own class, in a capital city. Shared by the command and the launcher route so
        /// the window cannot become a way around the trainer.
        /// </summary>
        public static bool IsAtClassTrainer(GamePlayer player, out string reason)
        {
            if (player == null)
            {
                reason = "Log in to a character to change your realm standing.";
                return false;
            }

            if (player.CurrentRegion?.IsCapitalCity != true)
            {
                reason = "You must target your class trainer in your realm's capital city to change your realm standing.";
                return false;
            }

            if (player.TargetObject is not GameTrainer trainer || !trainer.CanTrain(player))
            {
                reason = "Target your own class trainer to change your realm standing.";
                return false;
            }

            reason = null;
            return true;
        }

        /// <summary>
        /// Variant for the launcher routes, which hold the priv level as a claim rather than a
        /// client. A missing claim is treated as a plain player.
        /// </summary>
        public static bool IsAllowedForPrivLevel(int? privLevel)
        {
            if (!IsEnabled)
                return false;

            if (!Properties.REALM_STANDING_STAFF_ONLY)
                return true;

            return privLevel.HasValue && privLevel.Value >= (int)MinimumPrivLevel;
        }

        /// <summary>
        /// Account scoped variant, for the paths that only know a name. Answered from the online
        /// client when there is one, so the database is only asked about accounts that are offline.
        /// </summary>
        private static bool IsAllowedAccount(string normalizedAccountName)
        {
            if (!Properties.REALM_STANDING_STAFF_ONLY)
                return true;

            GamePlayer online = FindOnlinePlayer(normalizedAccountName);

            if (online != null)
                return IsAllowedFor(online);

            // Only the priv level is read, so the account's relations (characters, friends, ...) are not loaded.
            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(normalizedAccountName, loadRelations: false);
            return account != null && account.PrivLevel >= MinimumPrivLevel;
        }

        public static StandingRolloverSettings Settings => new StandingRolloverSettings(
            dailyCap: Properties.REALM_STANDING_DAILY_CAP,
            qualifyDays: Properties.REALM_STANDING_QUALIFY_DAYS,
            maxRank: Properties.REALM_STANDING_MAX_RANK,
            unswornMaxRank: Properties.REALM_STANDING_UNSWORN_MAX_RANK);

        /// <summary>
        /// The settings for one realm, with the daily cap its relics set right now. The rollover
        /// reads this as it banks a day, so the cap is whatever the realm held at that moment.
        /// </summary>
        public static StandingRolloverSettings GetSettingsForRealm(eRealm realm)
        {
            StandingRolloverSettings settings = Settings;
            return settings.WithDailyCap(RelicBonusPolicy.GetDailyCap(baseCap: settings.DailyCap, state: RelicMgr.GetRealmState(realm)));
        }

        public static int GetCurrentDayKey()
        {
            return RealmStandingPolicy.GetStandingDay(
                utcNow: UtcNow(),
                rolloverHour: Properties.REALM_STANDING_ROLLOVER_HOUR,
                utcOffsetHours: Properties.REALM_STANDING_ROLLOVER_UTC_OFFSET_HOURS).DayKey;
        }

        public static string NormalizeAccountName(string accountName)
        {
            return string.IsNullOrWhiteSpace(accountName) ? string.Empty : accountName.Trim().ToLowerInvariant();
        }

        #region Cache

        public static RealmStandingState GetState(string accountName)
        {
            string normalized = NormalizeAccountName(accountName);
            if (normalized.Length == 0)
                return null;

            Lazy<RealmStandingState> lazyState = States.GetOrAdd(
                normalized,
                static key => new Lazy<RealmStandingState>(() => LoadState(key), LazyThreadSafetyMode.ExecutionAndPublication));

            RealmStandingState state = lazyState.Value;

            // A blocked account has no standing and never will while it is blocked, but the entry
            // stays cached so the priv level is not resolved again on the next award. The idle
            // sweep and the quit handler drop it like any other state.
            if (state != null && state.IsBlocked)
            {
                state.LastTouchedUtc = UtcNow();
                return null;
            }

            // A load that threw leaves no account row behind. Lazy would serve that broken state for
            // the life of the process, so drop it and let the next caller try the database again.
            if (state?.Account == null)
            {
                States.TryRemove(new KeyValuePair<string, Lazy<RealmStandingState>>(normalized, lazyState));
                return null;
            }

            state.LastTouchedUtc = UtcNow();
            return state;
        }

        public static RealmStandingState GetState(GameClient client)
        {
            return client?.Account == null ? null : GetState(client.Account.Name);
        }

        /// <summary>Attaches the account standing to the player so hot path reads skip the dictionary.</summary>
        public static void LoadForPlayer(BTPlayer player)
        {
            string accountName = player?.Client?.Account?.Name ?? player?.DBCharacter?.AccountName;
            if (string.IsNullOrWhiteSpace(accountName))
                return;

            player.RealmStanding = GetState(accountName);
        }

        private static void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer player)
                return;

            string normalized = NormalizeAccountName(player.Client?.Account?.Name);
            if (normalized.Length == 0)
                return;

            States.TryRemove(normalized, out _);
        }


        /// <summary>
        /// How long a cached account must go untouched before the sweep will drop it. Anything a
        /// caller is still working with is touched by <see cref="GetState(string)"/>, so the window
        /// only has to outlast a single request.
        /// </summary>
        private static readonly TimeSpan IdleEvictionAfter = TimeSpan.FromMinutes(10);

        /// <summary>
        /// Drops cached accounts nobody is playing. Quit is the only other eviction, and plenty of
        /// paths load a state for an account that is offline and will therefore never quit: the
        /// nightly rollover, the forum single sign on, house size and account vault lookups. Without
        /// this sweep the cache grows to every account that has ever earned a point and stays there.
        /// </summary>
        public static void EvictIdle()
        {
            if (States.IsEmpty)
                return;

            HashSet<string> online = new(StringComparer.OrdinalIgnoreCase);

            foreach (GameClient client in ClientService.Instance.GetClients())
            {
                string accountName = NormalizeAccountName(client?.Account?.Name);

                if (accountName.Length > 0)
                    online.Add(accountName);
            }

            DateTime cutoff = UtcNow() - IdleEvictionAfter;

            foreach (KeyValuePair<string, Lazy<RealmStandingState>> entry in States)
            {
                if (online.Contains(entry.Key))
                    continue;

                if (!entry.Value.IsValueCreated)
                    continue;

                RealmStandingState state = entry.Value.Value;

                if (state == null)
                {
                    States.TryRemove(entry);
                    continue;
                }

                // GetState hands the reference out before this sweep can object, so an eviction can
                // always land just after a caller has taken one. That is harmless: every mutation in
                // this class either writes inside this same lock or queues the state for the save
                // writer, and a reload flushes that queue before it reads, so an orphaned copy holds
                // nothing a later reload would miss. The touch check only keeps the cache from
                // churning accounts that are plainly in use.
                lock (state.SyncRoot)
                {
                    if (state.LastTouchedUtc > cutoff)
                        continue;

                    States.TryRemove(entry);
                }
            }
        }

        #endregion Cache

        #region Loading and saving

        private static RealmStandingState LoadState(string normalizedAccountName)
        {
            // An evicted copy may still have an award queued for the save writer.
            FlushPendingSaves(normalizedAccountName);

            RealmStandingState state = new(normalizedAccountName);

            // Asked before anything is read, because the account row below is created on demand and
            // a restricted account must not gain one just by being looked at.
            if (!IsAllowedAccount(normalizedAccountName))
            {
                state.IsBlocked = true;
                return state;
            }

            try
            {
                state.Account = GameServer.Database.FindObjectByKey<DBRealmStandingAccount>(normalizedAccountName)
                    ?? CreateAccountRow(normalizedAccountName);

                foreach (DBRealmStanding row in DOLDB<DBRealmStanding>.SelectObjects(
                    DB.Column(nameof(DBRealmStanding.AccountName)).IsEqualTo(normalizedAccountName)))
                {
                    state.SetRow(row.Realm, row);
                }

                foreach (DBRealmStandingChoice choice in DOLDB<DBRealmStandingChoice>.SelectObjects(
                    DB.Column(nameof(DBRealmStandingChoice.AccountName)).IsEqualTo(normalizedAccountName)))
                {
                    state.SetChoiceRow(choice);
                }

                HashSet<string> contacts = new(StringComparer.OrdinalIgnoreCase);

                foreach (DBRealmStandingContact contact in DOLDB<DBRealmStandingContact>.SelectObjects(
                    DB.Column(nameof(DBRealmStandingContact.AccountName)).IsEqualTo(normalizedAccountName)))
                {
                    contacts.Add(GetContactKey(contact.Realm, contact.ContactAccountName));
                }

                state.SetContacts(contacts);

                HashSet<string> milestones = new(StringComparer.OrdinalIgnoreCase);

                foreach (DBRealmStandingMilestone milestone in DOLDB<DBRealmStandingMilestone>.SelectObjects(
                    DB.Column(nameof(DBRealmStandingMilestone.AccountName)).IsEqualTo(normalizedAccountName)))
                {
                    milestones.Add(milestone.MilestoneKey);
                }

                state.SetMilestones(milestones);

                NormalizeTopRank(state);

                // The rows for the day in progress, so a relog does not read today's earnings as
                // zero and mislead both the status window and the earn streak guard.
                int dayKey = GetCurrentDayKey();

                foreach (DBRealmStandingDaily daily in DOLDB<DBRealmStandingDaily>.SelectObjects(
                    DB.Column(nameof(DBRealmStandingDaily.AccountName)).IsEqualTo(normalizedAccountName)
                        .And(DB.Column(nameof(DBRealmStandingDaily.EarnDay)).IsEqualTo(dayKey))))
                {
                    if (RealmStandingState.IsPlayableRealm(daily.Realm))
                        state.SetTodayRow(daily.Realm, daily);
                }
            }
            catch (Exception e)
            {
                log.Error($"[REALM_STANDING] Failed to load standing for {normalizedAccountName}.", e);
            }

            state.RebuildAllBonuses();
            return state;
        }

        /// <summary>
        /// Undoes what the retired change token left behind. A player at the top rank used to fill
        /// past the threshold to earn a re-pick, so a score above the ceiling and a decision owed
        /// there were both legal. Neither is any more, and a decision the top rank can no longer
        /// resolve would freeze that realm's earning for good, so both are cleared on load.
        /// </summary>
        private static void NormalizeTopRank(RealmStandingState state)
        {
            int ceiling = RealmStandingCatalog.GetThreshold(RealmStandingCatalog.MaxRank);

            for (int realm = 1; realm < RealmStandingState.RealmSlots; realm++)
            {
                DBRealmStanding row = state.GetRow(realm);

                if (row == null || row.Rank < RealmStandingCatalog.MaxRank)
                    continue;

                if (row.StandingPoints > ceiling)
                    row.StandingPoints = ceiling;

                row.PendingDecision = false;
            }
        }

        /// <summary>
        /// Creates the account row, or returns null when the insert did not take. Returning the
        /// unpersisted object instead would leave the caller with a state that looks loaded but
        /// whose every later save writes nothing.
        /// </summary>
        private static DBRealmStandingAccount CreateAccountRow(string normalizedAccountName)
        {
            DateTime now = UtcNow();
            DBRealmStandingAccount account = new()
            {
                AccountName = normalizedAccountName,
                CreatedAt = now,
                UpdatedAt = now
            };

            if (GameServer.Database.AddObject(account))
                return account;

            log.Error($"[REALM_STANDING] Could not create the standing account row for {normalizedAccountName}.");
            return null;
        }

        private static DBRealmStanding GetOrCreateRow(RealmStandingState state, int realm)
        {
            DBRealmStanding row = state.GetRow(realm);
            if (row != null)
                return row;

            DateTime now = UtcNow();
            row = new DBRealmStanding
            {
                AccountName = state.AccountName,
                Realm = (byte)realm,
                CreatedAt = now,
                UpdatedAt = now
            };

            GameServer.Database.AddObject(row);
            state.SetRow(realm, row);
            return row;
        }

        /// <summary>Row accessor for the rollover, which owns the state lock while it applies days.</summary>
        internal static DBRealmStanding GetOrCreateRowForRollover(RealmStandingState state, int realm)
        {
            return GetOrCreateRow(state, realm);
        }

        /// <summary>Saves the rows this state owns. The caller must already hold the state lock.</summary>
        internal static void SaveState(RealmStandingState state)
        {
            if (state.Account != null && state.Account.Dirty)
                GameServer.Database.SaveObject(state.Account);

            for (int realm = 1; realm < RealmStandingState.RealmSlots; realm++)
            {
                DBRealmStanding row = state.GetRow(realm);
                if (row != null && row.Dirty)
                    GameServer.Database.SaveObject(row);

                DBRealmStandingDaily daily = state.GetTodayRow(realm);
                if (daily != null && daily.Dirty)
                    GameServer.Database.SaveObject(daily);
            }

            foreach (DBRealmStandingChoice choice in state.ChoiceRows)
            {
                if (choice.Dirty)
                    GameServer.Database.SaveObject(choice);
            }
        }

        #region Deferred saves

        // States with point awards not yet written. Keyed by instance, not account, so an orphaned
        // copy the idle sweep dropped can never replace the queued entry of the live one.
        private static readonly ConcurrentDictionary<RealmStandingState, byte> PendingSaves = new(ReferenceEqualityComparer.Instance);
        private static readonly AutoResetEvent SaveSignal = new(false);
        private static readonly object SaveWriterLifecycleLock = new();
        private const int SaveRetryDelayMs = 5_000;
        private static Thread _saveWriter;
        private static volatile bool _saveWriterStopped;

        /// <summary>Queues the state's dirty rows for the save writer. The caller must hold the state lock.</summary>
        private static void QueueSave(RealmStandingState state)
        {
            if (_saveWriterStopped)
            {
                SaveState(state);
                return;
            }

            PendingSaves.TryAdd(state, 0);
            EnsureSaveWriterStarted();
            SaveSignal.Set();
        }

        /// <summary>
        /// Writes queued saves now, on the calling thread: every account, or only the one named.
        /// Returns false if any write failed and is still queued.
        /// </summary>
        public static bool FlushPendingSaves(string normalizedAccountName = null)
        {
            if (PendingSaves.IsEmpty)
                return true;

            bool allWritten = true;

            foreach (RealmStandingState state in PendingSaves.Keys)
            {
                if (normalizedAccountName != null && !string.Equals(state.AccountName, normalizedAccountName, StringComparison.OrdinalIgnoreCase))
                    continue;

                allWritten &= WritePending(state);
            }

            return allWritten;
        }

        private static bool WritePending(RealmStandingState state)
        {
            // Saved and dequeued under the state lock: an award that lands after the save re-queues
            // the state, and a flush that finds it mid-write waits here until the rows are written.
            lock (state.SyncRoot)
            {
                if (!PendingSaves.ContainsKey(state))
                    return true;

                try
                {
                    SaveState(state);
                }
                catch (Exception e)
                {
                    log.Error($"[REALM_STANDING] Deferred save failed for {state.AccountName}; it stays queued.", e);
                    return false;
                }

                PendingSaves.TryRemove(state, out _);
                return true;
            }
        }

        /// <summary>Called after players are saved during server shutdown. Later awards save inline.</summary>
        public static void ShutdownSaveWriter(TimeSpan timeout)
        {
            Thread writer;
            lock (SaveWriterLifecycleLock)
            {
                _saveWriterStopped = true;
                writer = _saveWriter;
            }

            if (writer != null)
            {
                SaveSignal.Set();
                if (!writer.Join(timeout))
                    log.Error($"[REALM_STANDING] Save writer did not stop within {timeout.TotalSeconds:N0}s.");
            }

            if (!FlushPendingSaves())
                log.Error($"[REALM_STANDING] {PendingSaves.Count} account(s) with unsaved standing points at shutdown.");
        }

        private static void EnsureSaveWriterStarted()
        {
            if (Volatile.Read(ref _saveWriter) != null)
                return;

            lock (SaveWriterLifecycleLock)
            {
                if (_saveWriter != null || _saveWriterStopped)
                    return;

                Thread thread = new(SaveWriterLoop)
                {
                    Name = "RealmStandingWriter",
                    IsBackground = true
                };
                thread.Start();
                Volatile.Write(ref _saveWriter, thread);
            }
        }

        private static void SaveWriterLoop()
        {
            while (true)
            {
                bool stopping = _saveWriterStopped;
                bool allWritten;

                try
                {
                    allWritten = FlushPendingSaves();
                }
                catch (Exception e)
                {
                    log.Error("[REALM_STANDING] Save writer pass failed.", e);
                    allWritten = false;
                }

                if (stopping)
                    return;

                // A failed write is retried after a delay, or sooner when another award arrives.
                if (allWritten)
                    SaveSignal.WaitOne();
                else
                    SaveSignal.WaitOne(SaveRetryDelayMs);
            }
        }

        #endregion Deferred saves

        #endregion Loading and saving

        #region Earning points

        /// <summary>Minimum time two accounts must share a group before it counts as a social contact.</summary>
        public static readonly TimeSpan MinimumSocialContactDuration = TimeSpan.FromMinutes(15);

        /// <summary>
        /// Records points toward the current standing day. Memory only: the nightly rollover is what
        /// decides how many of them reach the standing score.
        /// </summary>
        public static bool AwardPoints(string accountName, eRealm realm, EStandingSource source, int points = 1, GamePlayer notify = null)
        {
            if (!IsEnabled || points <= 0)
                return false;

            int realmId = (int)realm;
            if (!RealmStandingState.IsPlayableRealm(realmId))
                return false;

            RealmStandingState state = GetState(accountName);
            if (state == null)
                return false;

            int dayKey = GetCurrentDayKey();

            lock (state.SyncRoot)
            {
                DBRealmStandingDaily row = state.GetTodayRow(realmId);

                if (row == null || row.EarnDay != dayKey)
                {
                    row = LoadOrCreateDailyRow(state.AccountName, realmId, dayKey);
                    state.SetTodayRow(realmId, row);
                }

                // The attempt counts whether or not it pays out, so a player who keeps at a capped
                // source still sees the day's activity reflected.
                row.Actions++;
                row.UpdatedAt = UtcNow();

                int slot = RealmStandingPolicy.GetCountedSourceSlot(source);
                int limit = RealmStandingPolicy.GetDailyLimit(source);
                int used = 0;

                if (slot >= 0 && limit > 0)
                {
                    used = RealmStandingPolicy.GetSourceCount(row.SourceCounts, row.SourceCounts2, slot);

                    if (used >= limit)
                    {
                        QueueSave(state);
                        return false;
                    }

                    (long counts, long counts2) = RealmStandingPolicy.SetSourceCount(row.SourceCounts, row.SourceCounts2, slot, used + 1);

                    if (slot < RealmStandingPolicy.SlotsPerWord)
                        row.SourceCounts = counts;
                    else
                        row.SourceCounts2 = counts2;
                }

                row.Points += points;

                // Written by the save writer, not here: awards arrive in bursts on the game loop (a
                // keep capture pays every player in range). Reloads and the rollover flush the queue
                // first, so a deferred award can never be read back stale or lost.
                QueueSave(state);
            }

            Announce(state.AccountName, realm, source, points, notify);
            return true;
        }

        /// <summary>Awards one occurrence of a source at the value the policy gives it.</summary>
        public static bool AwardSource(string accountName, eRealm realm, EStandingSource source, GamePlayer notify = null)
        {
            return AwardPoints(accountName, realm, source, RealmStandingPolicy.GetSourcePoints(source), notify);
        }

        /// <summary>Awards one occurrence of a source to the account and realm the player is playing.</summary>
        public static bool AwardSource(GamePlayer player, EStandingSource source)
        {
            if (player?.Client?.Account == null || player.Realm == eRealm.None || !IsAllowedFor(player))
                return false;

            return AwardSource(player.Client.Account.Name, player.Realm, source, player);
        }

        /// <summary>
        /// Awards a source the account may only ever claim once. The key is taken in memory before
        /// anything else, so two threads reaching the same milestone together only pay it out once.
        /// </summary>
        public static bool AwardMilestone(string accountName, eRealm realm, EStandingSource source, string milestoneKey, GamePlayer notify = null)
        {
            if (!IsEnabled || string.IsNullOrWhiteSpace(milestoneKey))
                return false;

            int realmId = (int)realm;
            if (!RealmStandingState.IsPlayableRealm(realmId))
                return false;

            RealmStandingState state = GetState(accountName);
            if (state == null)
                return false;

            lock (state.SyncRoot)
            {
                if (!state.Milestones.Add(milestoneKey))
                    return false;
            }

            int points = RealmStandingPolicy.GetSourcePoints(source);

            GameServer.Database.AddObject(new DBRealmStandingMilestone
            {
                AccountName = state.AccountName,
                MilestoneKey = milestoneKey,
                Realm = (byte)realmId,
                Source = (int)source,
                Points = points,
                AwardedAt = UtcNow()
            });

            return AwardPoints(state.AccountName, realm, source, points, notify);
        }

        /// <summary>Awards a once per account milestone to the account and realm the player is playing.</summary>
        public static bool AwardMilestone(GamePlayer player, EStandingSource source, string milestoneKey)
        {
            if (player?.Client?.Account == null || player.Realm == eRealm.None || !IsAllowedFor(player))
                return false;

            return AwardMilestone(player.Client.Account.Name, player.Realm, source, milestoneKey, player);
        }

        public static string GetZoneExplorationMilestoneKey(ushort zoneId)
        {
            return "zoneexplore:" + zoneId;
        }

        public static string GetZoneNamedMilestoneKey(ushort zoneId)
        {
            return "zonenamed:" + zoneId;
        }

        public static string GetCharacterMilestoneKey(EStandingSource source, string characterId)
        {
            return string.IsNullOrEmpty(characterId) ? null : source.ToString() + ":" + characterId;
        }

        /// <summary>
        /// Whether points for this realm would cost the account the earning run it has going in
        /// another one. Only sources that fire on someone else's schedule need to ask: a crafter
        /// who has moved on to a new realm must not be set back weeks later by an old customer.
        /// </summary>
        public static bool WouldBreakEarnStreak(string accountName, eRealm realm)
        {
            RealmStandingState state = GetState(accountName);

            if (state == null)
                return false;

            int dayKey = GetCurrentDayKey();

            lock (state.SyncRoot)
            {
                int realmEarnedToday = 0;

                for (int candidate = 1; candidate < RealmStandingState.RealmSlots; candidate++)
                {
                    DBRealmStandingDaily row = state.GetTodayRow(candidate);

                    if (row != null && row.EarnDay == dayKey && row.Points > 0)
                    {
                        realmEarnedToday = candidate;
                        break;
                    }
                }

                int activeRealm = RealmStandingPolicy.GetActiveEarnRealm(
                    realmEarnedToday: realmEarnedToday,
                    overflowRealm: state.OverflowRealm,
                    earnDayStreak: state.EarnDayStreak,
                    pendingPoints: state.PendingPoints,
                    overflowPoints: state.OverflowPoints);

                return RealmStandingPolicy.WouldBreakEarnStreak((int)realm, activeRealm);
            }
        }

        /// <summary>Tells the player what they were just paid for, while the testing switch is on.</summary>
        private static void Announce(string normalizedAccountName, eRealm realm, EStandingSource source, int points, GamePlayer notify)
        {
            if (!Properties.REALM_STANDING_ANNOUNCE_POINTS)
                return;

            GamePlayer target = notify;

            if (target == null || !string.Equals(NormalizeAccountName(target.Client?.Account?.Name), normalizedAccountName, StringComparison.OrdinalIgnoreCase))
                target = FindOnlinePlayer(normalizedAccountName);

            target?.Out.SendMessage(
                $"You gain realm standing point(s) in {GlobalConstants.RealmToName(realm)} for {RealmStandingPolicy.GetSourceName(source)}.",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);
        }

        /// <summary>The character an account is currently playing, or null when it is not logged in.</summary>
        public static GamePlayer FindOnlinePlayer(string accountName)
        {
            string normalized = NormalizeAccountName(accountName);

            if (normalized.Length == 0)
                return null;

            foreach (GameClient client in ClientService.Instance.GetClients())
            {
                if (client?.Player == null)
                    continue;

                if (string.Equals(NormalizeAccountName(client.Account?.Name), normalized, StringComparison.OrdinalIgnoreCase))
                    return client.Player;
            }

            return null;
        }

        private static DBRealmStandingDaily LoadOrCreateDailyRow(string normalizedAccountName, int realm, int dayKey)
        {
            DBRealmStandingDaily row = GameServer.Database.SelectObject<DBRealmStandingDaily>(
                DB.Column(nameof(DBRealmStandingDaily.AccountName)).IsEqualTo(normalizedAccountName)
                    .And(DB.Column(nameof(DBRealmStandingDaily.Realm)).IsEqualTo((byte)realm))
                    .And(DB.Column(nameof(DBRealmStandingDaily.EarnDay)).IsEqualTo(dayKey)));

            if (row != null)
                return row;

            row = new DBRealmStandingDaily
            {
                AccountName = normalizedAccountName,
                Realm = (byte)realm,
                EarnDay = dayKey,
                UpdatedAt = UtcNow()
            };

            GameServer.Database.AddObject(row);
            return row;
        }

        /// <summary>Runs the device conflict check for a player who just entered the world.</summary>
        public static void RecordWorldEntry(GamePlayer player)
        {
            if (player?.Client?.Account == null || player.Realm == eRealm.None || !IsAllowedFor(player))
                return;

            RealmStandingDeviceService.RecordForeignRealmPlay(player.Client.Account.Name, player.Realm, player);
        }

        internal static string GetContactKey(int realm, string contactAccountName)
        {
            return realm + ":" + NormalizeAccountName(contactAccountName);
        }

        #endregion Earning points

        #region Social contacts

        private struct StandingGroupMember
        {
            public string AccountName;
            public int Realm;
            public DateTime? JoinedAt;
            public GamePlayer Player;
        }

        /// <summary>
        /// Awards the new contact source. Called whenever a group changes, so it stays off the
        /// database: contacts are held in the cached account state and only a genuinely new pair
        /// writes a row.
        /// </summary>
        public static void TrackSocialContacts(IEnumerable<GamePlayer> members, IReadOnlyDictionary<string, DateTime> joinedAtByAccount = null)
        {
            if (!IsEnabled || members == null)
                return;

            List<StandingGroupMember> group = new();

            foreach (GamePlayer member in members)
            {
                if (member?.Client?.Account == null || !IsAllowedFor(member))
                    continue;

                int realm = (int)member.Realm;
                if (!RealmStandingState.IsPlayableRealm(realm))
                    continue;

                string accountName = NormalizeAccountName(member.Client.Account.Name);
                if (accountName.Length == 0 || ContainsAccount(group, accountName))
                    continue;

                group.Add(new StandingGroupMember
                {
                    AccountName = accountName,
                    Realm = realm,
                    JoinedAt = GetJoinedAt(joinedAtByAccount, accountName),
                    Player = member
                });
            }

            if (group.Count < 2)
                return;

            DateTime now = UtcNow();

            for (int index = 0; index < group.Count; index++)
            {
                StandingGroupMember member = group[index];
                RealmStandingState state = GetState(member.AccountName);

                if (state == null)
                    continue;

                for (int otherIndex = 0; otherIndex < group.Count; otherIndex++)
                {
                    if (otherIndex == index)
                        continue;

                    StandingGroupMember other = group[otherIndex];

                    if (other.Realm != member.Realm || !HasEnoughSharedGroupTime(member, other, now))
                        continue;

                    TryRecordContact(state, member, other, now);
                }
            }
        }

        private static bool ContainsAccount(List<StandingGroupMember> group, string accountName)
        {
            for (int index = 0; index < group.Count; index++)
            {
                if (string.Equals(group[index].AccountName, accountName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static void TryRecordContact(RealmStandingState state, in StandingGroupMember member, in StandingGroupMember contact, DateTime now)
        {
            string contactKey = GetContactKey(member.Realm, contact.AccountName);

            lock (state.SyncRoot)
            {
                if (!state.Contacts.Add(contactKey))
                    return;
            }

            // A pair is only spent once it has actually paid. Anything that refuses the points hands
            // the contact back, because a recorded pair never pays again and the player would have
            // lost it without ever being told.
            if (!AwardPoints(member.AccountName, (eRealm)member.Realm, EStandingSource.NewContact, notify: member.Player))
            {
                lock (state.SyncRoot)
                {
                    state.Contacts.Remove(contactKey);
                }

                return;
            }

            GameServer.Database.AddObject(new DBRealmStandingContact
            {
                AccountName = member.AccountName,
                ContactAccountName = contact.AccountName,
                Realm = (byte)member.Realm,
                FirstGroupedAt = now,
                LastGroupedAt = now,
                GroupCount = 1
            });
        }

        private static bool HasEnoughSharedGroupTime(in StandingGroupMember member, in StandingGroupMember other, DateTime now)
        {
            if (!member.JoinedAt.HasValue || !other.JoinedAt.HasValue)
                return true;

            DateTime sharedSince = member.JoinedAt.Value > other.JoinedAt.Value ? member.JoinedAt.Value : other.JoinedAt.Value;
            return now - sharedSince >= MinimumSocialContactDuration;
        }

        private static DateTime? GetJoinedAt(IReadOnlyDictionary<string, DateTime> joinedAtByAccount, string accountName)
        {
            if (joinedAtByAccount == null)
                return null;

            return joinedAtByAccount.TryGetValue(accountName, out DateTime joinedAt) ? joinedAt : null;
        }

        #endregion Social contacts

        #region Decisions

        /// <summary>Spends the owed decision on climbing one rank and picking that rank's bonus.</summary>
        public static RealmStandingResult TryAdvance(string accountName, eRealm realm, string bonusText)
        {
            if (!IsEnabled)
                return RealmStandingResult.Fail(DisabledMessage);

            int realmId = (int)realm;
            RealmStandingState state = GetState(accountName);

            if (state == null || !RealmStandingState.IsPlayableRealm(realmId))
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                if (state.IsFlexible)
                    return RealmStandingResult.Fail(FlexibleChoiceMessage);

                DBRealmStanding row = GetOrCreateRow(state, realmId);
                StandingRolloverSettings settings = Settings;
                int maxRank = RealmStandingPolicy.GetMaxReachableRank(state.SwornRealm, realmId, settings);

                if (!RealmStandingPolicy.CanAdvance(row.Rank, row.PendingDecision, maxRank, out string blocked))
                    return RealmStandingResult.Fail(blocked);

                if (TryGetUnchosenRank(state, realmId, row.Rank, out int unchosenRank))
                    return RealmStandingResult.Fail($"Choose your rank {unchosenRank} bonus first with /standing choose {unchosenRank} <bonus>.");

                int newRank = row.Rank + 1;
                StandingBonusGrant grant = default;
                bool hasChoice = RealmStandingCatalog.HasChoices(newRank);

                if (hasChoice)
                {
                    if (!RealmStandingCatalog.TryParseBonus(bonusText, newRank, out EStandingBonus bonus)
                        || !RealmStandingCatalog.TryGetChoice(newRank, bonus, out grant))
                    {
                        return RealmStandingResult.Fail(DescribeChoices(newRank));
                    }

                    UpsertChoice(state, realmId, newRank, bonus);
                }

                row.Rank = newRank;
                row.PendingDecision = false;
                row.UpdatedAt = UtcNow();

                state.RebuildBonuses(realmId);
                SaveState(state);
                OnStandingChanged(state.AccountName);

                string rankText = $"You are now {RealmStandingCatalog.GetRankName(newRank)} in {GlobalConstants.RealmToName(realm)}.";
                return RealmStandingResult.Ok(hasChoice
                    ? $"{rankText} You gained {RealmStandingCatalog.GetShortLabel(grant)}."
                    : rankText);
            }
        }

        /// <summary>
        /// Sets the bonus for a rank already earned. A rank that was never picked is free, because
        /// the pick was paid for by the rank up that granted it; replacing a pick spends a change
        /// bought with <see cref="TryBuyChoiceChange"/> and fails without one.
        /// </summary>
        public static RealmStandingResult TryChooseBonus(string accountName, eRealm realm, int rank, string bonusText)
        {
            if (!IsEnabled)
                return RealmStandingResult.Fail(DisabledMessage);

            int realmId = (int)realm;
            RealmStandingState state = GetState(accountName);

            if (state == null || !RealmStandingState.IsPlayableRealm(realmId))
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                if (state.IsFlexible)
                    return RealmStandingResult.Fail(FlexibleChoiceMessage);

                DBRealmStanding row = GetOrCreateRow(state, realmId);
                EStandingBonus existing = state.GetChoice(realmId, rank);
                bool spendsChange = existing != EStandingBonus.None;

                if (!RealmStandingPolicy.CanChooseBonus(
                    targetRank: rank,
                    currentRank: row.Rank,
                    hasExistingChoice: spendsChange,
                    hasChangeCredit: state.HasChangeCredit(realmId, rank),
                    reason: out string blocked))
                {
                    return RealmStandingResult.Fail(blocked);
                }

                if (!RealmStandingCatalog.TryParseBonus(bonusText, rank, out EStandingBonus bonus)
                    || !RealmStandingCatalog.TryGetChoice(rank, bonus, out StandingBonusGrant grant))
                {
                    return RealmStandingResult.Fail(DescribeChoices(rank));
                }

                // Refusing this keeps the bought change unspent rather than burning it on nothing.
                if (existing == bonus)
                    return RealmStandingResult.Fail($"Rank {rank} is already set to {RealmStandingCatalog.GetBonusName(bonus)}.");

                UpsertChoice(state, realmId, rank, bonus, clearChangeCredit: spendsChange);
                row.UpdatedAt = UtcNow();

                state.RebuildBonuses(realmId);
                SaveState(state);
                OnStandingChanged(state.AccountName);

                string changed = $"Your rank {rank} realm standing bonus in {GlobalConstants.RealmToName(realm)} is now {RealmStandingCatalog.GetShortLabel(grant)}.";
                return RealmStandingResult.Ok(spendsChange
                    ? $"{changed} The change you bought for that rank is spent."
                    : changed);
            }
        }

        /// <summary>The bonus chosen at one rank, or None when the rank was never picked.</summary>
        public static EStandingBonus GetChosenBonus(string accountName, eRealm realm, int rank)
        {
            RealmStandingState state = GetState(accountName);
            return state == null ? EStandingBonus.None : state.GetChoice((int)realm, rank);
        }

        /// <summary>
        /// Quotes what changing a rank's bonus would cost this player, taking nothing. The command
        /// asks for this to build its confirmation, so the price the player agrees to and the price
        /// <see cref="TryBuyChoiceChange"/> takes come from the same rule.
        /// </summary>
        public static bool TryQuoteChoiceChange(GamePlayer player, eRealm realm, int rank, out long cost, out string reason)
        {
            cost = 0;

            if (!IsEnabled)
            {
                reason = DisabledMessage;
                return false;
            }

            int realmId = (int)realm;
            RealmStandingState state = player == null ? null : GetState(player.Client?.Account?.Name);

            if (state == null || !RealmStandingState.IsPlayableRealm(realmId))
            {
                reason = "No realm standing was found.";
                return false;
            }

            lock (state.SyncRoot)
            {
                if (state.IsFlexible)
                {
                    reason = FlexibleChoiceMessage;
                    return false;
                }

                return RealmStandingPolicy.CanBuyChoiceChange(
                    targetRank: rank,
                    currentRank: state.GetRank(realmId),
                    hasExistingChoice: state.GetChoice(realmId, rank) != EStandingBonus.None,
                    hasChangeCredit: state.HasChangeCredit(realmId, rank),
                    money: player.GetCurrentMoney(),
                    cost: out cost,
                    reason: out reason);
            }
        }

        /// <summary>
        /// Buys the right to change the bonus chosen at one rank. The coin comes off the character
        /// the player is on, and the change is banked on the rank until it is spent, so a purchase
        /// survives a logout and can never be taken twice for the same rank.
        /// </summary>
        public static RealmStandingResult TryBuyChoiceChange(GamePlayer player, eRealm realm, int rank)
        {
            if (!IsEnabled)
                return RealmStandingResult.Fail(DisabledMessage);

            if (player == null)
                return RealmStandingResult.Fail("Log in to a character to buy a realm standing change.");

            int realmId = (int)realm;
            RealmStandingState state = GetState(player.Client?.Account?.Name);

            if (state == null || !RealmStandingState.IsPlayableRealm(realmId))
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                if (state.IsFlexible)
                    return RealmStandingResult.Fail(FlexibleChoiceMessage);

                DBRealmStanding row = GetOrCreateRow(state, realmId);

                if (!RealmStandingPolicy.CanBuyChoiceChange(
                    targetRank: rank,
                    currentRank: row.Rank,
                    hasExistingChoice: state.GetChoice(realmId, rank) != EStandingBonus.None,
                    hasChangeCredit: state.HasChangeCredit(realmId, rank),
                    money: player.GetCurrentMoney(),
                    cost: out long cost,
                    reason: out string blocked))
                {
                    return RealmStandingResult.Fail(blocked);
                }

                // The choice row is guaranteed here: the check above refuses a rank never picked.
                if (!state.TryGetChoiceRow(realmId, rank, out DBRealmStandingChoice choice))
                    return RealmStandingResult.Fail($"You have not chosen a rank {rank} bonus yet, so there is nothing to change.");

                if (!player.RemoveMoney(EMoneySink.RealmStanding, cost))
                    return RealmStandingResult.Fail($"Changing your rank {rank} choice costs {Money.GetString(cost)}, which you do not have.");

                InventoryLogging.LogInventoryAction(player, "(realm standing)", eInventoryActionType.Merchant, cost);

                choice.ChangeCredit = true;
                choice.ChangeBoughtAt = UtcNow();
                state.SetChoiceRow(choice);
                row.UpdatedAt = UtcNow();

                SaveState(state);
                OnStandingChanged(state.AccountName);

                return RealmStandingResult.Ok(
                    $"You pay {Money.GetString(cost)}. You may now change your rank {rank} bonus in {GlobalConstants.RealmToName(realm)} with /standing choose {rank} <bonus>.");
            }
        }

        /// <summary>Finds the lowest earned rank whose bonus has not been picked yet.</summary>
        private static bool TryGetUnchosenRank(RealmStandingState state, int realm, int currentRank, out int rank)
        {
            for (rank = 1; rank <= currentRank; rank++)
            {
                if (RealmStandingCatalog.HasChoices(rank) && state.GetChoice(realm, rank) == EStandingBonus.None)
                    return true;
            }

            rank = 0;
            return false;
        }

        private static void UpsertChoice(RealmStandingState state, int realm, int rank, EStandingBonus bonus, bool clearChangeCredit = false)
        {
            DateTime now = UtcNow();

            if (state.TryGetChoiceRow(realm, rank, out DBRealmStandingChoice existing))
            {
                existing.BonusId = (int)bonus;
                existing.ChosenAt = now;

                if (clearChangeCredit)
                    existing.ChangeCredit = false;

                state.SetChoiceRow(existing);
                return;
            }

            DBRealmStandingChoice choice = new()
            {
                AccountName = state.AccountName,
                Realm = (byte)realm,
                Rank = rank,
                BonusId = (int)bonus,
                ChosenAt = now
            };

            GameServer.Database.AddObject(choice);
            state.SetChoiceRow(choice);
        }

        /// <summary>Lists the options at a rank, used whenever a choice argument does not resolve.</summary>
        public static string DescribeChoices(int rank)
        {
            IReadOnlyList<StandingBonusGrant> choices = RealmStandingCatalog.GetChoices(rank);

            if (choices.Count == 0)
                return $"Rank {rank} offers no bonus choices.";

            System.Text.StringBuilder builder = new();
            builder.Append("Rank ").Append(rank).Append(" choices: ");

            for (int index = 0; index < choices.Count; index++)
            {
                if (index > 0)
                    builder.Append(", ");

                builder.Append(index + 1).Append(") ").Append(RealmStandingCatalog.GetShortLabel(choices[index]));
            }

            return builder.ToString();
        }


        /// <summary>
        /// Lets systems whose unlocks depend on standing catch up after a rank or oath change. The
        /// third spec slot is one such unlock, and its rows must exist before the player can use it.
        /// </summary>
        private static void OnStandingChanged(string normalizedAccountName)
        {
            foreach (GameClient client in ClientService.Instance.GetClients())
            {
                if (client?.Player is not BTPlayer player)
                    continue;

                if (!string.Equals(NormalizeAccountName(client.Account?.Name), normalizedAccountName, StringComparison.OrdinalIgnoreCase))
                    continue;

                SpecSwapService.EnsureUnlockedSpecRows(player);

                // A rank lost to a forsaken oath or a staff correction takes the title with it.
                RealmStandingTitles.Sync(player);

                // The realm standing summon line is held by a specialization that reads the
                // bonus table, so the spells appear or vanish as soon as the list is rebuilt.
                player.Out.SendUpdatePlayerSkills(true);
            }
        }
        #endregion Decisions

        #region Oaths

        internal const string DisabledMessage = "Realm standing is currently disabled.";

        /// <summary>Why a flexible account is turned away from every path that picks a bonus.</summary>
        internal const string FlexibleChoiceMessage =
            "Your standing is flexible, so your ranks and their bonuses arrive on their own. Return to neutral standing with /standing neutral if you want to choose them.";

        /// <summary>
        /// Swears the account to a realm, unlocking the ranks above the unsworn ceiling. The other
        /// two realms fall back to what an unsworn account could have reached on its own, keeping
        /// the choices made up to that ceiling. An account overflow tied to one of those realms is
        /// cleared with them; one tied to the realm being sworn to survives the oath.
        /// </summary>
        public static RealmStandingResult TrySwear(string accountName, eRealm realm)
        {
            if (!IsEnabled)
                return RealmStandingResult.Fail(DisabledMessage);

            int realmId = (int)realm;
            RealmStandingState state = GetState(accountName);

            if (state == null || !RealmStandingState.IsPlayableRealm(realmId))
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                DateTime now = UtcNow();
                StandingRolloverSettings settings = Settings;

                if (!RealmStandingPolicy.CanSwear(
                    swornRealm: state.SwornRealm,
                    isFlexible: state.IsFlexible,
                    rank: state.GetRank(realmId),
                    canSwearAgainAt: state.CanSwearAgainAt,
                    canChangeModeAt: state.CanChangeModeAt,
                    now: now,
                    playerRealm: realmId,
                    reason: out string blocked))
                {
                    return RealmStandingResult.Fail(blocked);
                }

                for (int otherRealm = 1; otherRealm < RealmStandingState.RealmSlots; otherRealm++)
                {
                    if (otherRealm == realmId)
                        continue;

                    ClampRealmToUnsworn(state, otherRealm, settings);
                }

                // Only a bank belonging to a realm this oath just clamped is lost with it. Swearing
                // to the realm the account has been earning for keeps its streak and overflow.
                if (state.OverflowRealm != realmId)
                    ClearOverflow(state);

                state.Account.SwornRealm = (byte)realmId;
                state.Account.StandingMode = (byte)EStandingMode.Neutral;
                state.Account.SwornAt = now;
                state.Account.UpdatedAt = now;

                state.RebuildAllBonuses();
                SaveState(state);
                OnStandingChanged(state.AccountName);

                LoyalistChatService.AnnouncePledge(state.AccountName, realm);

                return RealmStandingResult.Ok(
                    $"You have sworn loyalty to {GlobalConstants.RealmToName(realm)}. Your standing in the other realms falls back to {RealmStandingCatalog.GetRankName(settings.UnswornMaxRank)}, and you may no longer play them without forsaking this oath.");
            }
        }

        /// <summary>
        /// Breaks the oath. The sworn realm keeps only what an unsworn account could have earned,
        /// its choices up to that ceiling survive, and a cooldown runs before any new oath.
        /// </summary>
        public static RealmStandingResult TryForsake(string accountName)
        {
            if (!IsEnabled)
                return RealmStandingResult.Fail(DisabledMessage);

            RealmStandingState state = GetState(accountName);

            if (state == null)
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                if (!RealmStandingPolicy.CanForsake(state.SwornRealm, out string blocked))
                    return RealmStandingResult.Fail(blocked);

                DateTime now = UtcNow();
                StandingRolloverSettings settings = Settings;
                int realmId = state.SwornRealm;
                eRealm realm = (eRealm)realmId;

                DBRealmStanding row = GetOrCreateRow(state, realmId);
                ClampRealmToUnsworn(state, realmId, settings);
                ClearOverflow(state);

                state.Account.SwornRealm = 0;
                state.Account.StandingMode = (byte)EStandingMode.Neutral;
                state.Account.ForsakenAt = now;
                state.Account.CanSwearAgainAt = now.AddDays(Math.Max(0, Properties.REALM_STANDING_RESWEAR_COOLDOWN_DAYS));

                // A broken oath lands in neutral standing and settles there before it can move
                // again, so forsaking cannot be used as a shortcut into flexible standing.
                state.Account.CanChangeModeAt = now.AddDays(ModeCooldownDays);
                state.Account.UpdatedAt = now;

                state.RebuildBonuses(realmId);
                SaveState(state);
                OnStandingChanged(state.AccountName);

                return RealmStandingResult.Ok(
                    $"You have forsaken your oath to {GlobalConstants.RealmToName(realm)}. Your standing there is now {RealmStandingCatalog.GetRankName(row.Rank)}, and you may swear a new oath on {state.Account.CanSwearAgainAt:u}.");
            }
        }

        /// <summary>Days a standing has to settle before it may be changed again.</summary>
        private static int ModeCooldownDays => Math.Max(0, Properties.REALM_STANDING_MODE_COOLDOWN_DAYS);

        /// <summary>
        /// Moves the account between neutral and flexible standing.
        ///
        /// Nothing earned is destroyed either way. The choice rows stay exactly where they are and
        /// are simply withheld while the standing is flexible, so a player who comes back to
        /// neutral finds the same bonuses they picked. Overflow, the pre-qualification bank and the
        /// earning streak are untouched: a mode change is not a betrayal of the realm.
        /// </summary>
        /// <param name="bypassChecks">Staff path. Skips the rules but still writes the cooldown.</param>
        public static RealmStandingResult TrySetMode(string accountName, EStandingMode mode, bool bypassChecks = false)
        {
            if (!IsEnabled)
                return RealmStandingResult.Fail(DisabledMessage);

            if (mode == EStandingMode.Sworn)
                return RealmStandingResult.Fail("An oath is sworn with /standing swear, not set as a standing.");

            RealmStandingState state = GetState(accountName);

            if (state == null || state.Account == null)
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                DateTime now = UtcNow();
                bool toFlexible = mode == EStandingMode.Flexible;

                // Refused even on the staff path. Dropping an oath here rather than through forsake
                // would leave the sworn realm holding ranks above the ceiling it may now reach.
                if (state.SwornRealm != 0)
                {
                    return RealmStandingResult.Fail(
                        $"{state.AccountName} is sworn to {GlobalConstants.RealmToName((eRealm)state.SwornRealm)}. Break the oath first.");
                }

                if (!bypassChecks)
                {
                    bool allowed = toFlexible
                        ? RealmStandingPolicy.CanEnterFlexible(state.SwornRealm, state.IsFlexible, state.CanChangeModeAt, now, out string blocked)
                        : RealmStandingPolicy.CanEnterNeutral(state.SwornRealm, state.IsFlexible, state.CanChangeModeAt, now, out blocked);

                    if (!allowed)
                        return RealmStandingResult.Fail(blocked);
                }

                state.Account.StandingMode = (byte)(toFlexible ? EStandingMode.Flexible : EStandingMode.Neutral);
                state.Account.ModeChangedAt = now;
                state.Account.CanChangeModeAt = now.AddDays(ModeCooldownDays);
                state.Account.UpdatedAt = now;

                int taken = toFlexible ? TakeOwedRanks(state) : 0;

                state.RebuildAllBonuses();
                SaveState(state);
                OnStandingChanged(state.AccountName);

                return RealmStandingResult.Ok(BuildModeMessage(state, toFlexible, taken));
            }
        }

        /// <summary>
        /// Grants any rank the account had already filled the bar for but not yet claimed. Flexible
        /// standing owes no decisions, so a decision left over from neutral is paid out rather than
        /// left to freeze the realm forever.
        /// </summary>
        private static int TakeOwedRanks(RealmStandingState state)
        {
            StandingRolloverSettings settings = Settings;
            int taken = 0;

            for (int realm = 1; realm < RealmStandingState.RealmSlots; realm++)
            {
                DBRealmStanding row = state.GetRow(realm);

                if (row == null || !row.PendingDecision)
                    continue;

                StandingRealmSnapshot realmRow = ToSnapshot(row);
                taken += RealmStandingPolicy.ResolvePendingAsFlexible(
                    ref realmRow,
                    RealmStandingPolicy.GetMaxReachableRank(state.SwornRealm, realm, settings));

                WriteBack(row, realmRow);
                row.UpdatedAt = UtcNow();
            }

            return taken;
        }

        private static string BuildModeMessage(RealmStandingState state, bool toFlexible, int ranksTaken)
        {
            string settles = $" You may change your standing again on {state.CanChangeModeAt:u}.";

            if (!toFlexible)
            {
                return "Your realm standing is neutral once more. The bonuses you had chosen are yours again, you choose the bonus at every rank you earn in the future, and you must once more wait "
                    + $"{Properties.REALM_SWITCH_RVR_TIMER_MINUTES} minutes after going into RvR in one realm before you can go into RvR in another.{settles}";
            }

            string granted = ranksTaken == 0
                ? string.Empty
                : $" The {ranksTaken} rank(s) you had earned but not claimed were granted outright.";

            return "Your realm standing is now flexible. You keep every bonus a rank grants on its own and you reach them without choosing anything, the bonuses you had chosen are set aside until you return to neutral, and you need wait only "
                + $"{Properties.REALM_STANDING_FLEXIBLE_RVR_TIMER_MINUTES} minutes after going into RvR in one realm before you can go into RvR in another.{granted}{settles}";
        }

        /// <summary>
        /// Cuts one realm back to what an unsworn account could have reached on its own. The rank
        /// and the choices made at or below the unsworn ceiling survive; anything above it, and any
        /// decision still owed, does not.
        /// </summary>
        private static void ClampRealmToUnsworn(RealmStandingState state, int realm, in StandingRolloverSettings settings)
        {
            DBRealmStanding row = state.GetRow(realm);

            if (row != null)
            {
                row.StandingPoints = RealmStandingPolicy.GetForsakenPoints(row.StandingPoints, settings);
                row.Rank = Math.Min(row.Rank, settings.UnswornMaxRank);
                row.PendingDecision = false;
                row.UpdatedAt = UtcNow();
            }

            RemoveChoicesAboveRank(state, realm, settings.UnswornMaxRank);
        }

        /// <summary>Resets one realm to unranked, deleting its choices from the given rank upward.</summary>
        private static void ClearRealm(RealmStandingState state, int realm, int fromRank)
        {
            DBRealmStanding row = state.GetRow(realm);

            if (row != null)
            {
                row.StandingPoints = 0;
                row.Rank = 0;
                row.PendingDecision = false;
                row.UpdatedAt = UtcNow();
            }

            RemoveChoicesAboveRank(state, realm, fromRank - 1);
        }

        private static void RemoveChoicesAboveRank(RealmStandingState state, int realm, int keepThroughRank)
        {
            for (int rank = keepThroughRank + 1; rank <= RealmStandingCatalog.MaxRank; rank++)
            {
                if (!state.TryGetChoiceRow(realm, rank, out DBRealmStandingChoice choice))
                    continue;

                GameServer.Database.DeleteObject(choice);
                state.RemoveChoiceRow(realm, rank);
            }
        }

        private static void ClearOverflow(RealmStandingState state)
        {
            state.Account.OverflowPoints = 0;
            state.Account.OverflowRealm = 0;
            state.Account.PendingPoints = 0;
            state.Account.EarnDayStreak = 0;
        }

        #endregion Oaths

        #region Realm gates

        /// <summary>Whether this account may play a character of the given realm.</summary>
        public static bool IsCharacterAllowed(GameClient client, DbCoreCharacter character, out string reason)
        {
            reason = null;

            if (!IsEnabled || client?.Account == null || character == null || client.Account.PrivLevel > 1)
                return true;

            RealmStandingState state = GetState(client.Account.Name);
            int swornRealm = state?.SwornRealm ?? 0;

            if (RealmStandingPolicy.IsCharacterAllowed(false, swornRealm, character.Realm))
                return true;

            reason = $"You are sworn to {GlobalConstants.RealmToName((eRealm)swornRealm)}. Use /standing forsake to break your oath.";
            return false;
        }

        /// <summary>The realm the character select screen must be pinned to, if any.</summary>
        public static bool TryGetSwornRealm(GameClient client, out eRealm realm)
        {
            realm = eRealm.None;

            if (!IsEnabled || client?.Account == null || client.Account.PrivLevel > 1)
                return false;

            RealmStandingState state = GetState(client.Account.Name);
            int swornRealm = state?.SwornRealm ?? 0;

            if (swornRealm == 0)
                return false;

            realm = (eRealm)swornRealm;
            return realm >= eRealm._FirstPlayerRealm && realm <= eRealm._LastPlayerRealm;
        }

        /// <summary>Account scoped oath lookup for code with no client, such as the forum route.</summary>
        public static bool TryGetSwornRealm(string accountName, out eRealm realm)
        {
            realm = eRealm.None;

            if (!IsEnabled)
                return false;

            RealmStandingState state = GetState(accountName);
            int swornRealm = state?.SwornRealm ?? 0;

            if (swornRealm == 0)
                return false;

            realm = (eRealm)swornRealm;
            return realm >= eRealm._FirstPlayerRealm && realm <= eRealm._LastPlayerRealm;
        }

        #endregion Realm gates

        #region Staff operations

        /// <summary>Adds points to today's earnings, bypassing the once per day source masks.</summary>
        public static RealmStandingResult AdminGrantPoints(string accountName, eRealm realm, int points)
        {
            if (points <= 0)
                return RealmStandingResult.Fail("Grant a positive number of points.");

            if (!AwardPoints(accountName, realm, EStandingSource.Admin, points))
                return RealmStandingResult.Fail("Could not grant standing points. Check the account name and realm.");

            return RealmStandingResult.Ok($"Granted {points} standing point(s) toward {GlobalConstants.RealmToName(realm)} for today.");
        }

        /// <summary>Takes points off the standing score itself and drops the rank to match.</summary>
        public static RealmStandingResult AdminRemovePoints(string accountName, eRealm realm, int points)
        {
            return MutateRealm(accountName, realm, (state, row) =>
            {
                row.StandingPoints = Math.Max(0, row.StandingPoints - Math.Max(0, points));
                ApplyRankFromPoints(state, row);
                return $"{GlobalConstants.RealmToName(realm)} standing is now {row.StandingPoints} point(s), {RealmStandingCatalog.GetRankName(row.Rank)}.";
            });
        }

        /// <summary>
        /// Grants exactly the points needed to reach the next rank and applies them, deliberately
        /// past the daily cap and without waiting for the earning streak.
        ///
        /// The points go through <see cref="RealmStandingPolicy.ApplyStanding"/> rather than being
        /// written onto the row, so the account ends up owing a real decision and the tester walks
        /// the same /standing advance or /standing choose path a player would.
        /// </summary>
        public static RealmStandingResult AdminUpRank(string accountName, eRealm realm)
        {
            int realmId = (int)realm;
            RealmStandingState state = GetState(accountName);

            if (state == null || !RealmStandingState.IsPlayableRealm(realmId))
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                DBRealmStanding row = GetOrCreateRow(state, realmId);
                StandingRolloverSettings settings = Settings;
                int maxRank = RealmStandingPolicy.GetMaxReachableRank(state.SwornRealm, realmId, settings);

                if (row.PendingDecision)
                    return RealmStandingResult.Fail($"{state.AccountName} already owes a {GlobalConstants.RealmToName(realm)} decision. Resolve it with /standing advance or /standing choose first.");

                if (row.Rank >= maxRank)
                {
                    return RealmStandingResult.Fail(row.Rank >= settings.MaxRank
                        ? $"{GlobalConstants.RealmToName(realm)} is already at the highest rank."
                        : $"{GlobalConstants.RealmToName(realm)} is at the unsworn ceiling of rank {maxRank}. Swear loyalty to it first.");
                }

                int target = RealmStandingCatalog.GetThreshold(row.Rank + 1);
                int granted = Math.Max(1, target - row.StandingPoints);

                StandingAccountSnapshot account = ToSnapshot(state);
                StandingRealmSnapshot realmRow = ToSnapshot(row);

                RealmStandingPolicy.ApplyStanding(ref account, ref realmRow, realmId, granted, settings);

                WriteBack(state, account);
                WriteBack(row, realmRow);
                row.UpdatedAt = UtcNow();

                state.RebuildBonuses(realmId);
                SaveState(state);
                OnStandingChanged(state.AccountName);

                string owed = row.PendingDecision
                    ? " A decision is now owed."
                    : state.IsFlexible
                        ? " Flexible standing took the rank outright, as it owes no decision."
                        : " No decision was armed, which means the rank was already banked.";

                return RealmStandingResult.Ok(
                    $"Granted {granted} {GlobalConstants.RealmToName(realm)} standing point(s), reaching {row.StandingPoints} of {target} for rank {row.Rank + (row.PendingDecision ? 1 : 0)}.{owed}");
            }
        }

        /// <summary>
        /// Drops one rank: the score falls back to the rank below, the choice made at the rank being
        /// lost is deleted, and any owed decision is cleared.
        /// </summary>
        public static RealmStandingResult AdminDownRank(string accountName, eRealm realm)
        {
            return MutateRealm(accountName, realm, (state, row) =>
            {
                if (row.Rank <= 0)
                {
                    row.PendingDecision = false;
                    row.StandingPoints = 0;
                    return $"{GlobalConstants.RealmToName(realm)} is already unranked. Points cleared.";
                }

                int newRank = row.Rank - 1;

                // Keeps 1 through newRank and deletes the rest, which is the rank being lost.
                RemoveChoicesAboveRank(state, row.Realm, newRank);

                row.Rank = newRank;
                row.StandingPoints = RealmStandingCatalog.GetThreshold(newRank);
                row.PendingDecision = false;

                return $"{GlobalConstants.RealmToName(realm)} standing dropped to {RealmStandingCatalog.GetRankName(newRank)} at {row.StandingPoints} point(s). The choice made at the rank above was removed.";
            });
        }

        private static StandingAccountSnapshot ToSnapshot(RealmStandingState state)
        {
            return new StandingAccountSnapshot
            {
                OverflowPoints = state.Account.OverflowPoints,
                OverflowRealm = state.Account.OverflowRealm,
                PendingPoints = state.Account.PendingPoints,
                EarnDayStreak = state.Account.EarnDayStreak,
                SwornRealm = state.Account.SwornRealm,
                IsFlexible = state.IsFlexible
            };
        }

        private static StandingRealmSnapshot ToSnapshot(DBRealmStanding row)
        {
            return new StandingRealmSnapshot
            {
                StandingPoints = row.StandingPoints,
                Rank = row.Rank,
                PendingDecision = row.PendingDecision
            };
        }

        private static void WriteBack(RealmStandingState state, in StandingAccountSnapshot account)
        {
            state.Account.OverflowPoints = account.OverflowPoints;
            state.Account.OverflowRealm = (byte)account.OverflowRealm;
            state.Account.PendingPoints = account.PendingPoints;
            state.Account.EarnDayStreak = account.EarnDayStreak;
            state.Account.UpdatedAt = UtcNow();
        }

        private static void WriteBack(DBRealmStanding row, in StandingRealmSnapshot realmRow)
        {
            row.StandingPoints = realmRow.StandingPoints;
            row.Rank = realmRow.Rank;
            row.PendingDecision = realmRow.PendingDecision;
        }

        public static RealmStandingResult AdminSetOverflow(string accountName, eRealm realm, int points)
        {
            RealmStandingState state = GetState(accountName);

            if (state == null)
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                state.Account.OverflowPoints = Math.Max(0, points);
                state.Account.OverflowRealm = (byte)(int)realm;
                state.Account.UpdatedAt = UtcNow();
                SaveState(state);
            }

            return RealmStandingResult.Ok($"Overflow set to {Math.Max(0, points)} point(s) associated with {GlobalConstants.RealmToName(realm)}.");
        }

        /// <summary>Wipes every trace of standing for an account, including its earning history.</summary>
        public static RealmStandingResult AdminReset(string accountName)
        {
            string normalized = NormalizeAccountName(accountName);

            if (normalized.Length == 0)
                return RealmStandingResult.Fail("Give an account name.");

            RealmStandingState state = GetState(normalized);

            if (state == null)
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                for (int realm = 1; realm < RealmStandingState.RealmSlots; realm++)
                    ClearRealm(state, realm, fromRank: 1);

                ClearOverflow(state);
                state.Account.SwornRealm = 0;
                state.Account.StandingMode = (byte)EStandingMode.Neutral;
                state.Account.ModeChangedAt = default;
                state.Account.CanChangeModeAt = default;
                state.Account.SwornAt = default;
                state.Account.ForsakenAt = default;
                state.Account.CanSwearAgainAt = default;
                state.Account.LastRolloverDay = 0;
                state.Account.UpdatedAt = UtcNow();

                foreach (DBRealmStandingDaily daily in DOLDB<DBRealmStandingDaily>.SelectObjects(
                    DB.Column(nameof(DBRealmStandingDaily.AccountName)).IsEqualTo(normalized)))
                {
                    GameServer.Database.DeleteObject(daily);
                }

                foreach (DBRealmStandingMilestone milestone in DOLDB<DBRealmStandingMilestone>.SelectObjects(
                    DB.Column(nameof(DBRealmStandingMilestone.AccountName)).IsEqualTo(normalized)))
                {
                    GameServer.Database.DeleteObject(milestone);
                }

                state.SetMilestones(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

                for (int realm = 1; realm < RealmStandingState.RealmSlots; realm++)
                    state.SetTodayRow(realm, null);

                state.RebuildAllBonuses();
                SaveState(state);
                OnStandingChanged(state.AccountName);
            }

            States.TryRemove(normalized, out _);
            return RealmStandingResult.Ok($"Realm standing reset for {normalized}.");
        }

        /// <summary>Clears the settling period so a tester can move standings back to back.</summary>
        public static RealmStandingResult AdminClearModeCooldown(string accountName)
        {
            RealmStandingState state = GetState(accountName);

            if (state == null || state.Account == null)
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                state.Account.CanChangeModeAt = default;
                state.Account.CanSwearAgainAt = default;
                state.Account.UpdatedAt = UtcNow();
                SaveState(state);
            }

            return RealmStandingResult.Ok($"{state.AccountName} may change standing and swear again immediately.");
        }

        private static RealmStandingResult MutateRealm(string accountName, eRealm realm, Func<RealmStandingState, DBRealmStanding, string> mutate)
        {
            int realmId = (int)realm;
            RealmStandingState state = GetState(accountName);

            if (state == null || !RealmStandingState.IsPlayableRealm(realmId))
                return RealmStandingResult.Fail("No realm standing was found.");

            lock (state.SyncRoot)
            {
                DBRealmStanding row = GetOrCreateRow(state, realmId);
                string message = mutate(state, row);
                row.UpdatedAt = UtcNow();

                state.RebuildBonuses(realmId);
                SaveState(state);
                OnStandingChanged(state.AccountName);
                return RealmStandingResult.Ok(message);
            }
        }

        /// <summary>Drops the rank to whatever the point total now supports, discarding stale choices.</summary>
        private static void ApplyRankFromPoints(RealmStandingState state, DBRealmStanding row)
        {
            int rank = Math.Min(row.Rank, RealmStandingCatalog.GetRankForPoints(row.StandingPoints));

            if (rank == row.Rank)
                return;

            row.Rank = rank;
            row.PendingDecision = false;
            RemoveChoicesAboveRank(state, row.Realm, rank);
        }

        #endregion Staff operations
    }
}
