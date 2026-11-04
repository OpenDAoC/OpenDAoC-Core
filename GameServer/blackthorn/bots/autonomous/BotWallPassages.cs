using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using OpenDAoC.Pathing;

namespace DOL.GS.Bots
{
    /// <summary>Ground-verified connections through real gaps lost to conservative whole-polygon wall masks.</summary>
    internal static class BotWallPassages
    {
        private sealed record Cached(long Revision, BotZoneNavigation.Portal[] Passages, BotMovementSafety.PortalPassage[] Profiles);
        private sealed class FilterSet
        {
            internal readonly EDtPolyFlags[] Value;
            internal FilterSet(IPathfindingMgr pathing)
            {
                Value = (EDtPolyFlags[]) pathing.BlockingDoorAvoidanceFilters.Clone();
                Value[1] &= ~EDtPolyFlags.BlockingZoneBoundary;
            }
        }
        private static readonly ConcurrentDictionary<(IPathfindingMgr Pathing, Zone Zone), Cached> Cache = new();
        private static readonly ConditionalWeakTable<IPathfindingMgr, FilterSet> Filters = new();

        internal static void Invalidate(Zone zone)
        {
            if (zone == null)
                return;

            foreach (var key in Cache.Keys)
                if (ReferenceEquals(key.Zone, zone))
                    Cache.TryRemove(key, out _);
        }

        internal static BotZoneNavigation.Portal[] For(Zone zone, IPathfindingMgr pathing)
        {
            long revision = pathing.GetNavigationRevision(zone);
            var key = (pathing, zone);
            if (Cache.TryGetValue(key, out Cached cached) && cached.Revision == revision)
                return cached.Passages;
            var result = BuildAll(zone, pathing, ClientZoneBoundaries.CachedSegments(zone), revision);
            if (zone.ZoneRegion != null)
                Cache[key] = result;
            return result.Passages;
        }

        internal static BotZoneNavigation.Portal[] Build(Zone zone, IPathfindingMgr pathing, ClientZoneBoundaries.Segment[] walls)
            => BuildAll(zone, pathing, walls, pathing.GetNavigationRevision(zone)).Passages;

        private static Cached BuildAll(Zone zone, IPathfindingMgr pathing, ClientZoneBoundaries.Segment[] walls, long revision)
        {
            if (!pathing.IsAvailable || !pathing.HasNavmesh(zone) || walls.Length == 0)
                return new Cached(revision, Array.Empty<BotZoneNavigation.Portal>(), Array.Empty<BotMovementSafety.PortalPassage>());
            List<BotZoneNavigation.Portal> result = new();
            List<BotMovementSafety.PortalPassage> profiles = new();
            Dictionary<Vector2, (Vector3? Point, ulong Component)> points = new();
            HashSet<(ulong From, ulong To)> linked = new();
            Vector2 offset = new(zone.XOffset, zone.YOffset);
            foreach (var wall in walls)
            {
                End(wall.Start, wall.End);
                End(wall.End, wall.Start);
                if (result.Count >= 128)
                    break;
            }
            return new Cached(revision, result.ToArray(), profiles.ToArray());

            void End(Vector2 vertex, Vector2 neighbor)
            {
                Vector2 delta = neighbor - vertex;
                if (delta.LengthSquared() == 0)
                    return;
                Vector2 along = Vector2.Normalize(delta), across = new(-along.Y, along.X);
                for (int clearance = 64; clearance <= 256; clearance *= 2)
                {
                    Candidates(vertex + across * clearance, along);
                    Candidates(vertex - across * clearance, along);
                    Candidates(vertex - along * clearance, across);
                }
            }
            void Candidates(Vector2 center, Vector2 direction)
            {
                for (int radius = 128; radius <= 2048 && result.Count < 128; radius *= 2)
                {
                    Vector2 a = center - direction * radius + offset, b = center + direction * radius + offset;
                    Vector3 guessA = new(a, 0), guessB = new(b, 0);
                    if (!zone.IsPointInZone(guessA) || !zone.IsPointInZone(guessB)
                        || !ClientZoneBoundaries.HasSegmentClearance(walls, offset, guessA, guessB, 40))
                        continue;
                    var from = Point(a);
                    var to = Point(b);
                    if (!from.Point.HasValue || !to.Point.HasValue || from.Component == to.Component)
                        continue;
                    Add(from, to);
                    Add(to, from);
                }
            }
            (Vector3? Point, ulong Component) Point(Vector2 guess)
            {
                if (points.TryGetValue(guess, out var existing))
                    return existing;
                Vector3? point = pathing.GetClosestPoint(zone, new Vector3(guess, 0), 32, 32, 65536, pathing.DefaultFilters);
                ulong component = 0;
                if (!point.HasValue || !zone.IsPointInZone(point.Value)
                    || !pathing.TryGetConnectivityComponent(zone, point.Value, out component, out _))
                    point = null;
                return points[guess] = (point, component);
            }
            void Add((Vector3? Point, ulong Component) from, (Vector3? Point, ulong Component) to)
            {
                if (linked.Contains((from.Component, to.Component))
                    || !TryCreate(zone.ZoneRegion, pathing, from.Point.Value, to.Point.Value, walls, out var profile))
                    return;
                linked.Add((from.Component, to.Component));
                result.Add(new BotZoneNavigation.Portal(from.Point.Value, to.Point.Value));
                profiles.Add(profile);
            }
        }

