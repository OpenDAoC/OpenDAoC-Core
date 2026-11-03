using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.Database;
using DOL.Events;

namespace DOL.GS.Bots
{
    /// <summary>The kinds of thing that go wrong for a party, which the bots record and learn from.</summary>
    public enum IncidentKind
    {
        Death,
        Wipe,
        /// <summary>Travel made no headway and the party had to recall.</summary>
        Stall,
        /// <summary>More monsters came than the party meant to take on.</summary>
        Adds,
        /// <summary>The party ran from something too strong.</summary>
        Retreat,
        /// <summary>A camp ran out of monsters and was given up.</summary>
        CampEmpty,
        /// <summary>A rest that took more than two minutes.</summary>
        LongRest
    }

    /// <summary>
    /// What the autonomous bots learn as they play, kept across restarts: incidents (what went wrong and
    /// the picture at the time), how each camp has gone for each level band, and which monsters keep
    /// killing bots of a level. Camp choice and danger checks read it; /autobot report summarises it.
    /// Fed from the parties' workers and the reaper, so everything locks.
    /// </summary>
    public static class BotLearning
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        #region Incidents

        /// <summary>Recent incidents, newest last, for the report; the database keeps them all.</summary>
        private static readonly ConcurrentQueue<DBAutoBotIncident> _incidents = new();
        private const int MaxIncidentsInMemory = 10_000;

        public static IReadOnlyList<DBAutoBotIncident> Incidents => _incidents.ToArray();

        internal static void Record(IncidentKind kind, BotParty party, BotPlayer bot, GameNPC mob, string detail)
        {
            try
            {
                BotPlayer who = bot ?? party?.Leader;
                DBAutoBotIncident row = new()
                {
                    At = DateTime.UtcNow,
                    Kind = kind.ToString(),
                    PartyId = party?.Id ?? string.Empty,
                    PartyKind = party?.Kind.ToString() ?? string.Empty,
                    PartyLevel = party?.Level ?? 0,
                    PartySize = party?.Members.Count ?? 0,
                    Realm = (int) (who?.Realm ?? eRealm.None),
                    BotName = who?.Name ?? string.Empty,
                    ClassName = who?.CharacterClass?.Name ?? string.Empty,
                    BotLevel = who?.Level ?? 0,
                    Role = who?.Role.ToString() ?? string.Empty,
                    Activity = party?.Planner.Activity.ToString() ?? string.Empty,
                    Region = who?.CurrentRegionID ?? 0,
                    Zone = Truncate(who?.CurrentZone?.Description, 64),
                    X = who?.X ?? 0,
                    Y = who?.Y ?? 0,
                    MobName = Truncate(mob?.Name, 64),
                    MobLevel = mob?.Level ?? 0,
                    MobCon = mob != null && party != null ? HuntingSpots.ConOf(party.Level, mob.Level) : 0,
                    MobNamed = mob?.IsNamed ?? false,
                    Detail = Truncate(detail, 4000)
                };

                _incidents.Enqueue(row);
                while (_incidents.Count > MaxIncidentsInMemory && _incidents.TryDequeue(out _)) { }
                BotWrites.TryEnqueue(() => GameServer.Database.AddObject(row));
            }
            catch (Exception e)
            {
                log.Error($"Recording a {kind} incident failed", e);
            }
        }

        private static string Truncate(string text, int length) => string.IsNullOrEmpty(text) ? string.Empty : text.Length <= length ? text : text[..length];

        #endregion

        #region Camps

        private static readonly Dictionary<string, DBAutoBotCamp> _camps = new();
        private static readonly HashSet<DBAutoBotCamp> _dirtyCamps = new();
        private static readonly Queue<string> _campEvictionOrder = new();
        private const int CampCell = 2000;
        // Keep a generous working set in memory while preventing unusual/procedural worlds from
        // retaining an unlimited number of persisted learning rows for the life of the server.
        private const int MaxCampsInMemory = 50_000;
        /// <summary>Below this much hunting at a camp, too little is known to judge it.</summary>
        private const long CampJudgedAfterMilliseconds = 10 * 60_000;

        private static string CampKey(ushort region, Vector3 center, int level) =>
            $"{region}:{(int) Math.Floor(center.X / CampCell)}:{(int) Math.Floor(center.Y / CampCell)}:{level / 5}";

