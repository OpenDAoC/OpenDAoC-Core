using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using OpenDAoC.Pathing;

namespace DOL.GS.Bots
{
    /// <summary>Walks a stranded bot out of a polygon conservatively masked around a client wall.</summary>
    internal static class BotBoundaryRecovery
    {
        private sealed class RecoveryFilters
        {
            internal readonly EDtPolyFlags[] Value;
            internal RecoveryFilters(IPathfindingMgr pathing)
            {
                Value = (EDtPolyFlags[]) pathing.DefaultFilters.Clone();
                Value[1] &= ~EDtPolyFlags.BlockingZoneBoundary;
            }
        }
        private static readonly ConditionalWeakTable<IPathfindingMgr, RecoveryFilters> Filters = new();

        internal static bool TryFindPassage(Region region, IPathfindingMgr pathing, Vector3 start,
            out bool needsRecovery, out BotMovementSafety.PortalPassage passage)
        {
            needsRecovery = false;
            passage = default;
            Zone zone = region?.GetZone((int) start.X, (int) start.Y);
            if (zone == null || !pathing.IsAvailable || !pathing.HasNavmesh(zone)
                || pathing.GetClosestPoint(zone, start, 2, 2, 64, pathing.DefaultFilters).HasValue)
                return false;
            EDtPolyFlags[] filters = Filters.GetValue(pathing, static provider => new RecoveryFilters(provider)).Value;
            // Only relax the coarse wall mask when the original walkable surface exists here.
            // Missing terrain, disabled polygons, keep walls, and unrelated floors remain excluded.
            Vector3? source = pathing.GetClosestPoint(zone, start, 2, 2, 64, filters);
            if (!source.HasValue || Vector2.DistanceSquared(new(start.X, start.Y), new(source.Value.X, source.Value.Y)) > 4
                || Math.Abs(source.Value.Z - start.Z) > 64)
                return false;
            needsRecovery = true;
            Vector3? nearest = pathing.GetClosestPoint(zone, start, 1024, 1024, 512, pathing.DefaultFilters);
            if (TryCandidate(nearest, out passage))
                return true;
            // The nearest polygon may be across the actual wall. Search for a clear exit on
            // this side instead; never use the relaxed mask as permission to cross the wall.
            for (int radius = 128; radius <= 1024; radius *= 2)
                for (int direction = 0; direction < 8; direction++)
                {
                    float angle = direction * (MathF.PI / 4);
                    Vector3 guess = start + new Vector3(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius, 0);
                    Vector3? candidate = pathing.GetClosestPoint(zone, guess, 64, 64, 512, pathing.DefaultFilters);
                    if (TryCandidate(candidate, out passage))
                        return true;
                }
            return false;

            bool TryCandidate(Vector3? candidate, out BotMovementSafety.PortalPassage result)
            {
                result = default;
                if (!candidate.HasValue || !float.IsFinite(candidate.Value.X) || !float.IsFinite(candidate.Value.Y) || !float.IsFinite(candidate.Value.Z)
                    || !zone.IsPointInZone(candidate.Value) || Vector3.DistanceSquared(start, candidate.Value) > 1024 * 1024
                    || ClientZoneBoundaries.BlocksSegment(zone, start, candidate.Value)
                    || !(pathing.HasLineOfSight(zone, start, candidate.Value, filters) || pathing.HasLineOfSight(zone, candidate.Value, start, filters)))
                    return false;
                Vector3? surface = pathing.GetMoveAlongSurface(zone, start, candidate.Value, filters);
                if (!surface.HasValue || Vector3.DistanceSquared(surface.Value, candidate.Value) > 2 * 2)
                    return false;
                Span<WrappedPathfindingNode> nodes = stackalloc WrappedPathfindingNode[512];
                PathfindingResult path = pathing.GetPathStraight(zone, start, candidate.Value, filters, nodes);
                if (path.Status != PathfindingStatus.PathFound || path.NodeCount < 2 || path.NodeCount > nodes.Length
                    || Vector3.DistanceSquared(nodes[path.NodeCount - 1].Position, candidate.Value) > 4)
                    return false;
                Vector3 delta = candidate.Value - start;
                float lengthSquared = delta.LengthSquared();
                if (lengthSquared < 1)
                    return false;
                for (int i = 0; i < path.NodeCount; i++)
                {
                    float fraction = Math.Clamp(Vector3.Dot(nodes[i].Position - start, delta) / lengthSquared, 0, 1);
                    if (Vector3.DistanceSquared(nodes[i].Position, start + fraction * delta) > 4)
                        return false;
                }
                long revision = pathing.GetNavigationRevision(zone);
                result = new BotMovementSafety.PortalPassage(zone, zone, start, candidate.Value, revision, revision);
                return true;
            }
        }
    }
}
