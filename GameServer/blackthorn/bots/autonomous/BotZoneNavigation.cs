using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace DOL.GS.Bots
{
    /// <summary>Routes between zone meshes through verified openings instead of invented border hops.</summary>
    internal static class BotZoneNavigation
    {
        internal readonly record struct Portal(Vector3 Exit, Vector3 Entry);
        private sealed record PortalSet(long FromRevision, long ToRevision, Portal[] Points);
        private readonly record struct Visit(Zone Zone, Vector3 Position, Portal First, bool HasFirst, float Cost);
        private static readonly ConcurrentDictionary<(Zone From, Zone To), PortalSet> Portals = new();
        private readonly record struct VerifiedLeg(long Revision, bool Reachable, float Cost);
        private static readonly ConcurrentDictionary<(IPathfindingMgr Pathing, Zone Zone, Vector3 Start, Vector3 End), VerifiedLeg> Legs = new();
        private static readonly SemaphoreSlim RouteWorkers = new(2);
        internal readonly record struct CrossingResult(bool Found, Portal Crossing);
        [ThreadStatic] private static WrappedPathfindingNode[] _nodes;
        private const float PathEndpointTolerance = 32;

        internal static void Invalidate(Zone zone)
        {
            if (zone == null)
                return;

            foreach (var key in Portals.Keys)
                if (ReferenceEquals(key.From, zone) || ReferenceEquals(key.To, zone))
                    Portals.TryRemove(key, out _);

            foreach (var key in Legs.Keys)
                if (ReferenceEquals(key.Zone, zone))
                    Legs.TryRemove(key, out _);

            BotWallPassages.Invalidate(zone);
        }

        internal static Task<CrossingResult> FindCrossingInBackground(Zone source, Vector3 position, Vector3 goal, IPathfindingMgr pathing)
            => FindCrossingRequest(source, position, goal, pathing, CancellationToken.None);

        /// <remarks>
        /// A superseded request ends with "not found" rather than throwing: cancellations are routine (the plan
        /// that asked moved on), and an exception for each was thrown twice, over a thousand a second.
        /// </remarks>
        internal static async Task<CrossingResult> FindCrossingRequest(Zone source, Vector3 position, Vector3 goal, IPathfindingMgr pathing, CancellationToken cancellation)
        {
            await RouteWorkers.WaitAsync().ConfigureAwait(false);
            try
            {
                if (cancellation.IsCancellationRequested)
                    return default;
                return await Task.Run(() =>
                {
                    if (cancellation.IsCancellationRequested)
                        return default;
                    bool found = TryFindCrossing(source, position, goal, pathing, out Portal crossing);
                    return new CrossingResult(found, crossing);
                }).ConfigureAwait(false);
            }
            finally
            {
                RouteWorkers.Release();
            }
        }

        internal static bool TryFindCrossing(Zone source, Vector3 position, Vector3 goal, IPathfindingMgr pathing, out Portal crossing)
        {
            if (TryFindCrossingWithPassages(source, position, goal, pathing, null, out crossing))
                return true;
            return TryFindCrossingWithPassages(source, position, goal, pathing, BotWallPassages.For, out crossing);
        }

        internal static bool TryFindCrossingWithPassages(Zone source, Vector3 position, Vector3 goal, IPathfindingMgr pathing,
            Func<Zone, IPathfindingMgr, Portal[]> passageProvider, out Portal crossing)
        {
            crossing = default;
            Region region = source?.ZoneRegion;
            Zone destination = region?.GetZone((int)goal.X, (int)goal.Y);
            if (destination == null || !pathing.IsAvailable
                || !pathing.HasNavmesh(source) || !pathing.HasNavmesh(destination))
                return false;
            Dictionary<(Zone Zone, Vector3 Position), float> costs = new() { [(source, position)] = 0 };
            PriorityQueue<Visit, float> pending = new();
            Dictionary<Zone, List<Visit>> components = new();
            pending.Enqueue(new Visit(source, position, default, false, 0), 0);
            int expanded = 0;
            while (pending.TryDequeue(out Visit visit, out _) && expanded < 4096)
            {
                if (visit.Cost > costs[(visit.Zone, visit.Position)])
                    continue;
                // Keep separate disconnected entrances, but expand each connected mesh
                // component only once. Expanding every equivalent border sample causes
                // a quadratic number of long native searches for far-away objectives.
                bool covered = false;
                if (components.TryGetValue(visit.Zone, out List<Visit> representatives))
                    foreach (Visit representative in representatives)
                        if (LegCost(pathing, visit.Zone, representative.Position, visit.Position, representative.HasFirst && visit.HasFirst, out _)
                            && LegCost(pathing, visit.Zone, visit.Position, representative.Position, representative.HasFirst && visit.HasFirst, out _))
                        {
                            covered = true;
                            break;
                        }
                if (covered)
                    continue;
                if (representatives == null)
                    components[visit.Zone] = representatives = new List<Visit>();
                representatives.Add(visit);
                expanded++;
                if (visit.Zone == destination && LegCost(pathing, visit.Zone, visit.Position, goal, visit.HasFirst, out _))
                {
                    crossing = visit.First;
                    return visit.HasFirst;
                }
                if (passageProvider != null)
                    foreach (Portal passage in passageProvider(visit.Zone, pathing))
                    {
                        float cost = visit.Cost + Vector3.Distance(visit.Position, passage.Exit) + Vector3.Distance(passage.Exit, passage.Entry);
                        if (costs.TryGetValue((visit.Zone, passage.Entry), out float previous) && cost >= previous
                            || !LegCost(pathing, visit.Zone, visit.Position, passage.Exit, visit.HasFirst, out float approach))
                            continue;
                        cost = visit.Cost + approach + Vector3.Distance(passage.Exit, passage.Entry);
                        if (costs.TryGetValue((visit.Zone, passage.Entry), out previous) && cost >= previous)
                            continue;
                        costs[(visit.Zone, passage.Entry)] = cost;
                        pending.Enqueue(new Visit(visit.Zone, passage.Entry, visit.HasFirst ? visit.First : passage, true, cost),
                            cost + Vector2.Distance(new(passage.Entry.X, passage.Entry.Y), new(goal.X, goal.Y)));
                    }
                foreach (Zone neighbor in region.Zones)
                {
                    if (neighbor == visit.Zone || !pathing.HasNavmesh(neighbor))
                        continue;
                    Portal[] choices = GetPortals(visit.Zone, neighbor, pathing);
                    // Border points are stored in coordinate order, not route-cost order.
                    // Establish a verified upper bound before testing improving points.
                    int preferred = -1;
                    float preferredEstimate = float.PositiveInfinity;
                    for (int i = 0; i < choices.Length; i++)
                    {
                        Portal candidate = choices[i];
                        float estimate = visit.Cost + Vector3.Distance(visit.Position, candidate.Exit) + Vector3.Distance(candidate.Exit, candidate.Entry);
                        if (costs.TryGetValue((neighbor, candidate.Entry), out float previous) && estimate >= previous)
                            continue;
                        if (estimate < preferredEstimate) { preferred = i; preferredEstimate = estimate; }
                    }
                    float preferredPathCost = 0;
                    bool preferredReachable = preferred >= 0 && LegCost(pathing, visit.Zone, visit.Position, choices[preferred].Exit, visit.HasFirst, out preferredPathCost);
                    // An inexpensive entrance can be on a disconnected mesh island. It is
                    // not an upper bound for every other entrance into the same zone.
                    bool preferredFinishes = preferredReachable && neighbor == destination
                        && LegCost(pathing, neighbor, choices[preferred].Entry, goal, true, out _);
                    float upperBound = preferredFinishes
                        ? MathF.Max(preferredEstimate, visit.Cost + preferredPathCost + Vector3.Distance(choices[preferred].Exit, choices[preferred].Entry))
                        : float.PositiveInfinity;
                    for (int i = 0; i < choices.Length; i++)
                    {
                        Portal portal = choices[i];
                        float estimate = visit.Cost + Vector3.Distance(visit.Position, portal.Exit) + Vector3.Distance(portal.Exit, portal.Entry);
                        if (costs.TryGetValue((neighbor, portal.Entry), out float previous) && estimate >= previous)
                            continue;
                        // Allow snapped endpoints and rounding slack in this planar lower
                        // bound. Remaining candidates retain original order and tie rules.
                        float planar = Vector2.Distance(new Vector2(visit.Position.X, visit.Position.Y), new Vector2(portal.Exit.X, portal.Exit.Y));
                        float lowerBound = visit.Cost + MathF.Max(0, planar - 2 * PathEndpointTolerance) + Vector3.Distance(portal.Exit, portal.Entry);
                        if (lowerBound > upperBound)
                            continue;
                        float pathCost = preferredPathCost;
                        bool reachable = i == preferred ? preferredReachable : LegCost(pathing, visit.Zone, visit.Position, portal.Exit, visit.HasFirst, out pathCost);
                        if (!reachable)
                            continue;
                        float cost = visit.Cost + pathCost + Vector3.Distance(portal.Exit, portal.Entry);
                        if (costs.TryGetValue((neighbor, portal.Entry), out previous) && cost >= previous)
                            continue;
                        costs[(neighbor, portal.Entry)] = cost;
                        pending.Enqueue(new Visit(neighbor, portal.Entry, visit.HasFirst ? visit.First : portal, true, cost),
                            neighbor == destination ? cost
                                : cost + Vector2.Distance(new Vector2(portal.Entry.X, portal.Entry.Y), new Vector2(goal.X, goal.Y)));
                    }
                }
            }
            return false;
        }

        private static bool LegCost(IPathfindingMgr pathing, Zone zone, Vector3 start, Vector3 end, bool sharedPortal, out float cost)
        {
            // A bot can be beside a wall or outside the usable mesh even when the
            // nearest polygons share a component. Verify the actual first leg.
            if (!sharedPortal)
                return FullPathCost(pathing, zone, start, end, out cost);
            if (pathing.TryGetConnectivityComponent(zone, start, out ulong from, out bool fromComplete)
                && pathing.TryGetConnectivityComponent(zone, end, out ulong to, out bool toComplete))
            {
                cost = Vector3.Distance(start, end);
                if (from == to)
                    return true;
                // A complete ground-link partition proves disconnection. Meshes with
                // directed or off-mesh links retain the ordinary native search fallback.
                if (fromComplete && toComplete)
                    return false;
            }
            // Entry portals are shared by many parties. Arbitrary bot positions are not retained.
            long revision = pathing.GetNavigationRevision(zone);
            var key = (pathing, zone, start, end);
            if (Legs.TryGetValue(key, out VerifiedLeg cached) && cached.Revision == revision)
            {
                cost = cached.Cost;
                return cached.Reachable;
            }
            bool reachable = FullPathCost(pathing, zone, start, end, out cost);
            if (Legs.Count >= 131072)
                Legs.Clear();
            if (zone.ZoneRegion != null)
                Legs[key] = new VerifiedLeg(revision, reachable, cost);
            return reachable;
        }

        internal static bool FullPathCost(IPathfindingMgr pathing, Zone zone, Vector3 start, Vector3 end, out float cost)
        {
            cost = 0;
            WrappedPathfindingNode[] nodes = _nodes ??= new WrappedPathfindingNode[512];
            const int maximumLegs = 16;
            Span<Vector3> visited = stackalloc Vector3[maximumLegs];
            Vector3 current = start;
            for (int leg = 0; leg < maximumLegs; leg++)
            {
                PathfindingResult result = pathing.GetPathStraight(zone, current, end, pathing.DefaultFilters, nodes);
                if (result.Status is not (PathfindingStatus.PathFound or PathfindingStatus.PartialPathFound)
                    || result.NodeCount <= 0 || result.NodeCount > nodes.Length)
                    return false;
                Vector3 previous = current;
                for (int i = 0; i < result.NodeCount; i++)
                {
                    Vector3 point = nodes[i].Position;
                    if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z) || !zone.IsPointInZone(point))
                        return false;
                    cost += Vector3.Distance(previous, point);
                    previous = point;
                }
                // A native search has a finite node/corridor budget. Partial does not mean
                // unreachable: continue along its verified corridor, just as walking bots do.
                if (result.Status == PathfindingStatus.PathFound)
                    return Vector2.Distance(new Vector2(previous.X, previous.Y), new Vector2(end.X, end.Y)) <= PathEndpointTolerance;
                if (Vector3.DistanceSquared(current, previous) <= PathEndpointTolerance * PathEndpointTolerance)
                    return false;
                // A real barrier eventually stalls at its reachable edge. Also bound cycles
                // and total work; never replace an unverified remainder with a straight line.
                for (int i = 0; i < leg; i++)
                    if (Vector3.DistanceSquared(visited[i], previous) <= PathEndpointTolerance * PathEndpointTolerance)
                        return false;
                visited[leg] = current;
                current = previous;
            }
            return false;
        }

        private static Portal[] GetPortals(Zone from, Zone to, IPathfindingMgr pathing)
        {
            long fromRevision = pathing.GetNavigationRevision(from), toRevision = pathing.GetNavigationRevision(to);
            if (Portals.TryGetValue((from, to), out PortalSet cached) && cached.FromRevision == fromRevision && cached.ToRevision == toRevision)
                return cached.Points;
            List<Portal> points = new();
            bool vertical = from.XOffset + from.Width == to.XOffset || to.XOffset + to.Width == from.XOffset;
            bool horizontal = from.YOffset + from.Height == to.YOffset || to.YOffset + to.Height == from.YOffset;
            if (vertical)
                AddEdge(true, from.XOffset + from.Width == to.XOffset ? to.XOffset : from.XOffset,
                    Math.Max(from.YOffset, to.YOffset), Math.Min(from.YOffset + from.Height, to.YOffset + to.Height),
                    from.XOffset < to.XOffset ? 1 : -1);
            if (horizontal)
                AddEdge(false, from.YOffset + from.Height == to.YOffset ? to.YOffset : from.YOffset,
                    Math.Max(from.XOffset, to.XOffset), Math.Min(from.XOffset + from.Width, to.XOffset + to.Width),
                    from.YOffset < to.YOffset ? 1 : -1);
            Portal[] result = points.ToArray();
            if (from.ZoneRegion != null && to.ZoneRegion != null)
                Portals[(from, to)] = new PortalSet(fromRevision, toRevision, result);
            return result;

            void AddEdge(bool alongY, int edge, int low, int high, int direction)
            {
                for (int at = low + 32; at < high - 32; at += 256)
                {
                    Vector3 exitGuess = alongY ? new Vector3(edge - direction * 8, at, 0) : new Vector3(at, edge - direction * 8, 0);
                    Vector3 entryGuess = alongY ? new Vector3(edge + direction * 8, at, 0) : new Vector3(at, edge + direction * 8, 0);
                    Vector3? exit = pathing.GetClosestPoint(from, exitGuess, 32, 32, 65536, pathing.DefaultFilters);
                    Vector3? entry = pathing.GetClosestPoint(to, entryGuess, 32, 32, 65536, pathing.DefaultFilters);
                    if (!exit.HasValue || !entry.HasValue || !from.IsPointInZone(exit.Value) || !to.IsPointInZone(entry.Value)
                        || Vector3.DistanceSquared(exit.Value, entry.Value) > 80 * 80
                        || !BotMovementSafety.TryConstrainStep(from.ZoneRegion, pathing, exit.Value, entry.Value, true, out _))
                        continue;
                    points.Add(new Portal(exit.Value, entry.Value));
                }
            }
        }
    }
}
