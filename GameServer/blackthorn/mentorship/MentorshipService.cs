using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS.Mentorship
{
    /// <summary>
    /// Downlevel mentorship gold. A downleveled player grouped with a genuinely lower level player earns
    /// gold for every minute both take part in group play. Only actions the player starts count (casts,
    /// styles, abilities, starting an attack, quest steps), and only during a fight with a monster that
    /// cons blue or higher, so pets, procs, damage shields and auto-attack at an aggro spot earn nothing.
    /// Travelling together through new areas carries pay for a while. Gold is paid every few minutes.
    ///
    /// Activity hooks may run on client packet threads; the minute tick runs on the game loop.
    /// </summary>
    public static class MentorshipService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private const int TickIntervalMilliseconds = 60 * 1000;
        private const int GroupFightRange = 3000;
        private const int NearbyAttackerRange = 2000;
        private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(15);

        private static readonly ConcurrentDictionary<string, PlayerState> _states = new(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, LedgerCache> _ledgers = new(StringComparer.OrdinalIgnoreCase);
        private static ECSGameTimer _timer;

        /// <summary>Activity and pay state for one character. Survives leaving and re-forming groups and short relogs.</summary>
        internal sealed class PlayerState
        {
            public readonly object Sync = new();
            public long LastQualifyingAction;
            public long LastInput;
            public long TravelCreditUntil;
            public long MacroPauseUntil;
            public readonly Dictionary<string, long> RecentAreas = new(StringComparer.Ordinal);

            // Mentor side, touched only by the tick.
            public double CarryCopper;
            public long QuestCopperCarry;
            public long PendingCopper;
            public int MinutesSincePayout;
            public int BadMinutes;
            public bool Active;
            public bool PauseAnnounced;
            public bool CapAnnounced;
            public double AnnouncedRate;
            public string LastReason;
            public double LastRate;
            public int LastMentors;
            public string LastMentee;
            public DateTime LastSeenUtc = DateTime.UtcNow;
        }

        /// <summary>One mentor account's ledger rows for the last 7 days.</summary>
        private sealed class LedgerCache
        {
            public readonly object Sync = new();
            public volatile bool Loaded;
            public readonly Dictionary<string, DbMentorshipLedger> Rows = new(StringComparer.Ordinal);
            public readonly HashSet<string> Persisted = new(StringComparer.Ordinal);
            public readonly HashSet<string> Dirty = new(StringComparer.Ordinal);
        }

        #region lifecycle

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            _timer ??= new ECSGameTimer(null, Tick, TickIntervalMilliseconds);
            log.Info("[MENTORSHIP] started");
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            foreach (LedgerCache cache in _ledgers.Values)
                FlushLedger(cache, wait: true);
        }

        #endregion

        #region activity hooks

        /// <summary>A Quest Director step moved forward for the player.</summary>
        public static void RecordQuestProgress(GamePlayer player)
        {
            if (!Tracks(player))
                return;

            PlayerState state = GetState(player);
            long now = GameLoop.GameLoopTime;
            lock (state.Sync)
            {
                state.LastInput = now;
                state.LastQualifyingAction = now;
            }
        }

        /// <summary>The player walked into an exploration area. A fresh one gives travel credit.</summary>
        public static void RecordAreaEntered(GamePlayer player, string areaId)
        {
            if (!Tracks(player) || string.IsNullOrEmpty(areaId))
                return;

            MentorshipSettings s = MentorshipSettings.FromProperties();
            PlayerState state = GetState(player);
            long now = GameLoop.GameLoopTime;
            long revisit = s.AreaRevisitMinutes * 60_000L;

            bool fresh;
            bool mentoring;
            lock (state.Sync)
            {
                state.LastInput = now;
                mentoring = state.Active;
                fresh = !state.RecentAreas.TryGetValue(areaId, out long seenAt) || now - seenAt >= revisit;
                state.RecentAreas[areaId] = now;

                if (fresh)
                    state.TravelCreditUntil = Math.Max(state.TravelCreditUntil, now + s.TravelCreditMinutes * 60_000L);

                if (state.RecentAreas.Count > 64)
                {
                    foreach (string stale in state.RecentAreas.Where(kv => now - kv.Value >= revisit).Select(kv => kv.Key).ToList())
                        state.RecentAreas.Remove(stale);
                }
            }

            if (fresh && mentoring)
                SignalQuest(player, TravelSignal, 1);
        }

        /// <summary>The action timing monitor flagged a one-key macro burst for the player.</summary>
        public static void RecordMacroBurst(GamePlayer player)
        {
            int minutes = ServerProperties.Properties.MENTORSHIP_MACRO_PAUSE_MINUTES;
            if (!Tracks(player) || minutes <= 0)
                return;

            PlayerState state = GetState(player);
            lock (state.Sync)
                state.MacroPauseUntil = GameLoop.GameLoopTime + minutes * 60_000L;
        }

        private static bool Tracks(GamePlayer player) =>
            player is BTPlayer and not Commands.FakePlayer && player.ObjectState == GameObject.eObjectState.Active;

        internal static PlayerState GetState(GamePlayer player)
        {
            PlayerState state = _states.GetOrAdd(player.ObjectId, _ => new PlayerState());
            state.LastSeenUtc = DateTime.UtcNow;
            return state;
        }

        /// <summary>
        /// Each minute: the player, or a group member nearby, is fighting a monster that cons at least
        /// blue to the player. That keeps them engaged for the activity grace.
        /// </summary>
        private static void MarkFighting(GamePlayer player, PlayerState state, long now)
        {
            if (!ComputeFight(player))
                return;

            lock (state.Sync)
                state.LastQualifyingAction = now;
        }

        private static bool ComputeFight(GamePlayer player)
        {
            if (IsWorthyFoe(player, player.TargetObject as GameNPC))
                return true;

            List<GamePlayer> members = player.Group?.GetPlayersInTheGroup();
            if (members != null)
            {
                foreach (GamePlayer member in members)
                {
                    if (member == player || member.CurrentRegionID != player.CurrentRegionID || !member.IsWithinRadius(player, GroupFightRange))
                        continue;

                    if (member.InCombat && IsWorthyFoe(player, member.TargetObject as GameNPC))
                        return true;
                }
            }

            // A healer or support player may have no hostile target: look for a monster attacking the group.
            foreach (GameNPC npc in player.GetNPCsInRadius(NearbyAttackerRange))
            {
                if (npc.TargetObject is GamePlayer victim && (victim == player || (members != null && members.Contains(victim)))
                    && npc.InCombat && IsWorthyFoe(player, npc))
                    return true;
            }

            return false;
        }

        private static bool IsWorthyFoe(GamePlayer player, GameNPC npc)
        {
            if (npc == null || !npc.IsAlive || npc.Realm != eRealm.None || npc.Flags.HasFlag(GameNPC.eFlags.PEACE) || npc.Brain is DOL.AI.Brain.IControlledBrain)
                return false;

            return (ConColor) player.GetConLevel(npc) >= ConColor.Blue;
        }

        #endregion

        #region minute tick

        private sealed class Candidate
        {
            public BTPlayer Mentor;
            public PlayerState State;
            public string Reason;
            public double FullRate;
            public BTPlayer BestMentee;
            public double PairFactor = 1;
        }

        private static int Tick(ECSGameTimer timer)
        {
            try
            {
                RunMinute(MentorshipSettings.FromProperties(), GameLoop.GameLoopTime);
            }
            catch (Exception ex)
            {
                log.Error("[MENTORSHIP] tick failed", ex);
            }

            return TickIntervalMilliseconds;
        }

        /// <summary>One minute of mentorship for everyone downleveled. Public so GM tools and tests can step it.</summary>
        public static void RunMinute(MentorshipSettings s, long now)
        {
            PruneStates();

            if (!s.Enabled)
                return;

            HashSet<int> excludedRegions = ParseRegions(ServerProperties.Properties.MENTORSHIP_EXCLUDED_REGIONS);
            List<Candidate> candidates = new();

            foreach (GamePlayer p in ClientService.Instance.GetPlayers())
            {
                if (p is not BTPlayer mentor || mentor is Commands.FakePlayer)
                    continue;

                if (!mentor.HasActiveDownLevel)
                {
                    // Stopped mentoring: pay what is owed now and start fresh next time.
                    if (_states.TryGetValue(mentor.ObjectId, out PlayerState idle))
                    {
                        if (idle.Active || idle.PendingCopper > 0)
                        {
                            Payout(mentor, idle);
                            idle.Active = false;
                            idle.PauseAnnounced = false;
                            idle.MinutesSincePayout = 0;
                        }

                        idle.LastReason = "Not downleveled";
                        idle.LastRate = 0;
                    }

                    continue;
                }

                Candidate c = new() { Mentor = mentor, State = GetState(mentor) };
                c.Reason = Evaluate(c, s, now, excludedRegions);
                candidates.Add(c);
            }

            // Group sharing counts the mentors in each group who qualify this minute.
            Dictionary<Group, int> mentorsPerGroup = new();
            foreach (Candidate c in candidates)
            {
                if (c.Reason == null && c.Mentor.Group != null)
                    mentorsPerGroup[c.Mentor.Group] = mentorsPerGroup.GetValueOrDefault(c.Mentor.Group) + 1;
            }

            foreach (Candidate c in candidates)
            {
                int mentors = c.Mentor.Group != null ? Math.Max(1, mentorsPerGroup.GetValueOrDefault(c.Mentor.Group)) : 1;
                Settle(c, s, mentors);
            }
        }

        /// <summary>Why the mentor earns nothing this minute, or null when they earn.</summary>
        private static string Evaluate(Candidate c, MentorshipSettings s, long now, HashSet<int> excludedRegions)
        {
            BTPlayer mentor = c.Mentor;
            PlayerState ms = c.State;

            if (mentor.HeldDownLevel > 0)
                return "Your downlevel is held by a realm objective";

            int gap = mentor.Level - mentor.DownLevelTo;
            if (gap < s.MinGap)
                return $"Downlevel at least {s.MinGap} levels below your own";

            if (!IsPvEPlace(mentor, excludedRegions))
                return "Only in PvE areas";

            if (!mentor.IsAlive)
                return "You are dead";

            MarkFighting(mentor, ms, now);

            long mentorLastAction, mentorLastInput, mentorTravel, macroUntil;
            lock (ms.Sync)
            {
                mentorLastAction = ms.LastQualifyingAction;
                mentorLastInput = Math.Max(ms.LastInput, mentor.LastPlayerActivityTime);
                mentorTravel = ms.TravelCreditUntil;
                macroUntil = ms.MacroPauseUntil;
            }

            if (macroUntil > now)
                return "Automated input detected";

            if (mentor.Group == null)
                return "Not in a group";

            if (MentorshipPolicy.IsAway(now, mentorLastInput, s))
                return "You are away";

            string menteeReason = "No lower level player in your group";
            bool anyMentee = false;
            bool anyPresent = false;
            bool menteeAutomated = false;
            BTPlayer best = null;
            double bestPair = -1;

            foreach (GamePlayer member in mentor.Group.GetPlayersInTheGroup())
            {
                if (member == mentor || member is not BTPlayer mentee || mentee is Commands.FakePlayer)
                    continue;

                if (mentee.IsActivelyDownleveled || mentee.HasActiveDownLevel)
                    continue;

                if (!MentorshipPolicy.MenteeLevelFits(mentee.Level, mentor.Level, mentor.DownLevelTo, s))
                {
                    if (mentee.Level < mentor.Level)
                        menteeReason = $"Downlevel to within {s.MenteeLevelTolerance} levels of {mentee.Name}";
                    continue;
                }

                if (!mentee.GainXP)
                {
                    menteeReason = $"{mentee.Name} is not gaining experience";
                    continue;
                }

                if (mentee.CurrentRegionID != mentor.CurrentRegionID || !mentee.IsWithinRadius(mentor, s.MenteeRange))
                {
                    menteeReason = $"{mentee.Name} is too far away";
                    continue;
                }

                if (SharesConnection(mentor, mentee, s))
                {
                    menteeReason = $"{mentee.Name} plays from your connection";
                    continue;
                }

                anyMentee = true;
                PlayerState es = GetState(mentee);
                MarkFighting(mentee, es, now);
                long menteeLastAction, menteeLastInput, menteeTravel, menteeMacro;
                lock (es.Sync)
                {
                    menteeLastAction = es.LastQualifyingAction;
                    menteeLastInput = Math.Max(es.LastInput, mentee.LastPlayerActivityTime);
                    menteeTravel = es.TravelCreditUntil;
                    menteeMacro = es.MacroPauseUntil;
                }

                if (menteeMacro > now)
                {
                    menteeAutomated = true;
                    continue;
                }

                if (MentorshipPolicy.IsAway(now, menteeLastInput, s))
                    continue;

                anyPresent = true;

                bool engaged = !s.RequireActivity
                    || (MentorshipPolicy.IsEngaged(now, mentorLastAction, s) && MentorshipPolicy.IsEngaged(now, menteeLastAction, s));
                bool travelling = !engaged && mentee.IsWithinRadius(mentor, s.TravelTogetherRange)
                    && MentorshipPolicy.TravelCounts(now, mentorTravel, menteeTravel, mentorLastAction, menteeLastAction, s);

                if (!engaged && !travelling)
                    continue;

                double pair = MentorshipPolicy.PairFactor(PairMinutesThisWeek(mentor, mentee), s);
                if (pair > bestPair)
                {
                    bestPair = pair;
                    best = mentee;
                }
            }

            if (!anyMentee)
                return menteeReason;

            SignalQuest(mentor, PupilSignal, 1);

            if (!anyPresent)
                return menteeAutomated ? "Automated input detected" : "Your mentee is away";

            if (best == null)
            {
                bool mentorEngaged = MentorshipPolicy.IsEngaged(now, mentorLastAction, s);
                if (!mentorEngaged && mentorTravel > now)
                    return "Travel limit reached";

                return mentorEngaged ? "Mentee not participating" : "No qualifying activity";
            }

            if (bestPair <= 0)
                return "You have mentored this player a lot this week";

            if (MentorshipPolicy.DailyCapReached(MinutesToday(mentor), s))
                return "Daily mentorship limit reached";

            int rr = MentorshipPolicy.RealmRank(mentor.RealmLevel);
            int standing = Math.Max(1, mentor.RealmStanding?.GetRank((int) mentor.Realm) ?? 1);
            c.FullRate = MentorshipPolicy.FullRate(gap, rr, standing, s);
            c.BestMentee = best;
            c.PairFactor = bestPair;
            return c.FullRate > 0 ? null : "No qualifying activity";
        }

        private static void Settle(Candidate c, MentorshipSettings s, int mentors)
        {
            BTPlayer mentor = c.Mentor;
            PlayerState st = c.State;
            double rate = c.Reason == null ? c.FullRate * MentorshipPolicy.GroupFactor(mentors, s) * c.PairFactor : 0;

            st.LastReason = c.Reason;
            st.LastRate = rate;
            st.LastMentors = mentors;
            st.LastMentee = c.BestMentee?.Name;

            if (c.Reason == null && rate > 0)
            {
                st.BadMinutes = 0;
                st.PauseAnnounced = false;

                double perMinute = rate / 60.0;
                if (!st.Active || Math.Abs(perMinute - st.AnnouncedRate) >= Math.Max(0.5, st.AnnouncedRate * 0.1))
                {
                    Send(mentor, $"Mentorship active: {FormatGold(perMinute)} gold/minute");
                    st.AnnouncedRate = perMinute;
                }

                if (!st.Active)
                    SignalQuest(mentor, StartSignal, 1);

                st.Active = true;
                st.CarryCopper += MentorshipPolicy.CopperPerMinute(rate);
                long whole = (long) Math.Floor(st.CarryCopper);
                st.CarryCopper -= whole;
                st.PendingCopper += whole;
                AddLedgerMinute(mentor, c.BestMentee, whole);
            }
            else
            {
                st.BadMinutes++;
                bool capped = c.Reason == "Daily mentorship limit reached";

                if (st.Active && !st.PauseAnnounced && (capped || st.BadMinutes >= Math.Max(1, s.PauseNoticeMinutes)))
                {
                    Send(mentor, $"Mentorship paused: {c.Reason}");
                    st.PauseAnnounced = true;
                    st.Active = false;
                }
            }

            st.MinutesSincePayout++;
            if (st.MinutesSincePayout >= Math.Max(1, s.PayoutMinutes))
            {
                st.MinutesSincePayout = 0;
                Payout(mentor, st);
            }
        }

        private static void Payout(BTPlayer mentor, PlayerState st)
        {
            long copper = st.PendingCopper;
            if (copper <= 0)
                return;

            st.PendingCopper = 0;
            mentor.AddMoney(EMoneySource.Mentorship, copper);
            Send(mentor, $"Mentorship reward: {Money.GetString(copper)} earned");

            // The intro quest counts whole gold earned; the rest carries to the next payout.
            long questCopper = st.QuestCopperCarry + copper;
            int gold = (int) Math.Min(int.MaxValue, questCopper / 10000);
            st.QuestCopperCarry = questCopper - gold * 10000L;
            if (gold > 0)
                SignalQuest(mentor, GoldSignal, gold);

            if (_ledgers.TryGetValue(AccountOf(mentor), out LedgerCache cache))
                FlushLedger(cache, wait: false);
        }

        /// <summary>
        /// Quest Director signals for the mentorship intro quest: a fitting pupil in the group (each minute),
        /// the first paid minute, a new exploration area while earning, and whole gold at each payout.
        /// </summary>
        /// <remarks>They never count as taking part: see <see cref="IsOwnSignal"/>.</remarks>
        public const string StartSignal = "mentorship start";
        public const string GoldSignal = "mentorship gold";
        public const string PupilSignal = "mentorship pupil";
        public const string TravelSignal = "mentorship travel";

        public static bool IsOwnSignal(global::Blackthorn.GS.QuestDirector.QuestDirectorObjectiveSignal signal) =>
            signal.Type == "use-command" && (signal.Target == StartSignal || signal.Target == GoldSignal || signal.Target == PupilSignal || signal.Target == TravelSignal);

        private static void SignalQuest(GamePlayer player, string command, int amount)
        {
            try
            {
                global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.Progress(player,
                    new global::Blackthorn.GS.QuestDirector.QuestDirectorObjectiveSignal("use-command", command, Amount: amount));
            }
            catch (Exception ex)
            {
                log.Error($"[MENTORSHIP] quest signal '{command}' for {player.Name} failed", ex);
            }
        }

        private static void Send(GamePlayer player, string message) =>
            player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);

        private static string FormatGold(double gold) => gold >= 100 ? Math.Round(gold).ToString("0") : gold.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

        private static void PruneStates()
        {
            DateTime cutoff = DateTime.UtcNow - StateLifetime;
            foreach (KeyValuePair<string, PlayerState> kv in _states)
            {
                if (kv.Value.LastSeenUtc < cutoff)
                    _states.TryRemove(kv.Key, out _);
            }
        }

        #endregion

        #region places and connections

        private static bool IsPvEPlace(GamePlayer player, HashSet<int> excludedRegions)
        {
            if (excludedRegions.Contains(player.CurrentRegionID))
                return false;

            Zone zone = player.CurrentZone;
            if (zone == null || zone.IsRvR)
                return false;

            // Not Region.IsFrontier: each realm's homeland and frontier share one region here (240 is all
            // of Midgard, Uppland included), so the zone decides. Region.IsRvR covers the battlegrounds.
            Region region = player.CurrentRegion;
            return region != null && !region.IsRvR;
        }

        private static HashSet<int> ParseRegions(string list)
        {
            HashSet<int> regions = new();
            if (string.IsNullOrWhiteSpace(list))
                return regions;

            foreach (string part in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(part, out int id))
                    regions.Add(id);
            }

            return regions;
        }

        internal static bool SharesConnection(GamePlayer a, GamePlayer b, MentorshipSettings s)
        {
            if (s.BlockSharedIp)
            {
                string ipA = a.Client?.TcpEndpointAddress;
                string ipB = b.Client?.TcpEndpointAddress;
                if (!string.IsNullOrEmpty(ipA) && string.Equals(ipA, ipB, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            if (s.BlockSharedDevice
                && AccountDeviceIdentityService.TryGetLatestHwid(AccountOf(a), out string hwidA)
                && AccountDeviceIdentityService.TryGetLatestHwid(AccountOf(b), out string hwidB)
                && string.Equals(hwidA, hwidB, StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        private static string AccountOf(GamePlayer player) => player.Client?.Account?.Name ?? player.AccountName ?? string.Empty;

        #endregion

        #region ledger

        private static string Today => DateTime.UtcNow.ToString("yyyy-MM-dd");

        private static LedgerCache GetLedger(GamePlayer mentor)
        {
            string account = AccountOf(mentor);
            LedgerCache cache = _ledgers.GetOrAdd(account, _ => new LedgerCache());

            if (!cache.Loaded)
            {
                lock (cache.Sync)
                {
                    if (!cache.Loaded)
                    {
                        cache.Loaded = true; // set first so only one load runs
                        Task.Run(() => LoadLedger(account, cache));
                    }
                }
            }

            return cache;
        }

        private static void LoadLedger(string account, LedgerCache cache)
        {
            try
            {
                string since = DateTime.UtcNow.AddDays(-6).ToString("yyyy-MM-dd");
                IList<DbMentorshipLedger> rows = GameServer.Database.SelectObjects<DbMentorshipLedger>(
                    DB.Column(nameof(DbMentorshipLedger.MentorAccount)).IsEqualTo(account)
                        .And(DB.Column(nameof(DbMentorshipLedger.Day)).IsGreaterOrEqualTo(since)));

                lock (cache.Sync)
                {
                    foreach (DbMentorshipLedger row in rows)
                    {
                        cache.Persisted.Add(row.LedgerId);
                        if (cache.Rows.TryGetValue(row.LedgerId, out DbMentorshipLedger live))
                        {
                            // Minutes added while loading sit on top of what was saved.
                            live.Minutes += row.Minutes;
                            live.Copper += row.Copper;
                            cache.Dirty.Add(row.LedgerId);
                        }
                        else
                            cache.Rows[row.LedgerId] = row;
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error($"[MENTORSHIP] loading ledger for {account} failed", ex);
            }
        }

        private static void AddLedgerMinute(GamePlayer mentor, GamePlayer mentee, long copper)
        {
            if (mentee == null)
                return;

            LedgerCache cache = GetLedger(mentor);
            string mentorAccount = AccountOf(mentor);
            string menteeAccount = AccountOf(mentee);
            string day = Today;
            string id = DbMentorshipLedger.MakeId(mentorAccount, menteeAccount, day);

            lock (cache.Sync)
            {
                if (!cache.Rows.TryGetValue(id, out DbMentorshipLedger row))
                {
                    row = new DbMentorshipLedger { LedgerId = id, MentorAccount = mentorAccount, MenteeAccount = menteeAccount, Day = day };
                    cache.Rows[id] = row;
                }

                row.Minutes++;
                row.Copper += copper;
                row.UpdatedAt = DateTime.UtcNow;
                cache.Dirty.Add(id);
            }
        }

        internal static int MinutesToday(GamePlayer mentor)
        {
            LedgerCache cache = GetLedger(mentor);
            string day = Today;
            lock (cache.Sync)
                return cache.Rows.Values.Where(r => r.Day == day).Sum(r => r.Minutes);
        }

        internal static int PairMinutesThisWeek(GamePlayer mentor, GamePlayer mentee)
        {
            LedgerCache cache = GetLedger(mentor);
            string menteeAccount = AccountOf(mentee);
            string since = DateTime.UtcNow.AddDays(-6).ToString("yyyy-MM-dd");
            lock (cache.Sync)
            {
                return cache.Rows.Values
                    .Where(r => string.Equals(r.MenteeAccount, menteeAccount, StringComparison.OrdinalIgnoreCase) && string.CompareOrdinal(r.Day, since) >= 0)
                    .Sum(r => r.Minutes);
            }
        }

        private static void FlushLedger(LedgerCache cache, bool wait)
        {
            List<(bool add, DbMentorshipLedger row)> writes = new();
            lock (cache.Sync)
            {
                foreach (string id in cache.Dirty)
                {
                    if (!cache.Rows.TryGetValue(id, out DbMentorshipLedger row))
                        continue;

                    bool add = cache.Persisted.Add(id);
                    writes.Add((add, row.CopyForWrite()));
                }

                cache.Dirty.Clear();
            }

            if (writes.Count == 0)
                return;

            Task task = Task.Run(() =>
            {
                foreach ((bool add, DbMentorshipLedger row) in writes)
                {
                    try
                    {
                        if (add)
                            GameServer.Database.AddObject(row);
                        else
                            GameServer.Database.SaveObject(row);
                    }
                    catch (Exception ex)
                    {
                        log.Error($"[MENTORSHIP] saving ledger row {row.LedgerId} failed", ex);
                    }
                }
            });

            if (wait)
                task.Wait(TimeSpan.FromSeconds(10));
        }

        #endregion

        #region GM report

        /// <summary>A short report on a player's mentorship state for GMs and tests.</summary>
        public static IEnumerable<string> Describe(GamePlayer player)
        {
            if (player == null)
                yield break;

            MentorshipSettings s = MentorshipSettings.FromProperties();
            PlayerState st = GetState(player);
            long now = GameLoop.GameLoopTime;
            long lastAction, lastInput, travel, macro;
            lock (st.Sync)
            {
                lastAction = st.LastQualifyingAction;
                lastInput = Math.Max(st.LastInput, player.LastPlayerActivityTime);
                travel = st.TravelCreditUntil;
                macro = st.MacroPauseUntil;
            }

            string Ago(long t) => t <= 0 ? "never" : $"{(now - t) / 1000}s ago";

            yield return $"[mentorship] {player.Name}: level {player.Level}, downlevel {player.DownLevelTo} (active {player.HasActiveDownLevel}), RR{MentorshipPolicy.RealmRank(player.RealmLevel)}, standing {(player as BTPlayer)?.RealmStanding?.GetRank((int) player.Realm) ?? 0}";
            yield return $"[mentorship] last qualifying action {Ago(lastAction)} (engaged {MentorshipPolicy.IsEngaged(now, lastAction, s)}), last input {Ago(lastInput)} (away {MentorshipPolicy.IsAway(now, lastInput, s)})";
            yield return $"[mentorship] place: region {player.CurrentRegionID} (rvr {player.CurrentRegion?.IsRvR}, frontier {player.CurrentRegion?.IsFrontier}), zone {player.CurrentZone?.ID} {player.CurrentZone?.Description} (rvr {player.CurrentZone?.IsRvR}), PvE for mentorship {IsPvEPlace(player, ParseRegions(ServerProperties.Properties.MENTORSHIP_EXCLUDED_REGIONS))}";
            yield return $"[mentorship] travel credit {(travel > now ? $"{(travel - now) / 1000}s left" : "none")}, macro pause {(macro > now ? $"{(macro - now) / 1000}s left" : "none")}";
            yield return $"[mentorship] last minute: {(st.LastReason == null && st.LastRate > 0 ? $"earning {st.LastRate:0.#} g/hr with {st.LastMentee}, {st.LastMentors} mentor(s)" : $"not earning: {st.LastReason ?? "not evaluated yet"}")}";
            yield return $"[mentorship] pending {Money.GetString(st.PendingCopper)}, next payout in {Math.Max(0, s.PayoutMinutes - st.MinutesSincePayout)} min, today {MinutesToday(player)} min";
        }

        /// <summary>Forgets a player's activity and pay state, for tests.</summary>
        public static void Reset(GamePlayer player)
        {
            if (player != null)
                _states.TryRemove(player.ObjectId, out _);
        }

        #endregion
    }
}
