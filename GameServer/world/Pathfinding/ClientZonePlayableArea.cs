using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using OpenDAoC.Pathing;

namespace DOL.GS
{
    internal static partial class ClientZoneBoundaries
    {
        internal sealed record PlayableArea(Vector2[] Outer, Vector2[][] Holes);
        private static readonly ConcurrentDictionary<(string Family, ushort Skin, int Width, int Height), PlayableArea> PlayableOutlines = new();
        private sealed class InitialRepairFilters
        {
            internal readonly EDtPolyFlags[] Value;
            internal InitialRepairFilters(IPathfindingMgr pathing)
            {
                Value = (EDtPolyFlags[]) pathing.DefaultFilters.Clone();
                Value[1] &= ~EDtPolyFlags.BlockingZoneBoundary;
            }
        }
        private static readonly ConditionalWeakTable<IPathfindingMgr, InitialRepairFilters> InitialFilters = new();

        internal static bool TryClassifyPlayablePosition(Zone zone, Vector3 position, out bool inside)
        {
            PlayableArea area = Area(zone);
            inside = area.Outer.Length == 0 || ContainsPlayableArea(area, new(position.X - zone.XOffset, position.Y - zone.YOffset));
            return area.Outer.Length != 0;
        }

        private static PlayableArea Area(Zone zone)
        {
            if (zone == null)
                return new(Array.Empty<Vector2>(), Array.Empty<Vector2[]>());
            var asset = AssetKey(zone);
            if (!LocalSegments.TryGetValue(asset, out Segment[] segments))
                return new(Array.Empty<Vector2>(), Array.Empty<Vector2[]>());
            return PlayableOutlines.GetOrAdd((asset.Family, asset.Skin, zone.Width, zone.Height),
                _ => BuildPlayableArea(segments, zone.Width, zone.Height));
        }

        // The dominant connected face can have closed wall loops as holes. No movement
        // route can leave those enclosures, so initial spawns must use the exterior face.
        internal static PlayableArea BuildPlayableArea(ReadOnlySpan<Segment> walls, int width, int height)
        {
            PlayableArea unknown = new(Array.Empty<Vector2>(), Array.Empty<Vector2[]>());
            if (walls.Length == 0 || width <= 0 || height <= 0)
                return unknown;
            Dictionary<Vector2, List<Vector2>> graph = new();
            for (int i = 0; i < walls.Length; i++)
            {
                Segment wall = walls[i];
                if (!Valid(wall.Start) || !Valid(wall.End)) return unknown;
                for (int j = 0; j < i; j++)
                {
                    Segment other = walls[j];
                    if (wall.Start != other.Start && wall.Start != other.End && wall.End != other.Start && wall.End != other.End
                        && Intersects(wall.Start, wall.End, other.Start, other.End)) return unknown;
                }
                Add(wall.Start, wall.End); Add(wall.End, wall.Start);
            }
            if (graph.Count > 1024) return unknown;
            HashSet<Vector2> visited = new(), holePoints = new();
            List<Vector2[]> holes = new();
            foreach (Vector2 start in graph.Keys)
            {
                if (visited.Contains(start)) continue;
                List<Vector2> component = new(); Stack<Vector2> pending = new(); pending.Push(start);
                bool closed = true;
                while (pending.TryPop(out Vector2 point))
                {
                    if (!visited.Add(point)) continue;
                    component.Add(point);
                    if (graph[point].Count != 2 || point.X == 0 || point.Y == 0 || point.X == width || point.Y == height) closed = false;
                    foreach (Vector2 next in graph[point]) pending.Push(next);
                }
                if (!closed) continue;
                List<Vector2> loop = new(); Vector2 current = start, previous = new(float.NaN, float.NaN);
                do
                {
                    if (loop.Count >= component.Count) return unknown;
                    loop.Add(current); holePoints.Add(current);
                    var neighbors = graph[current]; Vector2 next = neighbors[0] == previous ? neighbors[1] : neighbors[0];
                    previous = current; current = next;
                } while (current != start);
                holes.Add(loop.ToArray());
            }
            List<Segment> outerWalls = new();
            foreach (Segment wall in walls) if (!holePoints.Contains(wall.Start)) outerWalls.Add(wall);
            Vector2[] outer = outerWalls.Count == 0
                ? new Vector2[] { new(0, 0), new(width, 0), new(width, height), new(0, height) }
                : BuildPlayableOutline(outerWalls.ToArray(), width, height);
            if (outer.Length == 0) return unknown;
            double faceArea = PolygonArea(outer);
            for (int i = 0; i < holes.Count; i++)
            {
                // Nested or overlapping enclosures need a richer face model.
                for (int j = 0; j < i; j++)
                    if (ContainsPlayableOutline(holes[i], holes[j][0]) || ContainsPlayableOutline(holes[j], holes[i][0])) return unknown;
                if (ContainsPlayableOutline(outer, holes[i][0])) faceArea -= PolygonArea(holes[i]);
            }
            return faceArea > (double) width * height / 2 ? new(outer, holes.ToArray()) : unknown;

            bool Valid(Vector2 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && p.X >= 0 && p.Y >= 0 && p.X <= width && p.Y <= height;
            void Add(Vector2 a, Vector2 b)
            {
                if (!graph.TryGetValue(a, out var next)) graph[a] = next = new();
                if (!next.Contains(b)) next.Add(b);
            }
        }

        private static double SignedPolygonArea(ReadOnlySpan<Vector2> polygon)
        {
            double twiceArea = 0;
            for (int i = 0; i < polygon.Length; i++)
            {
                Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Length];
                twiceArea += (double) a.X * b.Y - (double) b.X * a.Y;
            }
            return twiceArea / 2;
        }

