using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS.Bots
{
    /// <summary>Checks the continuous movement a fake client is about to publish.</summary>
    internal static class BotMovementSafety
    {
        private const float SurfaceTolerance = 2;
        private const float SeamSnapRange = 32;
        internal readonly record struct PortalPassage(Zone From, Zone To, Vector3 Start, Vector3 End, long FromRevision, long ToRevision,
            Vector3[] Ground = null, float[] Distances = null);

        internal static bool TryCreatePortalPassage(Region region, IPathfindingMgr pathing, Vector3 start, Vector3 end, out PortalPassage passage)
        {
            passage = default;
            if (region == null || !Finite(start) || !Finite(end) || Vector3.DistanceSquared(start, end) > 128 * 128)
                return false;
            Zone from = region.GetZone((int)start.X, (int)start.Y), to = region.GetZone((int)end.X, (int)end.Y);
            if (from == null || to == null || from == to
                || !TryConstrainStep(region, pathing, start, end, true, out _))
                return false;
            passage = new PortalPassage(from, to, start, end, pathing.GetNavigationRevision(from), pathing.GetNavigationRevision(to));
            return true;
        }

        internal static bool TryConstrainPortalStep(Region region, IPathfindingMgr pathing, PortalPassage passage,
            Vector3 start, Vector3 requested, out Vector3 accepted)
        {
            accepted = start;
            if (region != passage.From?.ZoneRegion || !Finite(start) || !Finite(requested)
                || !pathing.IsAvailable || !pathing.HasNavmesh(passage.From) || !pathing.HasNavmesh(passage.To)
                || pathing.GetNavigationRevision(passage.From) != passage.FromRevision
                || pathing.GetNavigationRevision(passage.To) != passage.ToRevision
                || !OnPassage(passage, start, out float before) || !OnPassage(passage, requested, out float after)
                || after + 0.001f < before || !SegmentInRegion(region, start, requested)
                || ClientZoneBoundaries.BlocksSegment(passage.From, start, requested)
                || (passage.From != passage.To && ClientZoneBoundaries.BlocksSegment(passage.To, start, requested)))
                return false;
            // The complete short connection was checked against both meshes and authored walls.
            // Its eroded gap must remain traversable even when a single tick stays in one zone.
            accepted = requested;
            return true;
        }

        private static bool OnPassage(PortalPassage passage, Vector3 point, out float fraction)
        {
            if (passage.Ground is { Length: > 1 } ground && passage.Distances?.Length == ground.Length)
            {
                float best = float.MaxValue, distance = 0;
                for (int i = 1; i < ground.Length; i++)
                {
                    Vector3 segment = ground[i] - ground[i - 1];
                    float along = segment.LengthSquared() > 0 ? Math.Clamp(Vector3.Dot(point - ground[i - 1], segment) / segment.LengthSquared(), 0, 1) : 0;
                    float squared = Vector3.DistanceSquared(point, ground[i - 1] + along * segment);
                    if (squared < best)
                    {
                        best = squared;
                        distance = passage.Distances[i - 1] + along * (passage.Distances[i] - passage.Distances[i - 1]);
                    }
                }
                float total = passage.Distances[^1];
                fraction = total > 0 ? distance / total : -1;
                return total > 0 && best <= 8 * 8;
            }
            Vector3 delta = passage.End - passage.Start;
            fraction = delta.LengthSquared() > 0 ? Vector3.Dot(point - passage.Start, delta) / delta.LengthSquared() : -1;
            return fraction >= -0.01f && fraction <= 1.01f
                && Vector3.DistanceSquared(point, passage.Start + Math.Clamp(fraction, 0, 1) * delta) <= 4 * 4;
        }

        internal static void AppendPassagePath(List<Vector3> path, PortalPassage passage, Vector3 position)
        {
            if (passage.Ground is not { Length: > 1 } ground || passage.Distances?.Length != ground.Length
                || !OnPassage(passage, position, out float fraction))
            {
                path.Add(passage.End);
                return;
            }
            float reached = fraction * passage.Distances[^1];
            for (int i = 1; i < ground.Length; i++)
                if (passage.Distances[i] > reached + 0.01f)
                    path.Add(ground[i]);
            if (path.Count == 0)
                path.Add(passage.End);
        }

        internal static bool TryConstrainStep(Region region, IPathfindingMgr pathing, Vector3 start, Vector3 requested,
            bool requireNavmesh, out Vector3 accepted)
        {
            accepted = start;
            if (region == null || !Finite(start) || !Finite(requested))
                return false;
            Zone from = region.GetZone((int) start.X, (int) start.Y);
            Zone to = region.GetZone((int) requested.X, (int) requested.Y);
            if (from == null || to == null || !SegmentInRegion(region, start, requested))
                return false;

            bool hasFrom = pathing.IsAvailable && pathing.HasNavmesh(from);
            bool hasTo = pathing.IsAvailable && pathing.HasNavmesh(to);
            if (!hasFrom || !hasTo)
            {
                if (requireNavmesh)
                    return false;
                accepted = requested;
                return true;
            }

            if (from == to)
                return TrySurfaceStep(region, pathing, from, start, requested, out accepted);

            if (ClientZoneBoundaries.BlocksSegment(from, start, requested) || ClientZoneBoundaries.BlocksSegment(to, start, requested))
                return false;

            // Meshes end just inside their rectangular zone. Only bridge an actual shared edge,
            // with mesh points on both sides and a traversable approach/departure. Never bridge a void.
            if (!Intersect(from, start, requested, out _, out float exit)
                || !Intersect(to, start, requested, out float enter, out _)
                || Math.Abs(exit - enter) * Vector3.Distance(start, requested) > 0.5f)
                return false;
            Vector3 direction = Vector3.Normalize(requested - start);
            Vector3 crossing = Vector3.Lerp(start, requested, exit);
            Vector3? exitPoint = pathing.GetClosestPoint(from, crossing - direction * 8, SeamSnapRange, SeamSnapRange, 128, pathing.BlockingDoorAvoidanceFilters);
            Vector3? entryPoint = pathing.GetClosestPoint(to, crossing + direction * 8, SeamSnapRange, SeamSnapRange, 128, pathing.BlockingDoorAvoidanceFilters);
            if (!exitPoint.HasValue || !entryPoint.HasValue || !from.IsPointInZone(exitPoint.Value) || !to.IsPointInZone(entryPoint.Value)
                || Vector2.Distance(new(exitPoint.Value.X, exitPoint.Value.Y), new(crossing.X, crossing.Y)) > SeamSnapRange + 8
                || Vector2.Distance(new(entryPoint.Value.X, entryPoint.Value.Y), new(crossing.X, crossing.Y)) > SeamSnapRange + 8
                || Math.Abs(exitPoint.Value.Z - entryPoint.Value.Z) > 64)
                return false;

            if (!TrySurfaceStep(region, pathing, from, start, exitPoint.Value, out accepted))
                return false;
            Vector3? arrival = pathing.GetMoveAlongSurface(to, entryPoint.Value, requested, pathing.BlockingDoorAvoidanceFilters);
            if (!arrival.HasValue || !Finite(arrival.Value) || !to.IsPointInZone(arrival.Value)
                || !ClearSurfaceSegment(pathing, to, entryPoint.Value, arrival.Value)
                || Vector2.Distance(new(arrival.Value.X, arrival.Value.Y), new(requested.X, requested.Y)) > 16
                || Math.Abs(arrival.Value.Z - requested.Z) > 64)
                return false;
            accepted = arrival.Value;
            return true;
        }

        private static bool TrySurfaceStep(Region region, IPathfindingMgr pathing, Zone zone, Vector3 start,
            Vector3 requested, out Vector3 accepted)
        {
            accepted = start;
            Vector3? surface = pathing.GetMoveAlongSurface(zone, start, requested, pathing.BlockingDoorAvoidanceFilters);
            if (!surface.HasValue || !Finite(surface.Value) || region.GetZone((int) surface.Value.X, (int) surface.Value.Y) != zone
                || !ClearSurfaceSegment(pathing, zone, start, surface.Value))
                return false;
            // A surface query may slide around an obstacle. Only publish a point reached by the
            // actual straight step; never snap to an unrelated floor or through a corner.
            if (Math.Abs(surface.Value.Z - requested.Z) > 64)
                return false;
            Vector2 origin = new(start.X, start.Y), delta = new Vector2(requested.X, requested.Y) - origin;
            Vector2 reached = new(surface.Value.X, surface.Value.Y);
            float fraction = delta.LengthSquared() > 0 ? Vector2.Dot(reached - origin, delta) / delta.LengthSquared() : 0;
            // moveAlongSurface can return a distant wall on failure. A rejected tick
            // may publish a clipped point only on the requested segment and within its
            // movement budget; otherwise keep the original position.
            if (fraction < 0 || fraction > 1.0001f
                || Vector2.DistanceSquared(reached, origin + Math.Clamp(fraction, 0, 1) * delta) > SurfaceTolerance * SurfaceTolerance
                || Vector2.Distance(origin, reached) > delta.Length() + SurfaceTolerance)
                return false;
            accepted = surface.Value;
            return Vector2.DistanceSquared(new(accepted.X, accepted.Y), new(requested.X, requested.Y)) <= SurfaceTolerance * SurfaceTolerance;
        }

        private static bool ClearSurfaceSegment(IPathfindingMgr pathing, Zone zone, Vector3 start, Vector3 end)
        {
            // At a shared polygon vertex Detour may select a start polygon on the wrong
            // side of the outgoing segment and report an immediate hit. Mesh raycasts
            // are planar and exclude off-mesh links: a complete reverse ray proves the
            // same straight segment without dropping collision or surface validation.
            return pathing.HasLineOfSight(zone, start, end, pathing.BlockingDoorAvoidanceFilters)
                || pathing.HasLineOfSight(zone, end, start, pathing.BlockingDoorAvoidanceFilters);
        }

        /// <summary>Endpoints alone cannot detect a short gap between two otherwise valid zones.</summary>
        internal static bool SegmentInRegion(Region region, Vector3 start, Vector3 end)
        {
            if (region == null || !Finite(start) || !Finite(end))
                return false;
            Zone zone = region.GetZone((int) start.X, (int) start.Y);
            if (zone == null || region.GetZone((int) end.X, (int) end.Y) == null)
                return false;
            if (zone.IsPointInZone(end))
                return true;
            float covered = 0;
            // Union the exact intervals covered by zone rectangles. Usually this is two zones;
            // no sampling interval can accidentally step over a narrow hole.
            for (int pass = 0; pass < region.Zones.Count; pass++)
            {
                float further = covered;
                foreach (Zone candidate in region.Zones)
                    if (Intersect(candidate, start, end, out float enter, out float exit) && enter <= covered + 0.0000001f && exit > further)
                        further = exit;
                if (further >= 1)
                    return true;
                if (further <= covered)
                    return false;
                covered = further;
            }
            return false;
        }

        private static bool Intersect(Zone zone, Vector3 start, Vector3 end, out float enter, out float exit)
        {
            enter = 0;
            exit = 1;
            return Clip(start.X, end.X - start.X, zone.XOffset, zone.XOffset + zone.Width, ref enter, ref exit)
                && Clip(start.Y, end.Y - start.Y, zone.YOffset, zone.YOffset + zone.Height, ref enter, ref exit);
        }

        private static bool Clip(float start, float delta, float min, float max, ref float enter, ref float exit)
        {
            if (delta == 0)
                return start >= min && start < max;
            float first = (min - start) / delta;
            float last = (max - start) / delta;
            if (first > last)
                (first, last) = (last, first);
            enter = Math.Max(enter, first);
            exit = Math.Min(exit, last);
            return enter <= exit;
        }

        internal static void RemoveReachedCorners(List<Vector3> path, Vector3 position)
        {
            while (path.Count > 0 && Vector3.DistanceSquared(position, path[0]) <= 4 * 4)
                path.RemoveAt(0);
        }

        private static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }
}