        private static DBAutoBotCamp Camp(ushort region, Vector3 center, int level)
        {
            string key = CampKey(region, center, level);
            if (!_camps.TryGetValue(key, out DBAutoBotCamp camp))
            {
                camp = new DBAutoBotCamp
                {
                    CampKey = key, Region = region, CellX = (int) Math.Floor(center.X / CampCell), CellY = (int) Math.Floor(center.Y / CampCell), LevelBand = level / 5
                };
                _camps[key] = camp;
                _campEvictionOrder.Enqueue(key);
            }
            _dirtyCamps.Add(camp);
            return camp;
        }

        private static void TrimCamps()
        {
            int inspected = 0;
            int available = _campEvictionOrder.Count;
            while (_camps.Count > MaxCampsInMemory && inspected++ < available)
            {
                string key = _campEvictionOrder.Dequeue();
                if (!_camps.TryGetValue(key, out DBAutoBotCamp camp))
                    continue;

                if (_dirtyCamps.Contains(camp))
                {
                    _campEvictionOrder.Enqueue(key);
                    continue;
                }

                _camps.Remove(key);
            }
        }

        internal static void CampKill(HuntingSpot spot, int level)
        {
            lock (_camps)
                Camp(spot.Region, spot.Center, level).Kills++;
        }

        internal static void CampTime(HuntingSpot spot, int level, long milliseconds)
        {
            lock (_camps)
                Camp(spot.Region, spot.Center, level).HuntMilliseconds += milliseconds;
        }

        internal static void CampDeath(HuntingSpot spot, int level)
        {
            lock (_camps)
                Camp(spot.Region, spot.Center, level).Deaths++;
        }

        internal static void CampWipe(HuntingSpot spot, int level)
        {
            lock (_camps)
                Camp(spot.Region, spot.Center, level).Wipes++;
        }

        internal static void CampEmpty(HuntingSpot spot, int level)
        {
            lock (_camps)
                Camp(spot.Region, spot.Center, level).Empties++;
        }

        internal static void CampArrival(HuntingSpot spot, int level, long travelMilliseconds)
        {
            lock (_camps)
            {
                DBAutoBotCamp camp = Camp(spot.Region, spot.Center, level);
                camp.Visits++;
                camp.TravelMilliseconds += Math.Max(0, travelMilliseconds);
            }
        }

        private static double _averageCampRate = -1;
        private static long _averageCampRateAt = long.MinValue / 2;

        /// <summary>
        /// How much better or worse than average a camp has gone for parties of this level, in camp score
        /// points: kills a minute above the average count for it; deaths, wipes and running dry against
        /// it. 0 until it has been hunted enough to judge.
        /// </summary>
        internal static double CampScoreAdjustment(ushort region, Vector3 center, int level)
        {
            lock (_camps)
            {
                if (!_camps.TryGetValue(CampKey(region, center, level), out DBAutoBotCamp camp))
                    return 0;

                double adjust = 0;
                // Wipes and running dry count from the first time: a party should not walk into either twice.
                adjust -= Math.Min(90, camp.Wipes * 30);
                if (camp.Visits > 0)
                    adjust -= Math.Min(40, 40.0 * camp.Empties / camp.Visits);

                if (camp.HuntMilliseconds >= CampJudgedAfterMilliseconds)
                {
                    double minutes = camp.HuntMilliseconds / 60_000.0;
                    double rate = camp.Kills / minutes;
                    double average = AverageCampRate();
                    if (average > 0)
                        adjust += Math.Clamp((rate - average) * 15, -60, 60);
                    adjust -= Math.Min(80, camp.Deaths / (minutes / 60.0) * 8);
                }
                return adjust;
            }
        }

        /// <summary>Kills a minute over all camps hunted enough to judge (refreshed once a minute).</summary>
        private static double AverageCampRate()
        {
            long now = GameLoop.GameLoopTime;
            if (now - _averageCampRateAt < 60_000 && now >= _averageCampRateAt)
                return _averageCampRate;
            _averageCampRateAt = now;
            List<DBAutoBotCamp> judged = _camps.Values.Where(camp => camp.HuntMilliseconds >= CampJudgedAfterMilliseconds).ToList();
            _averageCampRate = judged.Count == 0 ? -1 : judged.Sum(camp => camp.Kills) / (judged.Sum(camp => camp.HuntMilliseconds) / 60_000.0);
            return _averageCampRate;
        }

        /// <summary>Camps hunted enough to judge, for the report.</summary>
        internal static List<DBAutoBotCamp> JudgedCamps()
        {
            lock (_camps)
                return _camps.Values.Where(camp => camp.HuntMilliseconds >= CampJudgedAfterMilliseconds).ToList();
        }

        #endregion

        #region Monsters

