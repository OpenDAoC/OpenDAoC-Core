using DOL.Database;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    public enum SiegeAwardState
    {
        Active = 0,
        /// <summary>A new siege of the same keep breached the inner door; waiting for its outcome.</summary>
        Suspended = 1,
        /// <summary>No longer set: sitting out a later siege the realm held keeps the schedule going. Kept for old rows.</summary>
        Ended = 2,
        /// <summary>The player's realm lost the keep in a later qualifying siege.</summary>
        Cancelled = 3,
        Complete = 4,
    }

    /// <summary>
    /// Tracks keep sieges and pays the personal siege participation award.
    ///
    /// A siege starts when a keep (not a tower or battleground keep) drops into combat and ends when
    /// it is captured or combat lapses with it still held. Everybody who fights around it, captures or
    /// refreshes its linked camp or scouting post, delivers battlefield supplies to it, or builds siege
    /// for it earns participation points; <see cref="QualifyingPoints"/> qualifies for the award:
    ///
    ///   100 RP x the keep's level when the siege began, +50% if your realm holds the keep at the end,
    ///   +25% if you are in the guild that claims it (in the guild at claim time, first claim within
    ///   <see cref="ClaimWindow"/> of the end; later claim changes do not move the bonus), or +10% if
    ///   your guild is allied with that guild instead.
    ///
    /// Paid in ten hourly installments (installment k pays floor(total*k/10) minus what was paid, so
    /// the total is exact even when the guild bonus lands mid-schedule). Installments due while the
    /// player is offline accrue and are delivered at login, flat (no rested bonus).
    ///
    /// When a later siege of the same keep breaches the inner door, the keep's open schedules are
    /// suspended until it ends. If the player's realm still holds the keep, their older schedules
    /// resume (and a new award stacks if they fought again); if it lost the keep, older schedules are
    /// cancelled. Taking part again is not required to keep an award going. Earned installments are
    /// never taken back.
    ///
    /// After the siege, every keep level gained while the same realm holds it pays its qualifying
    /// holders 25 RP per level (+25% for claiming guild members), once per level. Holders are everyone
    /// who qualified in any siege of the keep since it last changed hands, fought in the latest or not.
    ///
    /// Performance: participation is recorded on every hit and heal, so that path reads an immutable
    /// array of open siege areas without locking and only locks the one siege it credits. Database
    /// writes go through <see cref="SiegeAwardWriter"/> off the game thread, and schedules are spread
    /// over a few minutes so one siege's installments do not all fall due on the same tick.
    /// </summary>
    public static class SiegeAwardService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const int BaseRpPerKeepLevel = 100;
        public const int HoldingRealmBonusPercent = 50;
        public const int ClaimGuildBonusPercent = 25;
        public const int ClaimAllianceBonusPercent = 10;
        public const int Installments = 10;
        public const int UpgradeRpPerLevel = 25;
        public const int QualifyingPoints = 3;
        public static readonly TimeSpan InstallmentInterval = TimeSpan.FromHours(1);
        public static readonly TimeSpan ClaimWindow = TimeSpan.FromMinutes(60);
        /// <summary>Each schedule starts up to this much later, so a big siege's payouts are spread over several ticks.</summary>
        public const int MaxScheduleJitterSeconds = 5 * 60;
        private const int TickIntervalMs = 30 * 1000;

        // Guards _sieges, _awards and _latestRecords. Never held while touching the database or
        // calling into player code; participants are guarded by their own siege instead.
        private static readonly object _lock = new();
        private static readonly Dictionary<int, ActiveSiege> _sieges = new();
        private static readonly Dictionary<string, DbSiegeAward> _awards = new();
        // A null value means the keep is known to have no record yet.
        private static readonly Dictionary<int, DbSiegeRecord> _latestRecords = new();
        private static ECSGameTimer _timer;

        // Where each open siege is fought, rebuilt when sieges open or close and on every tick.
        // Read without a lock by the per-hit path.
        private static readonly object _areaLock = new();
        private static volatile SiegeArea[] _areas = Array.Empty<SiegeArea>();

        /// <summary>Raised once a siege is opened: (keep, siege).</summary>
        public static event Action<AbstractGameKeep, ActiveSiege> SiegeStarted;

        /// <summary>Raised once a siege is over: (keep, siege, holding realm).</summary>
        public static event Action<AbstractGameKeep, ActiveSiege, eRealm> SiegeEnded;

        public sealed class Participant
        {
            public string CharacterId;
            public string Name;
            public eRealm Realm;
            public string GuildId = string.Empty;
            public int Points;
            public long Damage;
            public long Healing;
            public long SiegeWork;
            public int Deaths;
            public long Supplies;

            public bool Qualifies => Points >= QualifyingPoints;
        }

        public sealed class ActiveSiege
        {
            public string SiegeId = Guid.NewGuid().ToString("N");
            public int KeepID;
            public string KeepName;
            public int StartLevel;
            public eRealm StartRealm;
            public DateTime StartedAt = DateTime.UtcNow;
            public bool InnerBreached;
            /// <summary>Lock this dictionary to read or change it while the siege is running.</summary>
            public readonly Dictionary<string, Participant> Participants = new();
            /// <summary>Set (under the participants lock) once the outcome is being paid; no more points count.</summary>
            internal bool Ended;
        }

        private sealed class SiegeArea
        {
            public ActiveSiege Siege;
            public ushort Region;
            public int X;
            public int Y;
            public int Z;
            public GameSupplyCamp Camp;
            public GameScoutingPost[] Posts;
        }

        private enum Activity
        {
            Kill,
            Assist,
            Death,
            Damage,
            Healing,
            SiegeWork,
            CampCapture,
            PostRefresh,
            Supplies,
            SiegeBuild,
        }

        #region lifecycle

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.AddHandler(KeepEvent.KeepTaken, new DOLEventHandler(OnKeepTaken));
            GameEventMgr.AddHandler(KeepEvent.KeepDefended, new DOLEventHandler(OnKeepDefended));
            GameEventMgr.AddHandler(KeepEvent.KeepClaimed, new DOLEventHandler(OnKeepClaimed));
            GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, new DOLEventHandler(OnPlayerEntered));

            try
            {
                List<DbSiegeAward> open = GameServer.Database.SelectObjects<DbSiegeAward>(
                    DB.Column("State").IsEqualTo((int)SiegeAwardState.Active)
                        .Or(DB.Column("State").IsEqualTo((int)SiegeAwardState.Suspended))
                        .Or(DB.Column("Accrued").IsGreaterThan(0))).ToList();

                lock (_lock)
                {
                    foreach (DbSiegeAward award in open)
                        _awards[award.AwardId] = award;

                    // A siege that was running when the server went down never reached an outcome.
                    // Its suspended schedules carry on rather than hanging forever.
                    foreach (DbSiegeAward award in _awards.Values.Where(a => a.State == (int)SiegeAwardState.Suspended))
                    {
                        award.State = (int)SiegeAwardState.Active;
                        award.SuspendedBySiegeId = string.Empty;
                        award.NextPayAt = NextScheduleStart(DateTime.UtcNow);
                        SiegeAwardWriter.Save(award);
                    }
                }

                log.Info($"[SIEGE AWARD] Loaded {open.Count} open siege award schedules");
            }
            catch (Exception ex)
            {
                log.Error("[SIEGE AWARD] Could not load siege awards", ex);
            }

            _timer = new ECSGameTimer(new GameNPC(), Tick, TickIntervalMs);
        }

        public static bool IsSiegeKeep(AbstractGameKeep keep)
        {
            return keep is GameKeep && keep.Realm != eRealm.None && SupplyStore.IsStorageKeep(keep);
        }

        public static ActiveSiege GetSiege(int keepId)
        {
            lock (_lock)
                return _sieges.TryGetValue(keepId, out ActiveSiege siege) ? siege : null;
        }

        public static List<ActiveSiege> GetSieges()
        {
            lock (_lock)
                return _sieges.Values.ToList();
        }

        /// <summary>The open siege a character has points in, and how many. For /siegeaward.</summary>
        public static bool TryGetParticipation(string characterId, out ActiveSiege siege, out int points)
        {
            foreach (ActiveSiege candidate in GetSieges())
            {
                lock (candidate.Participants)
                {
                    if (candidate.Participants.TryGetValue(characterId, out Participant p))
                    {
                        siege = candidate;
                        points = p.Points;
                        return true;
                    }
                }
            }

            siege = null;
            points = 0;
            return false;
        }

        /// <summary>Called when a keep drops into combat.</summary>
        public static void OnCombatStarted(AbstractGameKeep keep)
        {
            if (!IsSiegeKeep(keep))
                return;

            ActiveSiege siege;

            lock (_lock)
            {
                if (_sieges.ContainsKey(keep.KeepID))
                    return;

                siege = new ActiveSiege
                {
                    KeepID = keep.KeepID,
                    KeepName = keep.Name,
                    StartLevel = keep.Level,
                    StartRealm = keep.Realm,
                };
                _sieges[keep.KeepID] = siege;
            }

            RebuildAreas();
            log.Info($"[SIEGE AWARD] Siege of {keep.Name} started (level {keep.Level}, held by {keep.Realm})");
            SafeInvoke(() => SiegeStarted?.Invoke(keep, siege));
        }

        /// <summary>The inner door of a keep was broken. From now on this siege can replace older awards.</summary>
        public static void OnInnerDoorBreached(AbstractGameKeep keep)
        {
            if (keep == null)
                return;

            ActiveSiege siege = GetSiege(keep.KeepID);

            if (siege == null && IsSiegeKeep(keep))
            {
                OnCombatStarted(keep);
                siege = GetSiege(keep.KeepID);
            }

            if (siege == null || siege.InnerBreached)
                return;

            int suspended = 0;

            lock (_lock)
            {
                siege.InnerBreached = true;

                foreach (DbSiegeAward award in _awards.Values)
                {
                    if (award.KeepID != keep.KeepID || award.Kind != 0 || award.State != (int)SiegeAwardState.Active || award.SiegeId == siege.SiegeId)
                        continue;

                    award.State = (int)SiegeAwardState.Suspended;
                    award.SuspendedBySiegeId = siege.SiegeId;
                    SiegeAwardWriter.Save(award);
                    suspended++;
                }
            }

            log.Info($"[SIEGE AWARD] Inner door of {keep.Name} breached; {suspended} outstanding award schedules suspended");
        }

        private static void OnKeepTaken(DOLEvent e, object sender, EventArgs args)
        {
            if (args is not KeepEventArgs keepArgs || keepArgs.Keep == null)
                return;

            eRealm newRealm = sender is GamePlayer killer ? killer.Realm : keepArgs.Keep.Realm;

            // Taking the keep means getting to the lord; count it as a breach even if the door
            // event was missed (a GM capture, a keep with no inner door).
            OnInnerDoorBreached(keepArgs.Keep);
            EndSiege(keepArgs.Keep, newRealm);
        }

        private static void OnKeepDefended(DOLEvent e, object sender, EventArgs args)
        {
            if (args is KeepEventArgs keepArgs && keepArgs.Keep != null)
                EndSiege(keepArgs.Keep, keepArgs.Keep.Realm);
        }

        public static void EndSiege(AbstractGameKeep keep, eRealm holdingRealm)
        {
            ActiveSiege siege;

            lock (_lock)
            {
                if (!_sieges.Remove(keep.KeepID, out siege))
                    return;
            }

            RebuildAreas();

            try
            {
                FinishSiege(keep, siege, holdingRealm);
            }
            catch (Exception ex)
            {
                log.Error($"[SIEGE AWARD] Error finishing siege of {keep.Name}", ex);
            }

            SafeInvoke(() => SiegeEnded?.Invoke(keep, siege, holdingRealm));
        }

        private static void FinishSiege(AbstractGameKeep keep, ActiveSiege siege, eRealm holdingRealm)
        {
            List<Participant> qualified;

            // From here on the participants no longer change, so they can be read without the lock.
            lock (siege.Participants)
            {
                siege.Ended = true;
                qualified = siege.Participants.Values.Where(p => p.Qualifies).ToList();
            }

            DateTime now = DateTime.UtcNow;

            lock (_lock)
            {
                // Settle older schedules this siege suspended.
                foreach (DbSiegeAward award in _awards.Values.ToList())
                {
                    if (award.State != (int)SiegeAwardState.Suspended || award.SuspendedBySiegeId != siege.SiegeId)
                        continue;

                    // Whether or not the player fought this time, the schedule carries on while their
                    // realm still holds the keep and stops for good once it is lost.
                    siege.Participants.TryGetValue(award.CharacterId, out Participant p);
                    eRealm playerRealm = p != null && p.Qualifies ? p.Realm : (eRealm)award.Realm;

                    if (playerRealm == holdingRealm)
                    {
                        award.State = (int)SiegeAwardState.Active;
                        award.NextPayAt = NextScheduleStart(now);
                    }
                    else
                        award.State = (int)SiegeAwardState.Cancelled;

                    award.SuspendedBySiegeId = string.Empty;
                    SiegeAwardWriter.Save(award);
                    DropIfSettled(award);
                }
            }

            DbSiegeRecord previous = GetLatestRecord(keep.KeepID);
            bool ownerChanged = holdingRealm != siege.StartRealm;

            // A siege nobody qualified for leaves no record, unless the keep changed hands: that
            // record is what ends the old holders' claim to upgrade rewards.
            if (qualified.Count == 0 && !ownerChanged)
            {
                log.Info($"[SIEGE AWARD] Siege of {keep.Name} ended (held by {holdingRealm}); nobody qualified");
                return;
            }

            DbSiegeRecord record = new()
            {
                SiegeId = siege.SiegeId,
                KeepID = keep.KeepID,
                KeepName = keep.Name,
                StartLevel = siege.StartLevel,
                HoldingRealm = (int)holdingRealm,
                InnerBreached = siege.InnerBreached,
                Participants = qualified.Count,
                StartedAt = siege.StartedAt,
                EndedAt = now,
                // Levels already paid for while this realm held the keep stay paid.
                HighestRewardedLevel = previous != null && previous.HoldingRealm == (int)holdingRealm ? previous.HighestRewardedLevel : 0,
            };

            // A defended keep keeps its guild, which counts as claiming it straight away.
            Guild claimGuild = keep.Realm == holdingRealm ? keep.Guild : null;

            if (claimGuild != null)
            {
                record.ClaimGuildId = claimGuild.GuildID;
                record.ClaimGuildName = claimGuild.Name;
            }

            SiegeAwardWriter.Add(record);

            lock (_lock)
                _latestRecords[keep.KeepID] = record;

            int baseAmount = BaseRpPerKeepLevel * Math.Max(1, siege.StartLevel);
            Dictionary<string, GamePlayer> online = GetOnlinePlayers();
            List<DbSiegeAward> awards = new(qualified.Count);

            foreach (Participant p in qualified)
            {
                online.TryGetValue(p.CharacterId, out GamePlayer player);
                string guildId = player != null ? player.Guild?.GuildID ?? string.Empty : p.GuildId;
                bool holding = p.Realm == holdingRealm;
                bool guildBonus = IsClaimGuild(guildId, claimGuild);
                bool allianceBonus = !guildBonus && IsClaimAlliance(guildId, claimGuild);
                DbSiegeAward award = new()
                {
                    CharacterId = p.CharacterId,
                    CharacterName = p.Name,
                    SiegeId = siege.SiegeId,
                    KeepID = keep.KeepID,
                    Kind = 0,
                    Realm = (int)p.Realm,
                    GuildID = guildId,
                    KeepLevel = siege.StartLevel,
                    BaseAmount = baseAmount,
                    HoldingRealmBonus = holding,
                    GuildBonus = guildBonus,
                    AllianceBonus = allianceBonus,
                    NextPayAt = NextScheduleStart(now),
                    State = (int)SiegeAwardState.Active,
                };
                award.Total = ComputeTotal(award);
                awards.Add(award);
                SiegeAwardWriter.Add(award);

                player?.Out.SendMessage(
                    $"Siege of {keep.Name}: you earned {award.Total} realm points ({DescribeBonus(award)}), paid in {Installments} hourly installments.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            lock (_lock)
            {
                foreach (DbSiegeAward award in awards)
                    _awards[award.AwardId] = award;
            }

            log.Info($"[SIEGE AWARD] Siege of {keep.Name} ended (held by {holdingRealm}, breached: {siege.InnerBreached}); {qualified.Count} awards of base {baseAmount} RP");
        }

        #endregion

        #region participation

        public static void RecordKill(GamePlayer player) => AddActivity(player, null, Activity.Kill, 0);

        public static void RecordAssist(GamePlayer player) => AddActivity(player, null, Activity.Assist, 0);

        public static void RecordDeath(GamePlayer player) => AddActivity(player, null, Activity.Death, 0);

        public static void RecordDamage(GamePlayer player, int damage) => AddActivity(player, null, Activity.Damage, damage);

        public static void RecordHealing(GamePlayer player, int healing) => AddActivity(player, null, Activity.Healing, healing);

        public static void RecordSiegeWork(GamePlayer player, int amount) => AddActivity(player, null, Activity.SiegeWork, amount);

        public static void RecordCampOrPostCapture(int linkedKeepId, IEnumerable<GamePlayer> players)
        {
            if (players == null || _areas.Length == 0)
                return;

            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(linkedKeepId);

            if (keep == null)
                return;

            foreach (GamePlayer player in players)
                AddActivity(player, keep, Activity.CampCapture, 0);
        }

        public static void RecordPostRefresh(GamePlayer player, int linkedKeepId)
        {
            if (_areas.Length == 0)
                return;

            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(linkedKeepId);

            if (keep != null)
                AddActivity(player, keep, Activity.PostRefresh, 0);
        }

        /// <summary>Credited battlefield supplies delivered to (or for) a keep: 1 point per 10, up to 6.</summary>
        public static void RecordSupplyDelivery(GamePlayer player, AbstractGameKeep keep, int amount)
        {
            if (keep != null)
                AddActivity(player, keep, Activity.Supplies, amount);
        }

        /// <summary>Supplies put into a siege engine built for a sieged keep: 1 point per 10, up to 6.</summary>
        public static void RecordSiegeBuild(GamePlayer player, AbstractGameKeep keep, int amount)
        {
            if (keep != null)
                AddActivity(player, keep, Activity.SiegeBuild, amount);
        }

        private static int Step(ref long counter, long add, long per, int cap)
        {
            long before = Math.Min(counter / per, cap);
            counter += add;
            return (int)(Math.Min(counter / per, cap) - before);
        }

        private static void Apply(Participant p, Activity activity, long amount)
        {
            switch (activity)
            {
                case Activity.Kill:
                case Activity.CampCapture:
                    p.Points += 3;
                    break;
                case Activity.Assist:
                    p.Points += 2;
                    break;
                case Activity.Death:
                    if (p.Deaths++ < 2)
                        p.Points += 1;
                    break;
                case Activity.PostRefresh:
                    p.Points += 1;
                    break;
                case Activity.Damage:
                    p.Points += Step(ref p.Damage, amount, 1000, 6);
                    break;
                case Activity.Healing:
                    p.Points += Step(ref p.Healing, amount, 1000, 6);
                    break;
                case Activity.SiegeWork:
                    p.Points += Step(ref p.SiegeWork, amount, 1000, 6);
                    break;
                case Activity.SiegeBuild:
                    p.Points += Step(ref p.SiegeWork, amount * 100L, 1000, 6);
                    break;
                case Activity.Supplies:
                    p.Points += Step(ref p.Supplies, amount, 10, 6);
                    break;
            }
        }

        /// <summary>
        /// Runs on every hit and heal anywhere on the server. With no siege open, or none in the
        /// player's region, it returns after one array read and no lock.
        /// </summary>
        private static void AddActivity(GamePlayer player, AbstractGameKeep keep, Activity activity, long amount)
        {
            if (player == null || player.Realm == eRealm.None)
                return;

            SiegeArea[] areas = _areas;

            if (areas.Length == 0)
                return;

            ActiveSiege siege = keep != null ? FindSiegeOfKeep(areas, keep.KeepID) : FindSiegeAround(areas, player);

            if (siege == null)
                return;

            bool nowQualified;

            lock (siege.Participants)
            {
                if (siege.Ended)
                    return;

                if (!siege.Participants.TryGetValue(player.ObjectId, out Participant p))
                {
                    p = new Participant { CharacterId = player.ObjectId, Name = player.Name };
                    siege.Participants[player.ObjectId] = p;
                }

                bool wasQualified = p.Qualifies;
                p.Realm = player.Realm;
                p.GuildId = player.Guild?.GuildID ?? string.Empty;
                Apply(p, activity, amount);
                nowQualified = !wasQualified && p.Qualifies;
            }

            if (nowQualified)
                player.Out.SendMessage($"You are now taking part in the siege of {siege.KeepName}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static ActiveSiege FindSiegeOfKeep(SiegeArea[] areas, int keepId)
        {
            foreach (SiegeArea area in areas)
            {
                if (area.Siege.KeepID == keepId)
                    return area.Siege;
            }

            return null;
        }

        /// <summary>The siege whose battlefield the player stands on: near the keep, or near its linked camp or scouting post.</summary>
        private static ActiveSiege FindSiegeAround(SiegeArea[] areas, GamePlayer player)
        {
            ushort region = player.CurrentRegionID;
            long keepRadius = Properties.KEEP_SIEGE_RADIUS;
            int campRadius = Properties.CAMP_SIEGE_RADIUS;

            foreach (SiegeArea area in areas)
            {
                if (area.Region != region)
                    continue;

                long dx = player.X - area.X;
                long dy = player.Y - area.Y;
                long dz = player.Z - area.Z;

                if (dx * dx + dy * dy + dz * dz <= keepRadius * keepRadius)
                    return area.Siege;

                GameSupplyCamp camp = area.Camp;

                if (camp != null && camp.CurrentRegionID == region && player.IsWithinRadius(camp, campRadius))
                    return area.Siege;

                foreach (GameScoutingPost post in area.Posts)
                {
                    if (post.CurrentRegionID == region && player.IsWithinRadius(post, campRadius))
                        return area.Siege;
                }
            }

            return null;
        }

        /// <summary>
        /// Captures where each open siege is fought: the keep's position and its linked camp and
        /// posts, looked up once here instead of on every hit.
        /// </summary>
        private static void RebuildAreas()
        {
            lock (_areaLock)
            {
                List<ActiveSiege> sieges = GetSieges();

                if (sieges.Count == 0)
                {
                    _areas = Array.Empty<SiegeArea>();
                    return;
                }

                List<SiegeArea> areas = new(sieges.Count);

                foreach (ActiveSiege siege in sieges)
                {
                    AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(siege.KeepID);

                    if (keep == null)
                        continue;

                    GameScoutingPost[] posts = ScoutingPostService.Instance?.GetPostsByRegion(keep.Region)
                        .Where(p => p.LinkedKeepID == keep.KeepID)
                        .ToArray() ?? Array.Empty<GameScoutingPost>();

                    areas.Add(new SiegeArea
                    {
                        Siege = siege,
                        Region = keep.Region,
                        X = keep.X,
                        Y = keep.Y,
                        Z = keep.Z,
                        Camp = SupplyCampService.Instance?.GetCampLinkedToKeep(keep.KeepID),
                        Posts = posts,
                    });
                }

                _areas = areas.ToArray();
            }
        }

        #endregion

        #region guild claim and upgrades

        private static void OnKeepClaimed(DOLEvent e, object sender, EventArgs args)
        {
            if (args is not KeepEventArgs keepArgs || keepArgs.Keep?.Guild == null)
                return;

            AbstractGameKeep keep = keepArgs.Keep;
            DbSiegeRecord record = GetLatestRecord(keep.KeepID);

            if (record == null || !string.IsNullOrEmpty(record.ClaimGuildId) || record.HoldingRealm != (int)keep.Realm
                || DateTime.UtcNow - record.EndedAt > ClaimWindow || GetSiege(keep.KeepID) != null)
                return;

            Guild guild = keep.Guild;
            record.ClaimGuildId = guild.GuildID;
            record.ClaimGuildName = guild.Name;
            SiegeAwardWriter.Save(record);

            Dictionary<string, GamePlayer> online = GetOnlinePlayers();
            List<(GamePlayer Player, int Total)> boosted = new();

            lock (_lock)
            {
                foreach (DbSiegeAward award in _awards.Values)
                {
                    if (award.SiegeId != record.SiegeId || award.Kind != 0 || award.GuildBonus || award.AllianceBonus)
                        continue;

                    online.TryGetValue(award.CharacterId, out GamePlayer player);
                    string guildId = player != null ? player.Guild?.GuildID ?? string.Empty : award.GuildID;

                    if (IsClaimGuild(guildId, guild))
                        award.GuildBonus = true;
                    else if (IsClaimAlliance(guildId, guild))
                        award.AllianceBonus = true;
                    else
                        continue;

                    award.GuildID = guildId;
                    award.Total = ComputeTotal(award);
                    SiegeAwardWriter.Save(award);
                    boosted.Add((player, award.Total));
                }
            }

            foreach ((GamePlayer player, int total) in boosted)
            {
                player?.Out.SendMessage($"{guild.Name} claimed {keep.Name}: your siege award rises to {total} realm points.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            log.Info($"[SIEGE AWARD] {guild.Name} claimed {keep.Name}; {boosted.Count} siege awards gained the guild bonus");
        }

        /// <summary>Called after a keep's level changed. Pays the holders of its last siege for levels gained.</summary>
        public static void OnKeepLevelChanged(AbstractGameKeep keep, int oldLevel, int newLevel)
        {
            if (keep == null || newLevel <= oldLevel || !IsSiegeKeep(keep) || GetSiege(keep.KeepID) != null)
                return;

            DbSiegeRecord record = GetLatestRecord(keep.KeepID);

            if (record == null || record.HoldingRealm != (int)keep.Realm)
                return;

            int from = Math.Max(record.HighestRewardedLevel, oldLevel);
            int levels = newLevel - from;

            if (levels <= 0)
                return;

            record.HighestRewardedLevel = newLevel;
            SiegeAwardWriter.Save(record);

            // The holders are read back from the database below, so anything still queued has to
            // land first. Upgrades are rare, so waiting here is cheap.
            SiegeAwardWriter.Flush();

            // Everyone who qualified in any siege since the realm took (or last kept) the keep,
            // without it changing hands in between, stays eligible: sitting out a later siege the
            // realm also held does not lose it. Each player is paid once per level.
            List<string> heldSieges = new();

            foreach (DbSiegeRecord r in GameServer.Database.SelectObjects<DbSiegeRecord>(DB.Column("KeepID").IsEqualTo(keep.KeepID))
                .OrderByDescending(r => r.EndedAt))
            {
                if (r.HoldingRealm != record.HoldingRealm)
                    break;

                heldSieges.Add(r.SiegeId);
            }

            if (!heldSieges.Contains(record.SiegeId))
                heldSieges.Add(record.SiegeId);

            List<DbSiegeAward> holders = GameServer.Database.SelectObjects<DbSiegeAward>(
                    DB.Column("SiegeId").IsIn(heldSieges).And(DB.Column("Kind").IsEqualTo(0)))
                .Where(x => x.Realm == record.HoldingRealm)
                .GroupBy(x => x.CharacterId)
                .Select(g => g.OrderByDescending(x => x.GuildBonus).ThenByDescending(x => x.CreatedAt).First())
                .ToList();
            Dictionary<string, GamePlayer> online = GetOnlinePlayers();
            List<DbSiegeAward> accrued = new();

            foreach (DbSiegeAward siegeAward in holders)
            {
                bool guildBonus = siegeAward.GuildBonus;
                int amount = UpgradeRpPerLevel * levels;

                if (guildBonus)
                    amount += amount * ClaimGuildBonusPercent / 100;

                DbSiegeAward upgrade = new()
                {
                    CharacterId = siegeAward.CharacterId,
                    CharacterName = siegeAward.CharacterName,
                    SiegeId = record.SiegeId,
                    KeepID = keep.KeepID,
                    Kind = 1,
                    Realm = siegeAward.Realm,
                    GuildID = siegeAward.GuildID,
                    KeepLevel = newLevel,
                    BaseAmount = UpgradeRpPerLevel * levels,
                    GuildBonus = guildBonus,
                    Total = amount,
                    InstallmentsPaid = 1,
                    State = (int)SiegeAwardState.Complete,
                    NextPayAt = DateTime.UtcNow,
                };

                online.TryGetValue(upgrade.CharacterId, out GamePlayer player);
                upgrade.Earned = amount;

                if (player == null)
                {
                    upgrade.Accrued = amount;
                    accrued.Add(upgrade);
                }
                else
                    PayOnline(player, amount, $"{keep.Name} reached level {newLevel}");

                SiegeAwardWriter.Add(upgrade);
            }

            if (accrued.Count > 0)
            {
                lock (_lock)
                {
                    foreach (DbSiegeAward upgrade in accrued)
                        _awards[upgrade.AwardId] = upgrade;
                }
            }

            log.Info($"[SIEGE AWARD] {keep.Name} upgraded {oldLevel}->{newLevel}: {holders.Count} holders paid for {levels} level(s)");
        }

        /// <summary>The keep's last relevant siege. Kept in memory once known, so two sieges ending in the same second cannot swap places.</summary>
        private static DbSiegeRecord GetLatestRecord(int keepId)
        {
            lock (_lock)
            {
                if (_latestRecords.TryGetValue(keepId, out DbSiegeRecord cached))
                    return cached;
            }

            DbSiegeRecord record = GameServer.Database.SelectObjects<DbSiegeRecord>(DB.Column("KeepID").IsEqualTo(keepId))
                .OrderByDescending(r => r.EndedAt)
                .FirstOrDefault();

            // Remember a miss too: a keep that was never sieged would otherwise query on every call.
            // A siege that ends later replaces the entry.
            lock (_lock)
            {
                if (_latestRecords.TryGetValue(keepId, out DbSiegeRecord raced))
                    return raced;

                _latestRecords[keepId] = record;
            }

            return record;
        }

        #endregion

        #region payment

        public static int ComputeTotal(DbSiegeAward award)
        {
            int percent = 100 + (award.HoldingRealmBonus ? HoldingRealmBonusPercent : 0) + (award.GuildBonus ? ClaimGuildBonusPercent : 0)
                + (award.AllianceBonus ? ClaimAllianceBonusPercent : 0);
            return award.BaseAmount * percent / 100;
        }

        public static string DescribeBonus(DbSiegeAward award)
        {
            List<string> parts = new() { $"base {award.BaseAmount}" };

            if (award.HoldingRealmBonus)
                parts.Add($"+{HoldingRealmBonusPercent}% holding realm");

            if (award.GuildBonus)
                parts.Add($"+{ClaimGuildBonusPercent}% claiming guild");

            if (award.AllianceBonus)
                parts.Add($"+{ClaimAllianceBonusPercent}% claiming guild's alliance");

            return string.Join(", ", parts);
        }

        private static int Tick(ECSGameTimer timer)
        {
            try
            {
                // Camps and scouting posts can come and go while a siege runs.
                if (_areas.Length > 0)
                    RebuildAreas();

                PayDueInstallments(DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                log.Error("[SIEGE AWARD] Tick failed", ex);
            }

            return TickIntervalMs;
        }

        /// <summary>Pays every installment that has come due. Public so tests and GM tools can fast-forward.</summary>
        public static int PayDueInstallments(DateTime now)
        {
            lock (_lock)
            {
                if (_awards.Count == 0)
                    return 0;
            }

            Dictionary<string, GamePlayer> online = GetOnlinePlayers();
            List<(GamePlayer Player, int Amount, string Reason)> payouts = new();
            int paid = 0;

            lock (_lock)
            {
                foreach (DbSiegeAward award in _awards.Values.ToList())
                {
                    if (award.State != (int)SiegeAwardState.Active || award.NextPayAt > now)
                        continue;

                    online.TryGetValue(award.CharacterId, out GamePlayer player);

                    while (award.State == (int)SiegeAwardState.Active && award.NextPayAt <= now)
                    {
                        int k = award.InstallmentsPaid + 1;
                        int target = k >= Installments ? award.Total : (int)((long)award.Total * k / Installments);
                        int amount = Math.Max(0, target - award.Earned);

                        award.InstallmentsPaid = k;
                        award.NextPayAt += InstallmentInterval;

                        if (k >= Installments)
                            award.State = (int)SiegeAwardState.Complete;

                        if (amount > 0)
                        {
                            award.Earned += amount;

                            if (player == null)
                                award.Accrued += amount;
                            else
                                payouts.Add((player, amount, $"siege of {GetKeepName(award.KeepID)}, installment {k}/{Installments}"));
                        }

                        paid++;
                    }

                    SiegeAwardWriter.Save(award);
                    DropIfSettled(award);
                }
            }

            // Player code runs outside the lock, so a slow realm point gain cannot hold up the
            // participation hooks.
            foreach ((GamePlayer player, int amount, string reason) in payouts)
                PayOnline(player, amount, reason);

            return paid;
        }

        /// <summary>Moves every remaining installment of a character's open awards forward to now. For testing.</summary>
        public static int FastForward(string characterId, int installments)
        {
            lock (_lock)
            {
                int moved = 0;

                foreach (DbSiegeAward award in _awards.Values.Where(a => a.CharacterId == characterId && a.State == (int)SiegeAwardState.Active))
                {
                    award.NextPayAt -= TimeSpan.FromTicks(InstallmentInterval.Ticks * installments);
                    moved++;
                }

                return moved;
            }
        }

        private static void PayOnline(GamePlayer player, int amount, string reason)
        {
            player.GainRealmPoints(amount, false, true, true, ERealmPointGainOptions.None);
            player.Out.SendMessage($"Siege reward: {amount} realm points ({reason}).", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void OnPlayerEntered(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer player)
                return;

            int total = 0;

            lock (_lock)
            {
                foreach (DbSiegeAward award in _awards.Values.Where(a => a.CharacterId == player.ObjectId && a.Accrued > 0).ToList())
                {
                    total += award.Accrued;
                    award.Accrued = 0;
                    SiegeAwardWriter.Save(award);
                    DropIfSettled(award);
                }
            }

            if (total <= 0)
                return;

            // Earned while away: paid exactly, with no rested bonus.
            player.GainRealmPoints(total, false, true, true, ERealmPointGainOptions.Flat);
            player.Out.SendMessage($"While you were away your siege rewards earned {total} realm points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void DropIfSettled(DbSiegeAward award)
        {
            if (award.State is (int)SiegeAwardState.Active or (int)SiegeAwardState.Suspended || award.Accrued > 0)
                return;

            _awards.Remove(award.AwardId);
        }

        /// <summary>When a new or resumed schedule pays first: an hour out, plus up to a few minutes so payouts spread over several ticks.</summary>
        private static DateTime NextScheduleStart(DateTime now)
        {
            return now + InstallmentInterval + TimeSpan.FromSeconds(Util.Random(0, MaxScheduleJitterSeconds));
        }

        /// <summary>Open and accrued awards of a character, for /siegeaward and tests.</summary>
        public static List<DbSiegeAward> GetOpenAwards(string characterId)
        {
            lock (_lock)
                return _awards.Values.Where(a => a.CharacterId == characterId).OrderBy(a => a.CreatedAt).ToList();
        }

        #endregion

        private static string GetKeepName(int keepId)
        {
            return GameServer.KeepManager.GetKeepByID(keepId)?.Name ?? $"keep {keepId}";
        }

        /// <summary>Online players by character id, built once per batch instead of scanning every player per award.</summary>
        private static Dictionary<string, GamePlayer> GetOnlinePlayers()
        {
            List<GamePlayer> players = ClientService.Instance.GetPlayers();
            Dictionary<string, GamePlayer> byId = new(players.Count);

            foreach (GamePlayer player in players)
                byId[player.ObjectId] = player;

            return byId;
        }

        private static bool IsClaimGuild(string guildId, Guild claimGuild)
        {
            return claimGuild != null && !string.IsNullOrEmpty(guildId) && guildId == claimGuild.GuildID;
        }

        /// <summary>In a guild allied with the claiming guild (members of the claiming guild itself get the guild bonus instead).</summary>
        private static bool IsClaimAlliance(string guildId, Guild claimGuild)
        {
            if (claimGuild?.alliance == null || string.IsNullOrEmpty(guildId) || guildId == claimGuild.GuildID)
                return false;

            Guild guild = GuildMgr.GetGuildByGuildID(guildId);
            return guild != null && claimGuild.alliance.Contains(guild);
        }

        private static void SafeInvoke(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                log.Error("[SIEGE AWARD] Siege event handler failed", ex);
            }
        }
    }
}