        internal static bool TryCreate(Region region, IPathfindingMgr pathing, Vector3 start, Vector3 end, out BotMovementSafety.PortalPassage passage)
        {
            Zone zone = region?.GetZone((int) start.X, (int) start.Y);
            if (zone != null && Cache.TryGetValue((pathing, zone), out Cached cached) && cached.Revision == pathing.GetNavigationRevision(zone))
                foreach (var profile in cached.Profiles)
                    if (profile.End == end && BotMovementSafety.TryConstrainPortalStep(region, pathing, profile, start, start, out _))
                    {
                        passage = profile;
                        return true;
                    }
            return TryCreate(region, pathing, start, end, zone == null ? Array.Empty<ClientZoneBoundaries.Segment>() : ClientZoneBoundaries.CachedSegments(zone), out passage);
        }

        internal static bool TryCreate(Region region, IPathfindingMgr pathing, Vector3 start, Vector3 end,
            ClientZoneBoundaries.Segment[] walls, out BotMovementSafety.PortalPassage passage)
        {
            passage = default;
            Zone zone = region?.GetZone((int) start.X, (int) start.Y);
            if (zone == null || !float.IsFinite(start.Z) || !float.IsFinite(end.Z) || !zone.IsPointInZone(end)
                || !pathing.IsAvailable || !pathing.HasNavmesh(zone) || Vector3.DistanceSquared(start, end) < 1 || Vector3.DistanceSquared(start, end) > 4096 * 4096
                || !ClientZoneBoundaries.HasSegmentClearance(walls, new(zone.XOffset, zone.YOffset), start, end, 40))
                return false;
            // A neighboring client's wall can end or protrude across this zone edge.
            foreach (Zone other in region.Zones)
                if (other != zone && !ClientZoneBoundaries.HasSegmentClearance(ClientZoneBoundaries.CachedSegments(other),
                    new(other.XOffset, other.YOffset), start, end, 40))
                    return false;
            long revision = pathing.GetNavigationRevision(zone);
            EDtPolyFlags[] filters = Filters.GetValue(pathing, static provider => new FilterSet(provider)).Value;
            if (!(pathing.HasLineOfSight(zone, start, end, filters) || pathing.HasLineOfSight(zone, end, start, filters)))
                return false;
            Vector3? arrival = pathing.GetMoveAlongSurface(zone, start, end, filters);
            if (!arrival.HasValue || Vector3.DistanceSquared(arrival.Value, end) > 4)
                return false;
            int samples = Math.Max(1, (int) Math.Ceiling(Vector2.Distance(new(start.X, start.Y), new(end.X, end.Y)) / 16));
            Vector3[] groundPath = new Vector3[samples + 1];
            float[] distances = new float[samples + 1];
            Vector3 previous = start;
            for (int i = 0; i <= samples; i++)
            {
                Vector3 at = Vector3.Lerp(start, end, (float) i / samples);
                at.Z = previous.Z;
                Vector3? ground = pathing.GetClosestPoint(zone, at, 2, 2, 64, filters);
                if (!ground.HasValue || !zone.IsPointInZone(ground.Value) || !float.IsFinite(ground.Value.Z)
                    || Vector2.DistanceSquared(new(at.X, at.Y), new(ground.Value.X, ground.Value.Y)) > 4
                    || Math.Abs(ground.Value.Z - previous.Z) > 64)
                    return false;
                if (i == 0)
                {
                    if (Math.Abs(ground.Value.Z - start.Z) > 32)
                        return false;
                    groundPath[0] = start;
                    continue;
                }
                Vector3 point = ground.Value;
                if (i == samples)
                {
                    if (Vector3.DistanceSquared(point, end) > 4)
                        return false;
                    point = end;
                }
                Vector3? step = pathing.GetMoveAlongSurface(zone, previous, point, filters);
                if (!step.HasValue || Vector3.DistanceSquared(step.Value, point) > 4
                    || !(pathing.HasLineOfSight(zone, previous, point, filters) || pathing.HasLineOfSight(zone, point, previous, filters)))
                    return false;
                groundPath[i] = point;
                distances[i] = distances[i - 1] + Vector3.Distance(previous, point);
                previous = point;
            }
            if (pathing.GetNavigationRevision(zone) != revision)
                return false;
            passage = new BotMovementSafety.PortalPassage(zone, zone, start, end, revision, revision, groundPath, distances);
            return true;
        }
    }
}
