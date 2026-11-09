using System;
using System.Numerics;
using OpenDAoC.Pathing;
using DOL.GS.Keeps;

namespace DOL.GS
{
    public abstract class PathfindingMgrBase : IPathfindingMgr
    {
        public PathfindingMgrBase()
        {
            DefaultFilters = [EDtPolyFlags.All ^ EDtPolyFlags.Disabled, EDtPolyFlags.BlockingWall | EDtPolyFlags.BlockingZoneBoundary];
            BlockingDoorAvoidanceFilters = [DefaultFilters[0], DefaultFilters[1] | EDtPolyFlags.BlockingDoor];
        }

        public virtual bool Init()
        {
            return true;
        }

        public virtual void Stop() { }

        public virtual bool RegisterDoor(GameDoorBase door)
        {
            return true;
        }

        public virtual void UnregisterDoor(GameDoorBase door) { }

        public virtual bool UpdateDoorFlags(GameDoorBase door)
        {
            return true;
        }

        public virtual bool RegisterKeepWall(GameKeepComponent component) => true;

        public virtual void UnregisterKeepWall(GameKeepComponent component) { }

        public virtual bool UpdateKeepWallFlags(GameKeepComponent component) => true;

        public virtual bool UpdateKeepAppearance(AbstractGameKeep keep) => true;

        public virtual long GetNavigationRevision(Zone zone) => 0;
        public virtual bool TryGetConnectivityComponent(Zone zone, Vector3 position, out ulong component, out bool complete) { component = 0; complete = false; return false; }

        public virtual PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            return new(PathfindingStatus.NavmeshUnavailable, 0);
        }

        public virtual Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
        {
            return end;
        }

        public virtual Vector3? GetRandomPoint(Zone zone, Vector3 position, float radius, EDtPolyFlags[] filters)
        {
            return position;
        }

        public virtual Vector3? GetClosestPoint(Zone zone, Vector3 position, EDtPolyFlags[] filters)
        {
            return position;
        }

        public virtual Vector3? GetClosestPoint(Zone zone, Vector3 position, float xRange, float yRange, float zRange, EDtPolyFlags[] filters)
        {
            return position;
        }

        public virtual Vector3? GetClosestPointInBounds(Zone zone, Vector3 origin, Vector3 minOffset, Vector3 maxOffset, EDtPolyFlags[] filters)
        {
            return origin;
        }

        public virtual Vector3? GetRoofAbove(Zone zone, Vector3 position, float maxHeight, EDtPolyFlags[] filters)
        {
            return position;
        }

        public virtual Vector3? GetHighestRoofAbove(Zone zone, Vector3 position, float maxHeight, EDtPolyFlags[] filters)
        {
            return null;
        }

        public virtual Vector3? GetFloorBeneath(Zone zone, Vector3 position, float maxDepth, EDtPolyFlags[] filters)
        {
            return position;
        }

        public virtual bool TryGetSurfaceFlags(Zone zone, Vector3 position, out EDtPolyFlags flags)
        {
            flags = 0;
            return false;
        }

        public virtual bool TrySnapToMesh(Zone zone, ref Vector3 position, float range)
        {
            return true;
        }

        public virtual bool HasLineOfSight(Zone zone, Vector3 position, Vector3 target, EDtPolyFlags[] filters)
        {
            return true;
        }

        public virtual Vector3? GetNearestPoly(Zone zone, Vector3 point, EDtPolyFlags[] filters)
        {
            return point;
        }

        public virtual bool HasNavmesh(Zone zone)
        {
            return false;
        }

        public virtual bool IsAvailable => false;
        public virtual EDtPolyFlags[] DefaultFilters { get; }
        public virtual EDtPolyFlags[] BlockingDoorAvoidanceFilters { get; }
    }
}