        private static double PolygonArea(ReadOnlySpan<Vector2> polygon) => Math.Abs(SignedPolygonArea(polygon));

        internal static bool ContainsPlayableArea(PlayableArea area, Vector2 point)
        {
            if (!ContainsPlayableOutline(area.Outer, point)) return false;
            foreach (Vector2[] hole in area.Holes) if (ContainsPlayableOutline(hole, point)) return false;
            return true;
        }

        /// <summary>Classifies only unambiguous outer wall chains with a dominant interior face.</summary>
        internal static Vector2[] BuildPlayableOutline(ReadOnlySpan<Segment> walls, int width, int height)
        {
            if (walls.Length == 0 || width <= 0 || height <= 0)
                return Array.Empty<Vector2>();
            Dictionary<Vector2, HashSet<Vector2>> graph = new();
            for (int i = 0; i < walls.Length; i++)
            {
                Segment wall = walls[i];
                if (!InRectangle(wall.Start) || !InRectangle(wall.End))
                    return Array.Empty<Vector2>();
                Add(wall.Start, wall.End);
                for (int j = 0; j < i; j++)
                {
                    Segment other = walls[j];
                    if (wall.Start != other.Start && wall.Start != other.End && wall.End != other.Start && wall.End != other.End
                        && Intersects(wall.Start, wall.End, other.Start, other.End))
                        return Array.Empty<Vector2>();
                }
            }
            if (graph.Count > 1024)
                return Array.Empty<Vector2>();
            // Closed loops and internal open chains need a richer model.
            // Do not infer a playable side or relocate saved characters for those assets.
            HashSet<Vector2> checkedPoints = new();
            foreach (var pair in graph)
            {
                if (pair.Value.Count == 1 && !OnPerimeter(pair.Key))
                    return Array.Empty<Vector2>();
                if (checkedPoints.Contains(pair.Key))
                    continue;
                int perimeterContacts = 0;
                Stack<Vector2> pending = new();
                pending.Push(pair.Key);
                while (pending.TryPop(out Vector2 point))
                {
                    if (!checkedPoints.Add(point))
                        continue;
                    if (OnPerimeter(point))
                        perimeterContacts++;
                    foreach (Vector2 next in graph[point])
                        pending.Push(next);
                }
                if (perimeterContacts < 2)
                    return Array.Empty<Vector2>();
            }
            SortedDictionary<float, Vector2> perimeter = new();
            perimeter[0] = Vector2.Zero;
            perimeter[width] = new(width, 0);
            perimeter[width + height] = new(width, height);
            perimeter[2 * width + height] = new(0, height);
            foreach (Vector2 point in graph.Keys)
                if (OnPerimeter(point))
                    perimeter[PerimeterOrder(point)] = point;
            List<Vector2> edgePoints = new(perimeter.Values);
            for (int i = 0; i < edgePoints.Count; i++)
                Add(edgePoints[i], edgePoints[(i + 1) % edgePoints.Count]);
            Dictionary<Vector2, List<Vector2>> ordered = new();
            int edgeCount = 0;
            foreach (var pair in graph)
            {
                Vector2 point = pair.Key;
                List<Vector2> neighbors = new(pair.Value);
                neighbors.Sort((a, b) => MathF.Atan2(a.Y - point.Y, a.X - point.X).CompareTo(MathF.Atan2(b.Y - point.Y, b.X - point.X)));
                ordered[point] = neighbors;
                edgeCount += neighbors.Count;
            }
            HashSet<(Vector2 From, Vector2 To)> used = new();
            List<Vector2> largest = null;
            double largestArea = (double) width * height / 2;
            foreach (var pair in ordered)
                foreach (Vector2 neighbor in pair.Value)
                {
                    if (used.Contains((pair.Key, neighbor)))
                        continue;
                    Vector2 from = pair.Key, to = neighbor;
                    List<Vector2> polygon = new();
                    int steps = 0;
                    do
                    {
                        if (++steps > edgeCount || !used.Add((from, to)))
                            return Array.Empty<Vector2>();
                        polygon.Add(from);
                        List<Vector2> choices = ordered[to];
                        Vector2 next = choices[(choices.IndexOf(from) + choices.Count - 1) % choices.Count];
                        from = to;
                        to = next;
                    } while (from != pair.Key || to != neighbor);
                    double twiceArea = 0;
                    for (int i = 0; i < polygon.Count; i++)
                    {
                        Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
                        twiceArea += (double) a.X * b.Y - (double) b.X * a.Y;
                    }
                    if (twiceArea / 2 > largestArea)
                    {
                        largestArea = twiceArea / 2;
                        largest = polygon;
                    }
                }
            return largest?.ToArray() ?? Array.Empty<Vector2>();

            bool InRectangle(Vector2 point) => float.IsFinite(point.X) && float.IsFinite(point.Y)
                && point.X >= 0 && point.X <= width && point.Y >= 0 && point.Y <= height;
            bool OnPerimeter(Vector2 point) => point.X == 0 || point.X == width || point.Y == 0 || point.Y == height;
            float PerimeterOrder(Vector2 point) => point.Y == 0 ? point.X : point.X == width ? width + point.Y
                : point.Y == height ? width + height + width - point.X : 2 * width + height + height - point.Y;
            void Add(Vector2 a, Vector2 b)
            {
                if (a == b)
                    return;
                if (!graph.TryGetValue(a, out var first)) graph[a] = first = new();
                if (!graph.TryGetValue(b, out var second)) graph[b] = second = new();
                first.Add(b);
                second.Add(a);
            }
        }

