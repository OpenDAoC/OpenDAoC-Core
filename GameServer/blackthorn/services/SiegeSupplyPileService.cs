using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DOL.GS
{
    /// <summary>
    /// Spawns piles of battlefield supplies on the field around a keep under siege.
    ///
    /// The timer starts with the siege (the keep dropping into combat, see
    /// <see cref="SiegeAwardService"/>): the first pile about two minutes in, then one every 4-6
    /// minutes, at most <see cref="MaxPilesPerKeep"/> on the ground at once. Piles land between 40%
    /// and 85% of the siege radius from the keep, on open ground away from the walls, so going for
    /// them pulls people away from the main fight. When the siege ends spawning stops and whatever
    /// is left vanishes 30 minutes later; if a new siege of the same keep starts first, the old piles
    /// stay, count against the limit and are cleaned up with the new siege instead.
    /// </summary>
    public static class SiegeSupplyPileService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const int SuppliesPerPile = 50;
        public const int MaxPilesPerKeep = 4;
        public static readonly TimeSpan FirstPileDelay = TimeSpan.FromMinutes(2);
        public static readonly TimeSpan MinPileInterval = TimeSpan.FromMinutes(4);
        public static readonly TimeSpan MaxPileInterval = TimeSpan.FromMinutes(6);
        public static readonly TimeSpan CleanupDelay = TimeSpan.FromMinutes(30);
        private const int TickIntervalMs = 5 * 1000;

        private static readonly object _lock = new();
        private static readonly Dictionary<int, KeepPiles> _keeps = new();
        private static ECSGameTimer _timer;

        private sealed class KeepPiles
        {
            public bool Active;
            public DateTime NextSpawnAt;
            public readonly List<GameSupplyPile> Piles = new();
        }

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            SiegeAwardService.SiegeStarted += OnSiegeStarted;
            SiegeAwardService.SiegeEnded += OnSiegeEnded;
            _timer = new ECSGameTimer(new GameNPC(), Tick, TickIntervalMs);
        }

        private static void OnSiegeStarted(AbstractGameKeep keep, SiegeAwardService.ActiveSiege siege)
        {
            lock (_lock)
            {
                if (!_keeps.TryGetValue(keep.KeepID, out KeepPiles state))
                    _keeps[keep.KeepID] = state = new KeepPiles();

                state.Active = true;
                state.NextSpawnAt = DateTime.UtcNow + FirstPileDelay;

                // Piles left over from the last siege are adopted by this one.
                foreach (GameSupplyPile pile in state.Piles)
                    pile.ExpiresAt = DateTime.MaxValue;
            }
        }

        private static void OnSiegeEnded(AbstractGameKeep keep, SiegeAwardService.ActiveSiege siege, eRealm holdingRealm)
        {
            lock (_lock)
            {
                if (!_keeps.TryGetValue(keep.KeepID, out KeepPiles state))
                    return;

                state.Active = false;
                DateTime expires = DateTime.UtcNow + CleanupDelay;

                foreach (GameSupplyPile pile in state.Piles)
                    pile.ExpiresAt = expires;
            }
        }

        /// <summary>Spawns the next pile for a sieged keep now. For testing.</summary>
        public static GameSupplyPile SpawnNow(AbstractGameKeep keep)
        {
            lock (_lock)
            {
                if (!_keeps.TryGetValue(keep.KeepID, out KeepPiles state))
                    _keeps[keep.KeepID] = state = new KeepPiles { Active = SiegeAwardService.GetSiege(keep.KeepID) != null };

                return Spawn(keep, state);
            }
        }

        public static int CountPiles(int keepId)
        {
            lock (_lock)
                return _keeps.TryGetValue(keepId, out KeepPiles state) ? state.Piles.Count : 0;
        }

        public static List<GameSupplyPile> GetPiles(int keepId)
        {
            lock (_lock)
                return _keeps.TryGetValue(keepId, out KeepPiles state) ? state.Piles.ToList() : new List<GameSupplyPile>();
        }

        /// <summary>Takes charge of expiring a pile that was dropped by something else (salvage, wreckage).</summary>
        public static void Track(GameSupplyPile pile)
        {
            lock (_lock)
            {
                if (!_keeps.TryGetValue(pile.KeepID, out KeepPiles state))
                    _keeps[pile.KeepID] = state = new KeepPiles();

                state.Piles.Add(pile);
            }
        }

        public static void Forget(GameSupplyPile pile)
        {
            lock (_lock)
            {
                if (_keeps.TryGetValue(pile.KeepID, out KeepPiles state))
                    state.Piles.Remove(pile);
            }
        }

        private static int Tick(ECSGameTimer timer)
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                List<GameSupplyPile> expired = new();

                lock (_lock)
                {
                    foreach ((int keepId, KeepPiles state) in _keeps.ToList())
                    {
                        state.Piles.RemoveAll(p => p.ObjectState != GameObject.eObjectState.Active && p.ObjectState != GameObject.eObjectState.Inactive);
                        expired.AddRange(state.Piles.Where(p => p.ExpiresAt <= now));

                        if (state.Active && now >= state.NextSpawnAt)
                        {
                            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepId);

                            if (keep != null && state.Piles.Count < MaxPilesPerKeep)
                                Spawn(keep, state);

                            double minutes = MinPileInterval.TotalMinutes + Util.RandomDouble() * (MaxPileInterval - MinPileInterval).TotalMinutes;
                            state.NextSpawnAt = now + TimeSpan.FromMinutes(minutes);
                        }

                        if (!state.Active && state.Piles.Count == 0)
                            _keeps.Remove(keepId);
                    }
                }

                foreach (GameSupplyPile pile in expired)
                    pile.Delete();
            }
            catch (Exception ex)
            {
                log.Error("[SUPPLY PILES] Tick failed", ex);
            }

            return TickIntervalMs;
        }

        private static GameSupplyPile Spawn(AbstractGameKeep keep, KeepPiles state)
        {
            if (!TryFindSpot(keep, out Vector3 spot))
            {
                log.Warn($"[SUPPLY PILES] No open ground found around {keep.Name}");
                return null;
            }

            GameSupplyPile pile = new()
            {
                Supplies = SuppliesPerPile,
                Fresh = true,
                KeepID = keep.KeepID,
                X = (int)spot.X,
                Y = (int)spot.Y,
                Z = (int)spot.Z,
                Heading = (ushort)Util.Random(4095),
                CurrentRegionID = keep.Region,
                ExpiresAt = state.Active ? DateTime.MaxValue : DateTime.UtcNow + CleanupDelay,
            };

            if (!pile.AddToWorld())
                return null;

            state.Piles.Add(pile);
            log.Info($"[SUPPLY PILES] {SuppliesPerPile} supplies dropped near {keep.Name} at {pile.X},{pile.Y},{pile.Z} ({state.Piles.Count}/{MaxPilesPerKeep})");
            return pile;
        }

        private static bool Reachable(Region region, Zone zone, AbstractGameKeep keep, Vector3 spot)
        {
            if (region.GetZone(keep.X, keep.Y) != zone)
                return true;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            Vector3? start = pathing.GetClosestPoint(zone, new Vector3(keep.X, keep.Y, keep.Z), 256f, 256f, 512f, pathing.DefaultFilters);
            if (start == null)
                return true;
            WrappedPathfindingNode[] nodes = new WrappedPathfindingNode[512];
            PathfindingResult path = pathing.GetPathStraight(zone, start.Value, spot, pathing.DefaultFilters, nodes);
            return path.Status == PathfindingStatus.PathFound && path.NodeCount > 0
                && Vector3.DistanceSquared(nodes[path.NodeCount - 1].Position, spot) <= 100 * 100;
        }

        private static bool TryFindSpot(AbstractGameKeep keep, out Vector3 spot)
        {
            spot = default;
            Region region = WorldMgr.GetRegion(keep.Region);

            if (region == null)
                return false;

            int radius = Math.Max(2000, Properties.KEEP_SIEGE_RADIUS);

            for (int attempt = 0; attempt < 12; attempt++)
            {
                double angle = Util.RandomDouble() * Math.PI * 2;
                double distance = radius * (0.40 + Util.RandomDouble() * 0.45);
                int x = keep.X + (int)(Math.Cos(angle) * distance);
                int y = keep.Y + (int)(Math.Sin(angle) * distance);
                int z = keep.Z;
                Zone zone = region.GetZone(x, y);

                if (zone == null)
                    continue;

                if (zone.IsPathfindingEnabled)
                {
                    Vector3? ground = PathfindingProvider.Instance.GetClosestPoint(zone, new Vector3(x, y, z), 128f, 128f, 2048f, PathfindingProvider.Instance.DefaultFilters);

                    if (ground == null)
                        continue;

                    x = (int)ground.Value.X;
                    y = (int)ground.Value.Y;
                    z = (int)ground.Value.Z;
                }

                // Keep it outside the walls, on the battlefield.
                if (region.GetAreasOfSpot(x, y, z).OfType<KeepArea>().Any())
                    continue;

                // And on ground people can walk to from the keep: a navmesh point snapped onto a cliff top was
                // only reachable by a partial path, and gatherers stood at its end.
                if (zone.IsPathfindingEnabled && !Reachable(region, zone, keep, new Vector3(x, y, z)))
                    continue;

                spot = new Vector3(x, y, z);
                return true;
            }

            return false;
        }
    }
}
