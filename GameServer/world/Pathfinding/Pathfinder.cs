using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using DOL.GS.Movement;
using DOL.Logging;
using OpenDAoC.Pathing;
using static DOL.GS.GameNPC;

namespace DOL.GS
{
    public sealed class Pathfinder
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public const int NODE_REACHED_DISTANCE = 16; // Exposed for NpcMovementComponent.
        private const int MIN_TARGET_DIFF_REPLOT_DISTANCE = 64;

        private PathBuffer _activePath = new();
        private PathBuffer _calculationBuffer = new();
        private PathBuffer _lookaheadPath = new();
        private Vector3 _lastTarget;
        private Vector3 _lookaheadStart;
        private Vector3 _lookaheadTarget;
        private PathVisualization _pathVisualization;
        private bool _allowedToPath;
        private Zone _lookaheadZone;
        private long _lookaheadNavigationRevision;
        private PathfindingStatus _lookaheadStatus;
        private bool _hasLookaheadPath;

        // Off-mesh connections.
        private Vector3 _pendingTarget;
        private bool _replotDeferred;
        private Vector3? _offMeshCommitEnd;

        // Cross-zone bridging.
        private Zone _lastZone;
        private long _lastNavigationRevision;
        private Vector3 _localTarget;
        private Vector3? _crossZoneEntryPoint;

        public GameNPC Owner { get; }
        public bool ShouldPath => _allowedToPath && (Owner.Flags & (eFlags.FLYING | eFlags.SWIMMING)) == 0;
        public bool IsJumping => _offMeshCommitEnd.HasValue;
        public bool ForceReplot { get; set; }
        public PathfindingStatus PathfindingStatus { get; private set; }

        public static EDtPolyFlags[] DefaultFilters => PathfindingProvider.Instance.DefaultFilters;
        public static EDtPolyFlags[] BlockingDoorAvoidanceFilters => PathfindingProvider.Instance.BlockingDoorAvoidanceFilters;

        public Pathfinder(GameNPC owner)
        {
            ForceReplot = true;
            Owner = owner;
            _allowedToPath = Owner is not GameTaxi and not GameTaxiBoat;
        }

        public void Clear()
        {
            _activePath.Clear();
            _calculationBuffer.Clear();
            ClearLookahead();
            _lastTarget = Vector3.Zero;
            _pendingTarget = Vector3.Zero;
            _replotDeferred = false;
            _offMeshCommitEnd = null;
            _lastZone = null;
            _lastNavigationRevision = 0;
            _localTarget = Vector3.Zero;
            _crossZoneEntryPoint = null;
            PathfindingStatus = PathfindingStatus.NotSet;
            ForceReplot = true;
        }

        public void ClearLookahead()
        {
            _lookaheadPath.Clear();
            _lookaheadStart = Vector3.Zero;
            _lookaheadTarget = Vector3.Zero;
            _lookaheadZone = null;
            _lookaheadNavigationRevision = 0;
            _lookaheadStatus = PathfindingStatus.NotSet;
            _hasLookaheadPath = false;
            RefreshPathVisualization();
        }

        public void PrepareLookahead(Zone zone, Vector3 start, Vector3 target)
        {
            ClearLookahead();

            if (!ShouldPath || zone?.IsPathfindingEnabled != true)
                return;

            // Lookahead is only for a single zone. Cross-zone movement keeps the existing
            // Pathfinder state machine and calculates normally at the transition.
            if (Owner.CurrentRegion.GetZone((int) target.X, (int) target.Y) != zone)
                return;

            PathfindingStatus status = CalculatePath(_lookaheadPath, zone, start, target, DefaultFilters);

            if (status is not PathfindingStatus.PathFound)
            {
                ClearLookahead();
                return;
            }

            _lookaheadStart = start;
            _lookaheadTarget = target;
            _lookaheadZone = zone;
            _lookaheadNavigationRevision = PathfindingProvider.Instance.GetNavigationRevision(zone);
            _lookaheadStatus = status;
            _hasLookaheadPath = true;
            RefreshPathVisualization();
        }

