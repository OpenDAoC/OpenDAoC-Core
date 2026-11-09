using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DOL.GS.Bots
{
    /// <summary>A monster as the spot finder sees it.</summary>
    public readonly record struct SpotMob(Vector3 Position, int Level, bool Aggressive, bool Named, string Name = "");

    /// <summary>A patch of ground with monsters a party could camp.</summary>
    public sealed class HuntingSpot
    {
        public ushort Region { get; init; }
        public Vector3 Center { get; init; }
        public int Prey { get; init; }
        public int Danger { get; init; }
        public int AverageLevel { get; init; }
        /// <summary>Colours outside the party's band it was chosen with, for want of anything better.</summary>
        public int ConSlack { get; init; }
        /// <summary>Prey within <see cref="HuntingSpots.AreaRadius"/>, the supply the camp can draw on.</summary>
        public int AreaPrey { get; init; }
        public double Score { get; set; }

        public override string ToString() => $"region {Region} ({Center.X:0},{Center.Y:0}) lvl~{AverageLevel}, {Prey} prey, score {Score:0.0}";
    }

    /// <summary>
    /// Finds where a party of a given level should hunt: groups monsters into cells and scores each
    /// cell by how many monsters it has in the party's level band, minus anything too dangerous
    /// nearby and the distance to walk. Pure apart from the monster list it is given.
    /// </summary>
    public static class HuntingSpots
    {
        public const int CellSize = 2400;
        /// <summary>
        /// Monsters in the party's level range a camp needs within pulling range, so it isn't cleared and
        /// left after a few pulls: 5 alone, 7 for a duo, 4 + 2 per member for a group.
        /// </summary>
        public static int MinimumPrey(int partySize) => partySize switch
        {
            <= 1 => 5,
            2 => 7,
            _ => 4 + 2 * partySize
        };
        /// <summary>How far from a spot's centre the party pulls.</summary>
        public const int CampRadius = 1800;
        /// <summary>How far around a camp counts as its supply of monsters.</summary>
        public const int AreaRadius = 6000;
        /// <summary>A camp with someone else this close to it is taken.</summary>
        public const int TakenRadius = 4000;

        /// <summary>Score lost per party or player already at a camp, when every good camp is taken.</summary>
        public const double CrowdPenalty = 120;

        /// <summary>
        /// The camp to go to: the best one nobody is at, or when every one is taken the best allowing for
        /// how many are there already. Never none while there is a camp at all: a party with nowhere to go
        /// used to wait in town, and every such party ended up in one crowd there.
        /// </summary>
        public static HuntingSpot Choose(List<HuntingSpot> spots, IReadOnlyCollection<(ushort Region, Vector3 Position)> occupied)
        {
            HuntingSpot free = null, shared = null;
            double sharedScore = 0;
            foreach (HuntingSpot spot in spots)
            {
                int neighbours = 0;
                foreach ((ushort region, Vector3 position) in occupied)
                    if (Occupies(spot, region, position)) neighbours++;
                if (neighbours == 0 && (free == null || spot.Score.CompareTo(free.Score) > 0))
                    free = spot;
                double score = spot.Score - CrowdPenalty * neighbours;
                if (shared == null || score.CompareTo(sharedScore) > 0)
                {
                    shared = spot;
                    sharedScore = score;
                }
            }
            return free ?? shared;
        }

        /// <summary>
        /// Drops camps someone is already at (players hunting, another bot party), as a player looking
        /// for a spot would move on.
        /// </summary>
        public static List<HuntingSpot> Untaken(IEnumerable<HuntingSpot> spots, IReadOnlyCollection<(ushort Region, Vector3 Position)> occupied)
        {
            List<HuntingSpot> free = new();
            foreach (HuntingSpot spot in spots)
                if (!IsTaken(spot, occupied)) free.Add(spot);
            return free;
        }

        internal static bool IsTaken(HuntingSpot spot, IReadOnlyCollection<(ushort Region, Vector3 Position)> occupied)
        {
            foreach ((ushort region, Vector3 position) in occupied)
                if (Occupies(spot, region, position)) return true;
            return false;
        }

        private static bool Occupies(HuntingSpot spot, ushort region, Vector3 position)
            => region == spot.Region && Vector2.Distance(new(position.X, position.Y), new(spot.Center.X, spot.Center.Y)) <= TakenRadius;

        /// <summary>Aggressive monsters this close to a fight may join it.</summary>
        public const int PackRadius = 400;

        /// <summary>How many aggressive monsters beside the one pulled a party of this size takes on.</summary>
        public static int MaxNeighbours(int partySize) => partySize switch
        {
            1 => 1,
            2 => 2,
            _ => partySize
        };

        // Con colours, as the game shows them: -3 grey, -2 green, -1 blue, 0 yellow, 1 orange, 2 red, 3 purple.
        public const int Green = -2, Blue = -1, Yellow = 0, Orange = 1, Red = 2;

        /// <summary>The con colour of a monster of <paramref name="mobLevel"/> to a party of <paramref name="partyLevel"/>.</summary>
        public static int ConOf(int partyLevel, int mobLevel) => CharacterConLevelGrid.GetConLevel(partyLevel, mobLevel);

        /// <summary>
        /// The con colours a party hunts, as players do: alone blue (green and yellow at a push), in a duo
        /// yellow (blue to orange), in a group orange and red.
        /// </summary>
        public static (int Min, int BestMin, int BestMax, int Max) ConBand(int partySize, int partyLevel = int.MaxValue) => partySize switch
        {
            // Under level 4 every party, groups too, hunts blues and yellows only.
            > 1 when BlueYellowOnly(partyLevel) => (Blue, Blue, Yellow, Yellow),
            1 => (Green, Blue, Blue, Yellow),
            2 => (Blue, Yellow, Yellow, Orange),
            // Full groups hunt orange and red; yellow only when nothing better is about (con slack).
            _ => (Orange, Orange, Red, Red)
        };

        /// <summary>A bot on its own under level 5 picks blues and nothing else, whatever else is about.</summary>
        public static bool OnlyBlues(int partyLevel, int partySize) => partySize == 1 && partyLevel < 5;

        /// <summary>Parties under level 4 never take on anything but blues and yellows, even in a full group.</summary>
        public static bool BlueYellowOnly(int partyLevel) => partyLevel < 4;

        /// <summary>Monsters that would kill the party if they joined in: aggressive above its band, or named at its top.</summary>
        public static bool IsDangerous(SpotMob mob, int partyLevel, int partySize, int conSlack = 0)
        {
            int con = ConOf(partyLevel, mob.Level);
            int max = ConBand(partySize, partyLevel).Max + conSlack;
            return (mob.Aggressive && con > max) || (mob.Named && con >= max);
        }

        /// <param name="conSlack">Colours either side of the band also count, for areas with nothing better.</param>
        public static bool IsPrey(SpotMob mob, int partyLevel, int partySize, int conSlack = 0)
        {
            (int min, _, _, int max) = ConBand(partySize, partyLevel);
            int con = ConOf(partyLevel, mob.Level);
            return PreyInBand(mob, con, min - conSlack, max + conSlack, OnlyBlues(partyLevel, partySize), BlueYellowOnly(partyLevel));
        }

        private static bool PreyInBand(SpotMob mob, int con, int min, int max, bool onlyBlues, bool blueYellowOnly = false)
        {
            if (onlyBlues)
                return !mob.Named && con == Blue;
            if (blueYellowOnly)
                return !mob.Named && con is Blue or Yellow;
            return !mob.Named && con >= min && con <= max && con is > -3 and < 3;
        }

        /// <summary>How much a monster is worth hunting: the party's own colours count most, the edges of its band less.</summary>
        public static int PreyWeight(int con, int partySize, int partyLevel = int.MaxValue)
        {
            if (BlueYellowOnly(partyLevel) && con is not (Blue or Yellow))
                return 0;
            (int min, int bestMin, int bestMax, int max) = ConBand(partySize, partyLevel);
            if (con is <= -3 or >= 3)
                return 0;
            if (con < min || con > max)
                return 1; // Only with slack: better than nothing.
            return con >= bestMin && con <= bestMax ? 10 : 4;
        }

        /// <summary>Every cell worth hunting, best first.</summary>
        /// <param name="minimumScale">Below 1 accepts smaller camps, when no camp in reach is big enough.</param>
        public static List<HuntingSpot> Rank(ushort region, IEnumerable<SpotMob> mobs, int partyLevel, int partySize, Vector3 from, Func<double> random = null,
            int conSlack = 0, double minimumScale = 1, bool scoreDistance = true)
            => RankCore(region, mobs, partyLevel, partySize, from, random, conSlack, minimumScale, scoreDistance, sort: true);

        private static int RequiredPrey(int partySize, double minimumScale)
            => Math.Max(MinimumPrey(1) - 2, (int)Math.Ceiling(MinimumPrey(partySize) * minimumScale));

        /// <summary>Prey needed around a camp: groups clear a camp fast, so they need twice their camp minimum in the area.</summary>
        private static int RequiredAreaPrey(int partySize, double minimumScale)
            => partySize >= 3 && minimumScale >= 1 ? 2 * MinimumPrey(partySize) : RequiredPrey(partySize, minimumScale); // Sparse areas fall back to the camp minimum.

        private static List<HuntingSpot> RankCore(ushort region, IEnumerable<SpotMob> mobs, int partyLevel, int partySize, Vector3 from,
            Func<double> random, int conSlack, double minimumScale, bool scoreDistance, bool sort)
        {
            Dictionary<(int, int), List<SpotMob>> cells = CellsOf(mobs);

            int minimum = RequiredPrey(partySize, minimumScale);
            List<HuntingSpot> spots = new();
            (int baseMin, int bestMin, int bestMax, int baseMax) = ConBand(partySize, partyLevel);
            int min = baseMin - conSlack, max = baseMax + conSlack;
            bool onlyBlues = OnlyBlues(partyLevel, partySize), blueYellowOnly = BlueYellowOnly(partyLevel);
            // Scratch lists reused for every cell: ranking runs for many parties and was a big source of garbage.
            List<SpotMob> cellPrey = _cellPrey ??= new();
            foreach (((int x, int y) key, List<SpotMob> cell) in cells)
            {
                cellPrey.Clear();
                Vector3 sum = Vector3.Zero;
                foreach (SpotMob mob in cell)
                {
                    if (PreyInBand(mob, ConOf(partyLevel, mob.Level), min, max, onlyBlues, blueYellowOnly))
                    {
                        cellPrey.Add(mob);
                        sum += mob.Position;
                    }
                }
                if (cellPrey.Count == 0)
                    continue;

                // Camp in the middle of the prey, on ground a monster actually stands on, so pulls stay short.
                Vector3 center = sum / cellPrey.Count;
                Vector3 anchor = cellPrey[0].Position;
                float closest = float.MaxValue;
                foreach (SpotMob mob in cellPrey)
                {
                    float distance = Vector3.DistanceSquared(mob.Position, center);
                    if (distance < closest)
                    {
                        closest = distance;
                        anchor = mob.Position;
                    }
                }

                // Everything within pulling range of the camp, from this cell and its neighbours.
                int preyCount = 0, danger = 0, levels = 0;
                double weight = 0;
                Vector2 anchor2 = new(anchor.X, anchor.Y);
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (!cells.TryGetValue((key.x + dx, key.y + dy), out List<SpotMob> near))
                            continue;
                        foreach (SpotMob mob in near)
                        {
                            if (!(Vector2.DistanceSquared(new(mob.Position.X, mob.Position.Y), anchor2) <= CampRadius * (float) CampRadius))
                                continue;
                            int con = ConOf(partyLevel, mob.Level);
                            if ((mob.Aggressive && con > max) || (mob.Named && con >= max))
                                danger++;
                            else if (PreyInBand(mob, con, min, max, onlyBlues, blueYellowOnly))
                            {
                                preyCount++;
                                levels += mob.Level;
                                weight += con < baseMin || con > baseMax ? 1
                                    : con >= bestMin && con <= bestMax ? 10 : 4;
                            }
                        }
                    }
                }

                // Enough monsters in the party's level range to keep it busy: more for a bigger party;
                // and nothing that would wipe it.
                if (preyCount < minimum || danger > 0)
                    continue;

                int areaPrey = 0;
                int areaCells = (int) Math.Ceiling(AreaRadius / (double) CellSize);
                for (int dx = -areaCells; dx <= areaCells; dx++)
                {
                    for (int dy = -areaCells; dy <= areaCells; dy++)
                    {
                        if (!cells.TryGetValue((key.x + dx, key.y + dy), out List<SpotMob> near))
                            continue;
                        foreach (SpotMob mob in near)
                            if (Vector2.DistanceSquared(new(mob.Position.X, mob.Position.Y), anchor2) <= AreaRadius * (float) AreaRadius
                                && PreyInBand(mob, ConOf(partyLevel, mob.Level), min, max, onlyBlues, blueYellowOnly))
                                areaPrey++;
                    }
                }
                if (areaPrey < RequiredAreaPrey(partySize, minimumScale))
                    continue;

                int averageLevel = (int) Math.Round(levels / (double) preyCount);

                // The party's own colours count most: a field of blues is no camp for a group.
                double score = Math.Min(weight, 10 * 2 * MinimumPrey(partySize))
                    + Math.Min(areaPrey, 4 * MinimumPrey(partySize)) // Bigger areas win, and last longer.
                    - (scoreDistance ? Vector2.Distance(new(from.X, from.Y), new(anchor.X, anchor.Y)) / DistancePerPoint : 0)
                    + (random?.Invoke() ?? 0) * 15;   // Not every party at this level picks the same field.

                spots.Add(new HuntingSpot { Region = region, Center = anchor, Prey = preyCount, Danger = danger, AverageLevel = averageLevel, Score = score, ConSlack = conSlack, AreaPrey = areaPrey });
            }

            if (sort) spots.Sort((a, b) => b.Score.CompareTo(a.Score));
            return spots;
        }

        [ThreadStatic]
        private static List<SpotMob> _cellPrey;

        // The grid of a scan, built once per scan (scans are shared for a few seconds) instead of per ranking.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<SpotMob>, Lazy<Dictionary<(int, int), List<SpotMob>>>> _cellsByScan = new();

        private static Dictionary<(int, int), List<SpotMob>> CellsOf(IEnumerable<SpotMob> mobs)
        {
            if (mobs is List<SpotMob> list)
                return _cellsByScan.GetValue(list, static scan => new Lazy<Dictionary<(int, int), List<SpotMob>>>(() => BuildCells(scan))).Value;
            return BuildCells(mobs);
        }

        private static Dictionary<(int, int), List<SpotMob>> BuildCells(IEnumerable<SpotMob> mobs)
        {
            Dictionary<(int, int), List<SpotMob>> cells = new();
            foreach (SpotMob mob in mobs)
            {
                (int, int) key = CellOf(mob.Position);
                if (!cells.TryGetValue(key, out List<SpotMob> list))
                    cells[key] = list = new List<SpotMob>();
                list.Add(mob);
            }
            return cells;
        }

        // Keyed by the scan it was ranked from (compared by reference), so a fresh scan is always ranked afresh.
        private readonly record struct RankKey(ushort Region, List<SpotMob> Mobs, int Level, int Size, int Slack, double Scale);
        private readonly record struct GeometryKey(ushort Region, List<SpotMob> Mobs, int Level, int Size, int Slack);
        private static readonly BotSnapshotCache<RankKey, List<HuntingSpot>> _ranked = new(RankCacheMilliseconds);
        private static readonly BotSnapshotCache<GeometryKey, List<HuntingSpot>> _geometry = new(RankCacheMilliseconds);
        private const int RankCacheMilliseconds = 15000; // Camps change slowly; ranking was the next biggest source of garbage.

        /// <summary>
        /// Rank, shared for a few seconds between parties of the same level and size in a region (camp
        /// search after a restart ran it for hundreds of parties at once), with each party's distance
        /// and a little randomness added on top.
        /// </summary>
        /// <summary>
        /// Distance that costs a camp one point of score. Travel was over half of all groups' time: a
        /// camp 20,000 away costs 100 points, a third of a full group camp, so a nearer camp wins.
        /// </summary>
        public const double DistancePerPoint = 200;

        public static List<HuntingSpot> RankShared(ushort region, List<SpotMob> mobs, int partyLevel, int partySize, Vector3 from, Func<double> random, int conSlack, double minimumScale)
        {
            long now = GameLoop.GameLoopTime;
            RankKey key = new(region, mobs, partyLevel, partySize, conSlack, minimumScale);
            List<HuntingSpot> spots = _ranked.GetOrCreate(key, now, key,
                static request =>
                {
                    GeometryKey geometryKey = new(request.Region, request.Mobs, request.Level, request.Size, request.Slack);
                    List<HuntingSpot> geometry = _geometry.GetOrCreate(geometryKey, GameLoop.GameLoopTime, geometryKey,
                        static input => RankCore(input.Region, input.Mobs, input.Level, input.Size, Vector3.Zero,
                            null, input.Slack, 0, scoreDistance: false, sort: false));
                    int minimum = RequiredPrey(request.Size, request.Scale);
                    int areaMinimum = RequiredAreaPrey(request.Size, request.Scale);
                    List<HuntingSpot> selected = new();
                    foreach (HuntingSpot spot in geometry)
                        if (spot.Prey >= minimum && spot.AreaPrey >= areaMinimum) selected.Add(spot);
                    // Filter in original cell order before sorting. Sorting the raw
                    // geometry first would change equal-score ordering and associate
                    // a party's random rolls with different camps.
                    selected.Sort((a, b) => b.Score.CompareTo(a.Score));
                    return selected;
                });

            return spots.Select(spot => new HuntingSpot
            {
                Region = spot.Region, Center = spot.Center, Prey = spot.Prey, Danger = spot.Danger, AverageLevel = spot.AverageLevel, ConSlack = spot.ConSlack, AreaPrey = spot.AreaPrey,
                Score = spot.Score - Vector2.Distance(new(from.X, from.Y), new(spot.Center.X, spot.Center.Y)) / DistancePerPoint + (random?.Invoke() ?? 0) * 15
            }).OrderByDescending(spot => spot.Score).ToList();
        }

        private static (int, int) CellOf(Vector3 position) => ((int) Math.Floor(position.X / CellSize), (int) Math.Floor(position.Y / CellSize));

        private static readonly BotSnapshotCache<(ushort, eRealm), List<SpotMob>> _scans = new(ScanCacheMilliseconds);
        private const int ScanCacheMilliseconds = 15000; // Camps change slowly: share a scan (and its rankings) longer.

        /// <summary>Forgets every cached scan and ranking (tests that clear the world between runs).</summary>
        public static void ClearCaches()
        {
            _scans.Clear();
            _ranked.Clear();
            _geometry.Clear();
            BotParty.ClearCampCaches();
        }

        /// <summary>
        /// The live monsters of a region, as spot candidates for <paramref name="viewer"/>. Kept for a few
        /// seconds per region and realm: many parties looking for camps at once share one pass over the
        /// region instead of each walking every object in it.
        /// </summary>
        public static List<SpotMob> Scan(Region region, GamePlayer viewer)
        {
            if (region == null)
                return new List<SpotMob>();

            long now = GameLoop.GameLoopTime;
            return _scans.GetOrCreate((region.ID, viewer.Realm), now, (region, viewer),
                static request => ScanNow(request.Item1, request.Item2));
        }

        /// <summary>The checks a move into the zone makes (<see cref="GamePlayer.MoveTo"/>), without its side effects.</summary>
        internal static bool CanEnter(GamePlayer player, Zone zone)
        {
            uint privilegeLevel = player.Client?.Account?.PrivLevel ?? (uint) ePrivLevel.Player;
            if (HomelandProtection.ShouldDenyEntry(player.Realm, zone.ZoneRegion.ID, zone.IsRvR, privilegeLevel))
                return false;
            return !zone.IsRvR || RealmSwitchingTimer.HasMinimumBtClientRvrVersion(player);
        }

        private static List<SpotMob> ScanNow(Region region, GamePlayer viewer)
        {
            List<SpotMob> mobs = new();
            if (region == null)
                return mobs;

            BotScanZoneLookup zones = region.Zones.Count > 4 ? new(region.Zones) : null;
            Dictionary<ushort, bool> enterable = new();
            foreach (GameObject obj in region.Objects)
            {
                if (obj is not GameNPC npc || npc.ObjectState != GameObject.eObjectState.Active || !npc.IsAlive)
                    continue;
                if ((npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0 || npc.Realm != eRealm.None)
                    continue;
                if (npc is GameTrainer or GameMerchant or GameTeleporter or GameTrainingDummy)
                    continue;
                // Only camps the party may walk into: not another realm's homeland, nor an RvR zone it
                // can't enter (bots have no client version). Parties stood for good at such a border,
                // their recall refused too.
                Region current = npc.CurrentRegion;
                Zone zone = zones != null && ReferenceEquals(current, region)
                    ? zones.Find(npc.X, npc.Y) : current?.GetZone(npc.X, npc.Y);
                if (zone == null)
                    continue;
                if (!enterable.TryGetValue(zone.ID, out bool canEnter))
                    enterable[zone.ID] = canEnter = CanEnter(viewer, zone);
                if (!canEnter)
                    continue;
                if (!GameServer.ServerRules.IsAllowedToAttack(viewer, npc, true))
                    continue;

                bool aggressive = npc.Brain is DOL.AI.Brain.StandardMobBrain brain && brain.AggroLevel > 0 && brain.AggroRange > 0;
                mobs.Add(new SpotMob(new Vector3(npc.X, npc.Y, npc.Z), npc.Level, aggressive, npc.IsNamed, npc.Name));
            }

            return mobs;
        }
    }
}