        internal static bool ContainsPlayableOutline(ReadOnlySpan<Vector2> polygon, Vector2 point)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                Vector2 a = polygon[j], b = polygon[i];
                if (DistanceSquared(point, a, b) <= 0.25f * 0.25f)
                    return true;
                if ((a.Y > point.Y) != (b.Y > point.Y)
                    && point.X < (double) (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>For invalid initial/saved positions only; never a movement or no-route fallback.</summary>
        internal static bool TryRepairInitialPosition(Zone zone, IPathfindingMgr pathing, Vector3 position, out Vector3 corrected)
            => TryRepairPositionWithinArea(zone, pathing, position, Area(zone), out corrected);

        /// <summary>Repair a legacy spawn in a coarse wall mask or at an invalid height, before world entry only.</summary>
        internal static bool TryRepairInitialMeshPosition(Zone zone, IPathfindingMgr pathing, Vector3 position, out Vector3 corrected)
        {
            corrected = position;
            if (zone == null || !pathing.IsAvailable || !pathing.HasNavmesh(zone))
                return false;
            Vector3? existing = pathing.GetClosestPoint(zone, position, 2, 2, 64, pathing.DefaultFilters);
            if (existing.HasValue && Vector2.DistanceSquared(new(position.X, position.Y), new(existing.Value.X, existing.Value.Y)) <= 4
                && Math.Abs(existing.Value.Z - position.Z) <= 64)
                return false;
            PlayableArea area = Area(zone);
            if (area.Outer.Length == 0 || !ContainsPlayableArea(area, new(position.X - zone.XOffset, position.Y - zone.YOffset)))
                return false;
            if (existing.HasValue && Math.Abs(existing.Value.Z - position.Z) <= 4096
                && Vector2.DistanceSquared(new(position.X, position.Y), new(existing.Value.X, existing.Value.Y)) <= 4
                && ContainsPlayableArea(area, new(existing.Value.X - zone.XOffset, existing.Value.Y - zone.YOffset))
                && ConnectedInitialTerrain(zone, pathing, position, existing.Value))
            {
                corrected = existing.Value;
                return true;
            }
            Vector3? floor = pathing.GetClosestPoint(zone, position, 1024, 1024, 4096, pathing.DefaultFilters);
            if (!floor.HasValue || !float.IsFinite(floor.Value.X) || !float.IsFinite(floor.Value.Y) || !float.IsFinite(floor.Value.Z)
                || !zone.IsPointInZone(floor.Value) || Math.Abs(floor.Value.Z - position.Z) > 4096
                || Vector2.DistanceSquared(new(position.X, position.Y), new(floor.Value.X, floor.Value.Y)) > 1024 * 1024
                || !ContainsPlayableArea(area, new(floor.Value.X - zone.XOffset, floor.Value.Y - zone.YOffset))
                || !ConnectedInitialTerrain(zone, pathing, position, floor.Value))
                return false;
            corrected = floor.Value;
            return true;
        }

        internal static bool TryRepairPositionWithinOutline(Zone zone, IPathfindingMgr pathing, Vector3 position,
            ReadOnlySpan<Vector2> outline, out Vector3 corrected)
            => TryRepairPositionWithinArea(zone, pathing, position, new(outline.ToArray(), Array.Empty<Vector2[]>()), out corrected);

        internal static bool TryRepairPositionWithinArea(Zone zone, IPathfindingMgr pathing, Vector3 position,
            PlayableArea area, out Vector3 corrected)
        {
            corrected = position;
            if (zone == null)
                return false;
            Vector2 local = new(position.X - zone.XOffset, position.Y - zone.YOffset);
            if (area.Outer.Length == 0 || ContainsPlayableArea(area, local) || !pathing.IsAvailable || !pathing.HasNavmesh(zone))
                return false;
            float best = 8192 * 8192;
            bool found = false;
            Vector2[][] contours = new Vector2[area.Holes.Length + 1][];
            contours[0] = area.Outer;
            for (int i = 0; i < area.Holes.Length; i++) contours[i + 1] = area.Holes[i];
            for (int contour = 0; contour < contours.Length; contour++)
            {
                Vector2[] outline = contours[contour];
                float orientation = SignedPolygonArea(outline) >= 0 ? 1 : -1;
                if (contour != 0) orientation = -orientation;
                for (int i = 0; i < outline.Length; i++)
                {
                    Vector2 a = outline[i], b = outline[(i + 1) % outline.Length], delta = b - a;
                    float lengthSquared = delta.LengthSquared();
                    if (lengthSquared == 0)
                        continue;
                    Vector2 projected = a + Math.Clamp(Vector2.Dot(local - a, delta) / lengthSquared, 0, 1) * delta;
                    if (Vector2.DistanceSquared(local, projected) >= best)
                        continue;
                    Vector2 inward = new Vector2(-delta.Y, delta.X) * orientation / MathF.Sqrt(lengthSquared);
                    for (int clearance = 32; clearance <= 2048; clearance *= 2)
                    {
                        Vector2 guess = projected + inward * clearance;
                        if (!ContainsPlayableArea(area, guess))
                            continue;
                        Vector3 world = new(guess.X + zone.XOffset, guess.Y + zone.YOffset, position.Z);
                        Vector3? surface = pathing.GetClosestPoint(zone, world, 64, 64, 4096, pathing.DefaultFilters);
                        if (!surface.HasValue || !float.IsFinite(surface.Value.X) || !float.IsFinite(surface.Value.Y) || !float.IsFinite(surface.Value.Z) || !zone.IsPointInZone(surface.Value)
                            || Math.Abs(surface.Value.Z - position.Z) > 4096
                            || !ContainsPlayableArea(area, new(surface.Value.X - zone.XOffset, surface.Value.Y - zone.YOffset)))
                            continue;
                        Vector2 candidate = new(surface.Value.X - zone.XOffset, surface.Value.Y - zone.YOffset);
                        bool clear = true;
                        foreach (Vector2[] boundary in contours)
                        for (int edge = 0; edge < boundary.Length; edge++)
                            if (DistanceSquared(candidate, boundary[edge], boundary[(edge + 1) % boundary.Length]) < 32 * 32)
                            {
                                clear = false;
                                break;
                            }
                        if (!clear)
                            continue;
                        float distance = Vector3.DistanceSquared(position, surface.Value);
                        if (distance < best && ConnectedInitialTerrain(zone, pathing, position, surface.Value))
                        {
                            best = distance;
                            corrected = surface.Value;
                            found = true;
                        }
                        break;
                    }
                }
            }
            return found;
        }

        private static bool ConnectedInitialTerrain(Zone zone, IPathfindingMgr pathing, Vector3 start, Vector3 end)
        {
            EDtPolyFlags[] filters = InitialFilters.GetValue(pathing, static provider => new InitialRepairFilters(provider)).Value;
            Vector3? floor = pathing.GetClosestPoint(zone, start, 64, 64, 4096, filters);
            if (!floor.HasValue)
                return false;
            Vector3 current = floor.Value;
            Span<WrappedPathfindingNode> nodes = stackalloc WrappedPathfindingNode[512];
            Span<Vector3> visited = stackalloc Vector3[16];
            for (int leg = 0; leg < visited.Length; leg++)
            {
                PathfindingResult result = pathing.GetPathStraight(zone, current, end, filters, nodes);
                if (result.Status is not (PathfindingStatus.PathFound or PathfindingStatus.PartialPathFound)
                    || result.NodeCount < 1 || result.NodeCount > nodes.Length)
                    return false;
                Vector3 next = nodes[result.NodeCount - 1].Position;
                if (!float.IsFinite(next.X) || !float.IsFinite(next.Y) || !float.IsFinite(next.Z))
                    return false;
                if (result.Status == PathfindingStatus.PathFound)
                    return Vector3.DistanceSquared(next, end) <= 32 * 32;
                if (Vector3.DistanceSquared(current, next) <= 32 * 32)
                    return false;
                for (int i = 0; i < leg; i++)
                    if (Vector3.DistanceSquared(visited[i], next) <= 32 * 32)
                        return false;
                visited[leg] = current;
                current = next;
            }
            return false;
        }
    }
}