        private PathfindingStatus CalculatePath(PathBuffer pathBuffer, Zone zone, Vector3 position, Vector3 target, EDtPolyFlags[] filters)
        {
            const int MAX_PATH_NODES = 512;
            const int DOOR_SEARCH_DISTANCE = 128;

            WrappedPathfindingNode[] rentedNodeBuffer = ArrayPool<WrappedPathfindingNode>.Shared.Rent(MAX_PATH_NODES);

            try
            {
                PathfindingResult pathfindingResult = PathfindingProvider.Instance.GetPathStraight(zone, position, target, filters, rentedNodeBuffer);

                pathBuffer.Clear();

                if (pathfindingResult.Status is PathfindingStatus.BufferTooSmall)
                {
                    if (log.IsWarnEnabled)
                        log.Warn($"Path buffer for {Owner} was too small. Needed {pathfindingResult.NodeCount}, had {MAX_PATH_NODES}.");
                }

                int nodeCount = Math.Min(pathfindingResult.NodeCount, MAX_PATH_NODES);

                if (nodeCount > 0)
                {
                    // Keep track of doors on the path.
                    // Skip the first node if it isn't a door.
                    for (int i = 0; i < nodeCount; i++)
                    {
                        WrappedPathfindingNode node = rentedNodeBuffer[i];
                        bool isDoor = (node.Flags & EDtPolyFlags.AnyDoor) != 0;

                        if (i == 0 && !isDoor)
                            continue;

                        pathBuffer.Nodes.Enqueue(node);

                        if (!isDoor)
                            continue;

                        Point3D point = new(node.Position.X, node.Position.Y, node.Position.Z);
                        pathBuffer.Doors[node] = new(1);
                        Owner.CurrentRegion.GetInRadius(point, eGameObjectType.DOOR, DOOR_SEARCH_DISTANCE, pathBuffer.Doors[node]);
                    }
                }

                return pathfindingResult.Status;
            }
            finally
            {
                ArrayPool<WrappedPathfindingNode>.Shared.Return(rentedNodeBuffer);
            }
        }

        public PathingStep GetNextStep(Zone zone, Vector3 position, Vector3 target, bool allowLookahead = false)
        {
            const int NODE_REACHED_DISTANCE_STRICT = 2;

            if (allowLookahead)
                TryActivateLookahead(zone, position, target);

            ReplotIfNeeded(zone, position, target);

            // Never replot while on an off-mesh link; the agent is off the walkable mesh.
            // Check if any doors on the path have become closed and can't be opened via interaction.
            // If so, try to replot with door avoidance filters.
            if (!_offMeshCommitEnd.HasValue && PathContainsBlockingDoor())
                TryApplyAlternativePath(zone, position, target);

            if (!_activePath.Nodes.TryPeek(0, out WrappedPathfindingNode current))
                return BuildCompletionStep(null);

            float distanceToCurrentSqr = (current.Position - position).LengthSquared();

            if (distanceToCurrentSqr > NODE_REACHED_DISTANCE * NODE_REACHED_DISTANCE)
                return new(NextNodeResult.Valid, current.Position);

            if (NodeContainsDoor(current, true))
            {
                if (!TryPassThroughDoor(current))
                    return new(NextNodeResult.Waiting);

                Zone newZone = Owner.CurrentRegion.GetZone(Owner.X, Owner.Y);
                if (newZone == null)
                    return new(NextNodeResult.Waiting);

                return GetNextStep(newZone, new(Owner.X, Owner.Y, Owner.Z), target);
            }

            int nodesToRemove = 0;
            Vector3? snapPosition = null;

            if (distanceToCurrentSqr <= NODE_REACHED_DISTANCE_STRICT * NODE_REACHED_DISTANCE_STRICT)
            {
                nodesToRemove = 1;
                snapPosition = current.Position;
            }
            else if (Owner.movementComponent.IsMoving)
            {
                float dot = Vector3.Dot(current.Position - position, Vector3.Normalize(Owner.movementComponent.Velocity));

                if (dot < 0f)
                {
                    nodesToRemove = 1;
                    snapPosition = current.Position;
                }
            }

            for (int i = 0; i < nodesToRemove; i++)
            {
                WrappedPathfindingNode node = _activePath.Nodes.Dequeue();

                if (_activePath.Doors.Remove(node, out List<GameDoorBase> doors))
                {
                    foreach (GameDoorBase door in doors)
                    {
                        if (door.CanBeOpenedViaInteraction)
                            door.Open();
                    }
                }
            }

            if (!_activePath.Nodes.TryPeek(0, out WrappedPathfindingNode next))
                return BuildCompletionStep(snapPosition);

            return new(NextNodeResult.Valid, next.Position, snapPosition);
        }

