using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;

namespace DOL.GS.Movement
{
    public class MovementMgr
    {
        /// <summary>
        /// Defines a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        // Published snapshots and their point lists are never modified. A reader sees
        // the header and waypoints from the same generation without a global lock.
        internal sealed record PathCache(Dictionary<string, DbPath> Paths,
            Dictionary<string, SortedList<int, DbPathPoint>> Points);
        private static PathCache _paths;
        private static readonly Lock _lock = new();

        private static PathCache GetPathCache()
        {
            PathCache snapshot = Volatile.Read(ref _paths);
            if (snapshot != null) return snapshot;
            lock (_lock)
            {
                snapshot = _paths;
                if (snapshot != null) return snapshot;
                Dictionary<string, DbPath> paths = new();
                Dictionary<string, SortedList<int, DbPathPoint>> points = new();
                foreach (DbPath path in GameServer.Database.SelectAllObjects<DbPath>()) paths.Add(path.PathID, path);
                int duplicateCount = 0;
                foreach (DbPathPoint point in GameServer.Database.SelectAllObjects<DbPathPoint>())
                {
                    if (!points.TryGetValue(point.PathId, out SortedList<int, DbPathPoint> list))
                        points[point.PathId] = list = new();
                    if (!list.TryAdd(point.Step, point)) duplicateCount++;
                }
                if (duplicateCount > 0) log.ErrorFormat("{0} duplicate steps ignored while loading paths.", duplicateCount);
                snapshot = new(paths, points);
                Volatile.Write(ref _paths, snapshot);
                log.InfoFormat("Path cache filled with {0} paths.", paths.Count);
                return snapshot;
            }
        }

        public static void UpdatePathInCache(string pathID)
        {
            lock (_lock)
            {
                PathCache previous = GetPathCache();
                DbPath path = DOLDB<DbPath>.SelectObject(DB.Column("PathID").IsEqualTo(pathID));
                SortedList<int, DbPathPoint> points = new();
                foreach (DbPathPoint point in DOLDB<DbPathPoint>.SelectObjects(DB.Column("PathID").IsEqualTo(pathID)))
                    points.TryAdd(point.Step, point);
                Dictionary<string, DbPath> headers = new(previous.Paths);
                Dictionary<string, SortedList<int, DbPathPoint>> waypoints = new(previous.Points);
                if (path == null) headers.Remove(pathID);
                else headers[pathID] = path;
                waypoints[pathID] = points;
                Volatile.Write(ref _paths, new(headers, waypoints));
            }
        }

        /// <summary>Checks for usable waypoints without constructing a mutable path.</summary>
        public static bool HasUsablePath(string pathID) =>
            !string.IsNullOrEmpty(pathID) && GetPathCache().Points.TryGetValue(pathID, out var points) && points.Count > 0;

        /// <summary>Creates private traversal nodes from one immutable cache generation.</summary>
        public static PathPoint LoadPath(string pathID)
        {
            if (string.IsNullOrEmpty(pathID)) return null;
            PathCache snapshot = GetPathCache();
            if (!snapshot.Points.TryGetValue(pathID, out var pathPoints)) return null;
            EPathType pathType = snapshot.Paths.TryGetValue(pathID, out DbPath dbpath) ? (EPathType)dbpath.PathType : EPathType.Once;
            PathPoint first = null;
            PathPoint previous = null;
            for (int i = 0; i < pathPoints.Count; i++)
            {
                DbPathPoint point = pathPoints.Values[i];
                PathPoint current = new(point.X, point.Y, point.Z, (short)point.MaxSpeed, pathType, point.WaitTime, point.TriggerName);
                first ??= current;
                current.Prev = previous;
                if (previous != null) previous.Next = current;
                previous = current;
            }
            return first;
        }

        /// <summary>
        /// Saves the path into the database
        /// </summary>
        /// <param name="pathID">The path ID</param>
        /// <param name="path">The path waypoint</param>
        public static void SavePath(string pathID, PathPoint path)
        {
            if (path == null)
                return;

            pathID.Replace('\'', '/');

			// First delete any path with this pathID from the database

			var dbpath = DOLDB<DbPath>.SelectObject(DB.Column("PathID").IsEqualTo(pathID));
			if (dbpath != null)
			{
				GameServer.Database.DeleteObject(dbpath);
			}

			GameServer.Database.DeleteObject(DOLDB<DbPathPoint>.SelectObjects(DB.Column("PathID").IsEqualTo(pathID)));

			// Now add this path and iterate through the PathPoint linked list to add all the path points

            PathPoint root = FindFirstPathPoint(path);

            //Set the current pathpoint to the rootpoint!
            path = root;
            dbpath = new DbPath(pathID, root.Type);
            GameServer.Database.AddObject(dbpath);

            int i = 1;
            do
            {
                DbPathPoint dbpp = new DbPathPoint(path.X, path.Y, path.Z, path.MaxSpeed, path.WaitTime, path.TriggerName);
                dbpp.Step = i++;
                dbpp.PathId = pathID;
                GameServer.Database.AddObject(dbpp);
                path = path.Next;
            }
			while (path != null && path != root);

			UpdatePathInCache(pathID);
        }

        /// <summary>
        /// Builds a path from points defined in code, for scripted NPCs that don't use database paths.
        /// Path points are mutable, so the chain shouldn't be shared between NPCs.
        /// </summary>
        /// <returns>The first pathpoint of the path</returns>
        public static PathPoint CreatePath(EPathType type, short maxSpeed, params (int X, int Y, int Z)[] points)
        {
            PathPoint first = null;
            PathPoint prev = null;

            foreach ((int x, int y, int z) in points)
            {
                PathPoint point = new(x, y, z, maxSpeed, type)
                {
                    Prev = prev
                };

                first ??= point;

                if (prev != null)
                    prev.Next = point;

                prev = point;
            }

            return first;
        }

        /// <summary>
        /// Searches for the first point in the waypoints chain
        /// </summary>
        /// <param name="path">One of the pathpoints</param>
        /// <returns>The first pathpoint in the chain or null</returns>
        public static PathPoint FindFirstPathPoint(PathPoint path)
        {
            PathPoint root = path;
            // avoid circularity
            int iteration = 50000;
            while (path.Prev != null && path.Prev != root)
            {
                path = path.Prev;
                iteration--;
                if (iteration <= 0)
                {
                    if (log.IsErrorEnabled)
                        log.Error("Path cannot be saved, it seems endless");
                    return null;
                }
            }
            return path;
        }
    }
}
