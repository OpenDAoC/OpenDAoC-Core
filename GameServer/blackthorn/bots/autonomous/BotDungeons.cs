using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Blackthorn.GS;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Dungeon doors and which dungeons suit a party. Blackthorn's entrances and exits are invisible
    /// <see cref="NPCArea_ZonePoint"/>s that move a player who walks into them to their
    /// <see cref="ZonePointTarget"/>s. Each becomes a travel link (walk in, land inside), and a dungeon
    /// is a hunting candidate when its monsters' levels overlap the colours the party hunts.
    /// </summary>
    public static class BotDungeons
    {
        /// <summary>Walking into the entrance and the zone load, counted as walking distance.</summary>
        public const float EnterOverhead = 500;
        /// <summary>The leader stops this far from an entrance's centre to gather, outside its trigger (100 around each of its points).</summary>
        public const int GatherDistance = 320;
        /// <summary>Within this of the entrance's centre the party has reached it.</summary>
        public const int BoardReach = 450;
        private const long DoorRefreshMilliseconds = 10 * 60_000;
        private const long LevelRefreshMilliseconds = 5 * 60_000;

        /// <summary>One way through: walk into <see cref="Board"/> (named <see cref="Name"/>), land at <see cref="Landing"/>.</summary>
        public sealed record Door(string Name, WorldPoint Board, WorldPoint Landing, eRealm Realm);

        /// <summary>A dungeon to hunt: where its entrance lands, and the walk (as distance) to that entrance.</summary>
        public readonly record struct Candidate(WorldPoint Entrance, WorldPoint Landing, float Approach);

        private static (long At, List<Door> Doors) _doors = (long.MinValue, null);
        private static readonly object _lock = new();
        private static readonly BotSnapshotCache<ushort, (int Low, int High, int Count)> _levels = new((int) LevelRefreshMilliseconds);

        /// <summary>Whether every zone of the region is a dungeon zone.</summary>
        internal static bool IsDungeon(Region region)
            => region is { IsInstance: false } && region.Zones.Count > 0 && region.Zones.All(zone => zone.IsDungeon);

        internal static bool IsDungeon(ushort regionId) => IsDungeon(WorldMgr.GetRegion(regionId));

        /// <summary>Every door into or out of a dungeon, for every realm. Cached: they don't move.</summary>
        public static List<Door> Doors()
        {
            long now = GameLoop.GameLoopTime;
            lock (_lock)
                if (_doors.Doors != null && now - _doors.At < DoorRefreshMilliseconds)
                    return _doors.Doors;

            List<Door> doors = new();
            // Each entrance is a few area NPCs of one name around the doorway.
            foreach (var group in NPCArea_ZonePoint.AllZonePoints.ToList()
                         .Where(point => point != null && point.GetType() == typeof(NPCArea_ZonePoint)
                                         && point.ObjectState == GameObject.eObjectState.Active
                                         && point.CurrentRegion is { IsInstance: false, IsDisabled: false })
                         .GroupBy(point => (point.Name, point.CurrentRegionID)))
            {
                NPCArea_ZonePoint first = group.First();
                if (first.jumpToNPCs == null || first.jumpToNPCs.Count == 0)
                {
                    try { first.RelinkJumpTo(); }
                    catch { continue; }
                }
                List<ZonePointTarget> targets = first.jumpToNPCs;
                if (targets == null || targets.Count == 0 || first.LeadsToShroudedIsles)
                    continue;

                Vector3 center = Vector3.Zero;
                foreach (NPCArea_ZonePoint point in group)
                    center += new Vector3(point.X, point.Y, point.Z);
                center /= group.Count();
                WorldPoint board = new(group.Key.CurrentRegionID, center, group.Key.Name);

                foreach (ZonePointTarget target in targets)
                {
                    if (target == null || WorldMgr.GetRegion(target.CurrentRegionID) is not { IsInstance: false, IsDisabled: false })
                        continue;
                    if (target.CurrentRegionID == board.Region || !IsDungeon(board.Region) && !IsDungeon(target.CurrentRegionID))
                        continue;
                    doors.Add(new Door(group.Key.Name, board, new WorldPoint(target.CurrentRegionID, new Vector3(target.X, target.Y, target.Z),
                        WorldMgr.GetRegion(target.CurrentRegionID)?.Description), target.Realm));
                }
            }

            lock (_lock)
                _doors = (now, doors);
            return doors;
        }

        /// <summary>Forgets the doors (tests that build their own world).</summary>
        internal static void ClearCaches()
        {
            lock (_lock)
                _doors = (long.MinValue, null);
            _levels.Clear();
        }

        /// <summary>
        /// The doors a player of <paramref name="realm"/> would be sent through, as
        /// <see cref="NPCArea_ZonePoint.OnEnterArea"/> picks: a target of the realm or of none, else any.
        /// </summary>
        public static IEnumerable<Door> DoorsFor(eRealm realm)
        {
            foreach (var group in Doors().GroupBy(door => (door.Name, door.Board.Region)))
            {
                Door pick = group.FirstOrDefault(door => door.Realm == realm || door.Realm == eRealm.None) ?? group.First();
                // Targets of one realm can be a few steps apart; any of them lands in the same place.
                yield return pick;
            }
        }

        /// <summary>Doors every living member may walk through, as travel links.</summary>
        internal static IEnumerable<TravelLink> Links(IReadOnlyList<GamePlayer> living, eRealm realm)
        {
            foreach (Door door in DoorsFor(realm))
            {
                if (!MayEnter(living, door))
                    continue;
                yield return new TravelLink(TravelLegKind.ZonePoint, door.Board, door.Landing, door.Name, EnterOverhead);
            }
        }

        internal static bool MayEnter(IReadOnlyList<GamePlayer> living, Door door)
        {
            Zone from = WorldMgr.GetRegion(door.Board.Region)?.GetZone((int) door.Board.Position.X, (int) door.Board.Position.Y);
            Zone to = WorldMgr.GetRegion(door.Landing.Region)?.GetZone((int) door.Landing.Position.X, (int) door.Landing.Position.Y);
            if (from == null || to == null)
                return false;
            foreach (GamePlayer member in living)
                if (!HuntingSpots.CanEnter(member, from) || !HuntingSpots.CanEnter(member, to))
                    return false;
            return true;
        }

        /// <summary>
        /// Dungeons worth a look for a party of this level and size: entered from a region it hunts
        /// (<paramref name="regions"/>), open to every member, with monsters in its colours. The
        /// nearest entrance of each, with the walk to it from where the party is (or from town, for
        /// an entrance in another region).
        /// </summary>
        internal static List<Candidate> Candidates(IReadOnlyList<GamePlayer> members, eRealm realm, int level, int size,
            IReadOnlyCollection<ushort> regions, WorldPoint here, WorldPoint town)
        {
            List<GamePlayer> living = members.Where(member => member is { IsAlive: true }).ToList();
            Dictionary<ushort, Candidate> best = new();
            if (living.Count == 0)
                return new List<Candidate>();
            foreach (Door door in DoorsFor(realm))
            {
                if (!regions.Contains(door.Board.Region) || !IsDungeon(door.Landing.Region) || IsDungeon(door.Board.Region))
                    continue;
                if (!Walkable(door.Landing.Region) || !Suits(door.Landing.Region, level, size) || !MayEnter(living, door))
                    continue;
                WorldPoint start = here.Region == door.Board.Region ? here : town;
                float walk = BotTravelNetwork.WalkCost(start, door.Board);
                if (float.IsPositiveInfinity(walk))
                    continue;
                float approach = walk + EnterOverhead;
                if (!best.TryGetValue(door.Landing.Region, out Candidate known) || approach < known.Approach)
                    best[door.Landing.Region] = new Candidate(door.Board, door.Landing, approach);
            }
            return best.Values.ToList();
        }

        /// <summary>
        /// Whether bots can walk the dungeon: every zone of it has a navmesh. Most dungeons have none
        /// yet, and a bot never walks without one, so a party sent there would stand at the door.
        /// </summary>
        public static bool Walkable(ushort regionId)
        {
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            Region region = WorldMgr.GetRegion(regionId);
            return pathing is { IsAvailable: true } && region != null && region.Zones.Count > 0 && region.Zones.All(pathing.HasNavmesh);
        }

        /// <summary>
        /// Whether the bulk of a dungeon's monsters (the middle 80% by level) reaches into the colours
        /// the party hunts. The camp search then finds whether there is a camp in them.
        /// </summary>
        public static bool Suits(ushort regionId, int level, int size)
        {
            (int low, int high, int count) = LevelsOf(regionId);
            if (count < HuntingSpots.MinimumPrey(size))
                return false;
            (int min, _, _, int max) = HuntingSpots.ConBand(size);
            for (int mobLevel = low; mobLevel <= high; mobLevel++)
            {
                int con = HuntingSpots.ConOf(level, mobLevel);
                if (con >= min && con <= max && con is > -3 and < 3)
                    return true;
            }
            return false;
        }

        /// <summary>The 10th and 90th percentile level of a region's live monsters, and how many there are.</summary>
        public static (int Low, int High, int Count) LevelsOf(ushort regionId)
            => _levels.GetOrCreate(regionId, GameLoop.GameLoopTime, regionId, static id =>
            {
                Region region = WorldMgr.GetRegion(id);
                if (region == null)
                    return (0, 0, 0);
                List<int> levels = new();
                foreach (GameObject obj in region.Objects)
                {
                    if (obj is not GameNPC npc || npc.ObjectState != GameObject.eObjectState.Active || !npc.IsAlive || npc.Realm != eRealm.None)
                        continue;
                    if ((npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) != 0 || npc.IsNamed)
                        continue;
                    if (npc is GameTrainer or GameMerchant or GameTeleporter or GameTrainingDummy)
                        continue;
                    levels.Add(npc.Level);
                }
                if (levels.Count == 0)
                    return (0, 0, 0);
                levels.Sort();
                return (levels[levels.Count / 10], levels[Math.Min(levels.Count - 1, levels.Count * 9 / 10)], levels.Count);
            });
    }
}