        private bool TryActivateLookahead(Zone zone, Vector3 position, Vector3 target)
        {
            if (!_hasLookaheadPath || zone != _lookaheadZone || target != _lookaheadTarget)
                return false;

            long navigationRevision = PathfindingProvider.Instance.GetNavigationRevision(zone);

            if (navigationRevision != _lookaheadNavigationRevision ||
                (_lookaheadStart - position).LengthSquared() > NODE_REACHED_DISTANCE * NODE_REACHED_DISTANCE)
            {
                ClearLookahead();
                return false;
            }

            (_activePath, _lookaheadPath) = (_lookaheadPath, _activePath);
            _lastZone = zone;
            _lastNavigationRevision = navigationRevision;
            _lastTarget = target;
            _localTarget = target;
            _crossZoneEntryPoint = null;
            _offMeshCommitEnd = null;
            _replotDeferred = false;
            PathfindingStatus = _lookaheadStatus;
            ForceReplot = false;
            ClearLookahead();
            return true;
        }

        private PathingStep BuildCompletionStep(Vector3? snapPosition)
        {
            return _crossZoneEntryPoint.HasValue && PathfindingStatus is PathfindingStatus.PathFound ?
                new(NextNodeResult.Valid, _crossZoneEntryPoint, snapPosition) :
                new(NextNodeResult.PathComplete, null, snapPosition);
        }

        private void ReplotIfNeeded(Zone zone, Vector3 position, Vector3 target)
        {
            long navigationRevision = PathfindingProvider.Instance.GetNavigationRevision(zone);

            // Keep walls mutate polygon flags in the loaded mesh.
            // An unchanged movement target must still replot when that topology changes.
            if (zone == _lastZone && navigationRevision != _lastNavigationRevision)
                ForceReplot = true;

            // Keep the latest order so we can replot toward it after an off-mesh link.
            _pendingTarget = target;

            UpdateOffMeshLinkState(position);

            // While moving from a mesh to another, the NPC is not on a walkable poly.
            // Replanning during off-mesh links can yield NoPathFound and leaves them stuck.
            if (_offMeshCommitEnd.HasValue)
            {
                if (ForceReplot ||
                    zone != _lastZone ||
                    !_lastTarget.IsInRange(target, MIN_TARGET_DIFF_REPLOT_DISTANCE))
                {
                    _replotDeferred = true;
                }

                ForceReplot = false;
                return;
            }

            // Honor any order received mid-link.
            if (_replotDeferred)
            {
                ForceReplot = true;
                _replotDeferred = false;
                target = _pendingTarget;
            }

            // Check if we can reuse our path. We assume that we ourselves never "suddenly" warp to a completely different pos.
            if (!ForceReplot && zone == _lastZone)
            {
                if (_lastTarget.IsInRange(target, MIN_TARGET_DIFF_REPLOT_DISTANCE))
                    return;

                // If we are currently pathing to a zone border and the target is still outside the zone, suppress recalculation.
                // This stops the exit point from shifting constantly, which can cause the NPC to stutter / spin indefinitely.
                if (_crossZoneEntryPoint.HasValue && !zone.IsPointInZone(target))
                {
                    _lastTarget = target;
                    return;
                }
            }

            // Find a crossing point to the next zone if its outside the current zone.
            if (!zone.IsPointInZone(target) &&
                TryGetZoneExitPoint(zone, position, target, out Vector3 exitPoint, out Vector3 entryPoint))
            {
                _localTarget = exitPoint;
                _crossZoneEntryPoint = entryPoint;
            }
            else
            {
                _localTarget = target;
                _crossZoneEntryPoint = null;
            }

            _offMeshCommitEnd = null;

            PathfindingStatus status = CalculatePath(_activePath, zone, position, _localTarget, DefaultFilters);
            _lastZone = zone;
            _lastNavigationRevision = navigationRevision;
            UpdatePathState(status, target);
        }