        private static readonly Dictionary<string, DBAutoBotMob> _mobs = new();
        private static readonly HashSet<DBAutoBotMob> _dirtyMobs = new();
        private static readonly Queue<string> _mobEvictionOrder = new();
        [ThreadStatic]
        private static char[] _mobKeyBuffer;
        private const int MobKeyBufferSize = 256;
        private const int MaxMobsInMemory = 50_000;
        /// <summary>A monster has killed this many bots of a level band and size before it counts as a killer...</summary>
        private const int KillerAfterDeaths = 3;
        /// <summary>...and more than one in this many of the fights with it ended in a death.</summary>
        private const int KillerOneDeathIn = 10;
        /// <summary>
        /// The keys of the killers, replaced whole whenever one starts or stops being a killer (rare).
        /// Every bot asks about every monster it targets or camps near, from parallel threads; one lock
        /// around the whole table for each question made them queue for it.
        /// </summary>
        private static volatile HashSet<string> _killers = new();

        /// <summary>Changes whenever the known killers change: a key for what was worked out from them.</summary>
        internal static object KillersVersion => _killers;

        private static bool IsKiller(DBAutoBotMob mob) => mob.Deaths >= KillerAfterDeaths && mob.Deaths * KillerOneDeathIn > mob.Kills;

        /// <summary>Under <see cref="_mobs"/>: publish a change in whether this monster is a killer.</summary>
        private static void UpdateKiller(DBAutoBotMob mob, bool known = true)
        {
            bool killer = known && IsKiller(mob);
            if (killer == _killers.Contains(mob.MobKey))
                return;
            HashSet<string> killers = new(_killers);
            if (killer)
                killers.Add(mob.MobKey);
            else
                killers.Remove(mob.MobKey);
            _killers = killers;
        }

        private static string SizeKind(int size) => size switch { 1 => "Solo", 2 => "Duo", _ => "Group" };

        private static DBAutoBotMob Mob(string name, int level, int size)
        {
            string kind = SizeKind(size);
            // The display name is already capped at 64 characters. Use that same bounded value
            // for the learning key so procedural or otherwise unique monster names cannot grow this
            // process-wide dictionary with an unbounded amount of string data.
            string keyName = Truncate(name, 64).ToLowerInvariant();
            string key = $"{keyName}|{level / 5}|{kind}";
            if (!_mobs.TryGetValue(key, out DBAutoBotMob mob))
            {
                mob = new DBAutoBotMob { MobKey = key, Name = Truncate(name, 64), LevelBand = level / 5, SizeKind = kind };
                _mobs[key] = mob;
                _mobEvictionOrder.Enqueue(key);
            }
            _dirtyMobs.Add(mob);
            return mob;
        }

        private static void TrimMobs()
        {
            int inspected = 0;
            int available = _mobEvictionOrder.Count;
            while (_mobs.Count > MaxMobsInMemory && inspected++ < available)
            {
                string key = _mobEvictionOrder.Dequeue();
                if (!_mobs.TryGetValue(key, out DBAutoBotMob mob))
                    continue;

                if (_dirtyMobs.Contains(mob))
                {
                    _mobEvictionOrder.Enqueue(key);
                    continue;
                }

                _mobs.Remove(key);
                UpdateKiller(mob, known: false);
            }
        }

        internal static void MobKilled(string name, int partyLevel, int partySize)
        {
            if (string.IsNullOrEmpty(name))
                return;
            lock (_mobs)
            {
                DBAutoBotMob mob = Mob(name, partyLevel, partySize);
                mob.Kills++;
                UpdateKiller(mob);
            }
        }

        internal static void MobKilledABot(string name, int partyLevel, int partySize)
        {
            if (string.IsNullOrEmpty(name))
                return;
            lock (_mobs)
            {
                DBAutoBotMob mob = Mob(name, partyLevel, partySize);
                mob.Deaths++;
                UpdateKiller(mob);
            }
        }

        /// <summary>
        /// A kind of monster that keeps killing bots of this level and party size: treated as too strong,
        /// so it is neither pulled nor walked past, whatever its colour says.
        /// </summary>
        internal static bool IsKnownKiller(string name, int partyLevel, int partySize)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            // Mob() stores a bounded name in its key. Keep the lookup identical for unusually long
            // names; the common short-name path below remains allocation-free.
            if (name.Length > 64)
            {
                string boundedName = Truncate(name, 64).ToLowerInvariant();
                return IsKnownKillerKey($"{boundedName}|{partyLevel / 5}|{SizeKind(partySize)}".AsSpan());
            }

            // Persisted keys stay unchanged. Read them through a span so every
            // monster examined during targeting/camp searches needn't allocate
            // another lowercased name and composite key.
            int length = name.Length + 32;
            char[] rented = length > MobKeyBufferSize ? ArrayPool<char>.Shared.Rent(length) : null;
            Span<char> key = rented ?? (_mobKeyBuffer ??= new char[MobKeyBufferSize]);
            try
            {
                int written = name.AsSpan().ToLowerInvariant(key);
                key[written++] = '|';
                string kind = SizeKind(partySize);
                if (!(partyLevel / 5).TryFormat(key.Slice(written, key.Length - written - kind.Length - 1), out int digits))
                    // An unusual culture can have an arbitrarily long negative
                    // sign. Retain the original formatting behavior in that case.
                    return IsKnownKillerKey($"{name.ToLowerInvariant()}|{partyLevel / 5}|{SizeKind(partySize)}".AsSpan());
                written += digits;
                key[written++] = '|';
                kind.AsSpan().CopyTo(key[written..]);
                written += kind.Length;
                return IsKnownKillerKey(key[..written]);
            }
            finally
            {
                if (rented != null) ArrayPool<char>.Shared.Return(rented);
            }
        }

        private static bool IsKnownKillerKey(ReadOnlySpan<char> key)
        {
            HashSet<string> killers = _killers;
            return killers.Count > 0 && killers.GetAlternateLookup<ReadOnlySpan<char>>().Contains(key);
        }

        internal static List<DBAutoBotMob> KnownKillers()
        {
            lock (_mobs)
                return _mobs.Values.Where(IsKiller).ToList();
        }

        #endregion

        #region Saving and loading

        private static long _nextSave;
        private const int SaveIntervalMilliseconds = 5 * 60_000;

        /// <summary>Saves what changed every few minutes, on the background writer.</summary>
        internal static void Tick(long now)
        {
            if (now < _nextSave)
                return;
            _nextSave = now + SaveIntervalMilliseconds;
            SaveChanged();
        }

        internal static void SaveChanged()
        {
            List<DataObject> rows = new();
            lock (_camps)
            {
                rows.AddRange(_dirtyCamps);
                _dirtyCamps.Clear();
                TrimCamps();
            }
            lock (_mobs)
            {
                rows.AddRange(_dirtyMobs);
                _dirtyMobs.Clear();
                TrimMobs();
            }
            if (rows.Count == 0)
                return;

            BotWrites.Enqueue(() =>
            {
                foreach (DataObject row in rows)
                {
                    try
                    {
                        row.Dirty = true;
                        if (row.IsPersisted)
                            GameServer.Database.SaveObject(row);
                        else
                            GameServer.Database.AddObject(row);
                    }
                    catch (Exception e)
                    {
                        log.Error("Saving what the bots learned failed", e);
                    }
                }
            });
        }

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            try
            {
                Load();
                log.Info($"Autonomous bots remember {_camps.Count} camps and {_mobs.Count} kinds of monster.");
            }
            catch (Exception ex)
            {
                log.Error("Loading what the autonomous bots learned failed", ex);
            }
        }

        /// <summary>Reads back what was learned before.</summary>
        internal static void Load()
        {
            {
                lock (_camps)
                {
                    foreach (DBAutoBotCamp camp in GameServer.Database.SelectAllObjects<DBAutoBotCamp>())
                    {
                        _camps[camp.CampKey] = camp;
                        _campEvictionOrder.Enqueue(camp.CampKey);
                    }
                    TrimCamps();
                }
                lock (_mobs)
                {
                    foreach (DBAutoBotMob mob in GameServer.Database.SelectAllObjects<DBAutoBotMob>())
                    {
                        _mobs[mob.MobKey] = mob;
                        _mobEvictionOrder.Enqueue(mob.MobKey);
                    }
                    _killers = new(_mobs.Values.Where(IsKiller).Select(mob => mob.MobKey));
                    TrimMobs();
                }
            }
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args) => SaveChanged();

        /// <summary>For tests: forget everything learned.</summary>
        internal static void Forget()
        {
            lock (_camps)
            {
                _camps.Clear();
                _dirtyCamps.Clear();
                _campEvictionOrder.Clear();
            }
            lock (_mobs)
            {
                _mobs.Clear();
                _killers = new();
                _dirtyMobs.Clear();
                _mobEvictionOrder.Clear();
            }
            while (_incidents.TryDequeue(out _)) { }
            _averageCampRateAt = long.MinValue / 2;
        }

        #endregion
    }
}