        private void UpdateOffMeshLinkState(Vector3 position)
        {
            if (_offMeshCommitEnd.HasValue)
            {
                float distSq = (_offMeshCommitEnd.Value - position).LengthSquared();

                if (distSq <= NODE_REACHED_DISTANCE * NODE_REACHED_DISTANCE)
                    _offMeshCommitEnd = null;

                return;
            }

            if (!_activePath.Nodes.TryPeek(0, out WrappedPathfindingNode next))
                return;

            if (!IsJumpNode(next))
                return;

            float distToJumpStartSq = (next.Position - position).LengthSquared();

            if (distToJumpStartSq > NODE_REACHED_DISTANCE * NODE_REACHED_DISTANCE)
                return;

            int endIndex = ResolveOffMeshLinkEndIndex();
            _offMeshCommitEnd = _activePath.Nodes.Peek(endIndex).Position;
        }

        private int ResolveOffMeshLinkEndIndex()
        {
            int count = _activePath.Nodes.Count;

            if (count <= 0)
                return 0;

            int firstNonJump = 0;

            while (firstNonJump < count && IsJumpNode(_activePath.Nodes.Peek(firstNonJump)))
                firstNonJump++;

            return firstNonJump < count ? firstNonJump : count - 1;
        }

        private static bool IsJumpNode(WrappedPathfindingNode node)
        {
            return (node.Flags & EDtPolyFlags.Jump) != 0;
        }

        private bool TryGetZoneExitPoint(Zone zone, Vector3 position, Vector3 target, out Vector3 inZonePoint, out Vector3 neighborZonePoint)
        {
            const float BORDER_PRECISION = 0.5f;
            const float ZONE_BORDER_MARGIN = 8f;
            const float SNAP_EXTENT = 128f;
            const float ZONE_BORDER_HEIGHT_RANGE = 4000f;

            Vector3 inside = position;
            Vector3 outside = target;

            // Binary search along the straight line until our two points converge on the border.
            while ((outside - inside).LengthSquared() > BORDER_PRECISION * BORDER_PRECISION)
            {
                Vector3 mid = (inside + outside) * 0.5f;

                if (zone.IsPointInZone(mid))
                    inside = mid;
                else
                    outside = mid;
            }

            Vector3 crossing = outside - inside;
            float distance = crossing.Length();

            if (distance <= 0)
            {
                inZonePoint = inside;
                neighborZonePoint = outside;
            }
            else
            {
                Vector3 direction = crossing / distance;
                inZonePoint = inside - direction * ZONE_BORDER_MARGIN;
                neighborZonePoint = outside + direction * ZONE_BORDER_MARGIN;
            }

            // Snap the exit point in the current zone.
            Vector3? snapped = PathfindingProvider.Instance.GetClosestPoint(zone, inZonePoint, SNAP_EXTENT, SNAP_EXTENT, ZONE_BORDER_HEIGHT_RANGE, DefaultFilters);

            if (!snapped.HasValue)
                return false;

            inZonePoint = snapped.Value;

            // Snap the entry point in the neighboring zone.
            Zone neighborZone = Owner.CurrentRegion.GetZone((int) neighborZonePoint.X, (int) neighborZonePoint.Y);

            if (neighborZone == null)
                return false;

            snapped = PathfindingProvider.Instance.GetClosestPoint(neighborZone, neighborZonePoint, SNAP_EXTENT, SNAP_EXTENT, ZONE_BORDER_HEIGHT_RANGE, DefaultFilters);

            if (!snapped.HasValue)
                return false;

            neighborZonePoint = snapped.Value;
            return true;
        }

        private void TryApplyAlternativePath(Zone zone, Vector3 position, Vector3 target)
        {
            PathfindingStatus altStatus = CalculatePath(_calculationBuffer, zone, position, _localTarget, BlockingDoorAvoidanceFilters);

            // Abort if the alternative path isn't complete and let the caller handle the original path.
            if (altStatus is not PathfindingStatus.PathFound)
                return;

            (_activePath, _calculationBuffer) = (_calculationBuffer, _activePath);
            UpdatePathState(altStatus, target);
        }

        private void UpdatePathState(PathfindingStatus status, Vector3 target)
        {
            PathfindingStatus = status;
            _lastTarget = target;
            ForceReplot = false;
            _pathVisualization?.Visualize(_activePath.Nodes, Owner.CurrentRegion);
        }

        private bool PathContainsBlockingDoor()
        {
            foreach (List<GameDoorBase> doorsAroundNode in _activePath.Doors.Values)
            {
                foreach (GameDoorBase door in doorsAroundNode)
                {
                    if (door.State is eDoorState.Closed && !door.CanBeOpenedViaInteraction && !door.CanBePassedByPet(Owner))
                        return true;
                }
            }

            return false;
        }

        private bool TryPassThroughDoor(WrappedPathfindingNode node)
        {
            if (!_activePath.Doors.TryGetValue(node, out List<GameDoorBase> doors))
                return false;

            foreach (GameDoorBase door in doors)
            {
                if (door.State is eDoorState.Closed && door.CanBePassedByPet(Owner) && door.TryPassThrough(Owner))
                {
                    ForceReplot = true;
                    return true;
                }
            }

            return false;
        }

        private bool NodeContainsDoor(WrappedPathfindingNode node, bool blockingOnly)
        {
            if (_activePath.Doors.TryGetValue(node, out List<GameDoorBase> doors))
            {
                foreach (GameDoorBase door in doors)
                {
                    if (!blockingOnly || (door.State is eDoorState.Closed && !door.CanBeOpenedViaInteraction))
                        return true;
                }
            }

            return false;
        }

        public bool TryGetClosestReachableNode(Zone zone, Vector3 position, Vector3 target, out Vector3? node)
        {
            // This currently doesn't bridge zone crossings. Unsure if needed.

            // Never touch _activePath while committed to an off-mesh link.
            if (_offMeshCommitEnd.HasValue)
            {
                node = null;
                return false;
            }

            if (ForceReplot || !_lastTarget.IsInRange(target, MIN_TARGET_DIFF_REPLOT_DISTANCE))
            {
                CalculatePath(_activePath, zone, position, target, BlockingDoorAvoidanceFilters);
                _lastTarget = target;
                ForceReplot = false;
            }

            if (_activePath.Nodes.Count <= 0)
            {
                node = null;
                return false;
            }

            node = _activePath.Nodes.Peek(_activePath.Nodes.Count - 1).Position;
            return true;
        }

        public void ToggleVisualization()
        {
            if (_pathVisualization != null)
            {
                _pathVisualization.CleanUp();
                _pathVisualization = null;
                return;
            }

            _pathVisualization = new();
            RefreshPathVisualization();
        }

        private void RefreshPathVisualization()
        {
            if (_pathVisualization == null)
                return;

            _pathVisualization.Visualize(
                _activePath.Nodes,
                _hasLookaheadPath ? _lookaheadPath.Nodes : null,
                Owner.CurrentRegion);
        }

        public override string ToString()
        {
            return $"{nameof(Pathfinder)}[Target={_lastTarget}, " +
                $"Nodes={_activePath.Nodes.Count}, " +
                $"NextNode={(_activePath.Nodes.Count > 0 ? _activePath.Nodes.Peek(0).ToString() : null)}]";
        }

        public readonly record struct PathingStep(NextNodeResult Result, Vector3? NextNode = null, Vector3? SnapPosition = null);

        public enum NextNodeResult
        {
            Valid,
            Waiting,
            PathComplete
        }

        private class PathBuffer
        {
            public RingQueue<WrappedPathfindingNode> Nodes { get; } = new();
            public Dictionary<WrappedPathfindingNode, List<GameDoorBase>> Doors { get; } = new();

            public void Clear()
            {
                Nodes.Clear();
                Doors.Clear();
            }
        }
    }
}
