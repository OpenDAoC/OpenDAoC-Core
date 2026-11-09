using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DOL.Logging;
using OpenDAoC.Pathing;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public sealed class LocalPathfindingMgr : PathfindingMgrBase
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        // Copy-on-write: replaced under _navMeshesLock, read without locking by every pathfinding query.
        private static Dictionary<ushort, NavMeshEntry> _navMeshes = new();
        private static readonly Dictionary<ushort, long> _navMeshSourceBytes = new();
        private static readonly Lock _navMeshesLock = new();
        private static long _navMeshLoadCount;

        private static readonly Dictionary<GameDoorBase, ulong[]> _doorPolyRefs = new();
        private static readonly Lock _doorPolyRefsLock = new();
        private static readonly Dictionary<GameKeepComponent, ulong[]> _keepWallPolyRefs = new();
        private static readonly Dictionary<(ushort ZoneId, int KeepId, int ComponentId), KeepWallClaim> _keepWallClaims = new();
        private static readonly Lock _keepWallPolyRefsLock = new();
        private static readonly Dictionary<ushort, KeepWallTileStates> _keepWallStates = new();

        // Each thread owns its query. Native tile replacements are refreshed by
        // the managed query; complete zone reloads are refreshed in TryGetQuery.
        private static readonly ThreadLocal<Dictionary<ushort, DetourNavMeshQuery>> _navmeshQueries = new(() => []);

        private static readonly EDtPolyFlags[] _doorMask = [EDtPolyFlags.Door, 0];
        private static readonly EDtPolyFlags[] _unrestrictedFilter = [EDtPolyFlags.All, 0];
        // BuildNav bakes each destructible breach as a dedicated Door-area convex
        // volume. Restrict claims to those split-out polygons; querying every walkable
        // polygon in the box can capture a large courtyard floor polygon.
        private static readonly EDtPolyFlags[] _keepWallClaimFilter = [EDtPolyFlags.Door, 0];
        private static readonly Vector3 _defaultHalfExtents = RecastCoords.DefaultHalfExtents;

        private readonly record struct KeepWallClaim(Vector3 Center, Vector3 HalfExtents);

        private sealed class NavMeshEntry(DetourNavMesh mesh, long revision)
        {
            public readonly DetourNavMesh Mesh = mesh;
            public long Revision = revision; // Bumped when keep walls change the mesh's flags or tiles.
        }

        public override bool Init()
        {
            if (log.IsInfoEnabled)
                log.Info($"Keep-wall pathfinding feature is {(Properties.ENABLE_KEEP_WALL_PATHFINDING ? "enabled" : "disabled")}");
            if (!DetourNavMesh.TryProbeNativeLibrary(out Exception error))
            {
                if (log.IsErrorEnabled)
                    log.Error($"{nameof(LocalPathfindingMgr)} did not find the Detour library", error);

                return false;
            }

            Parallel.ForEach(WorldMgr.Zones.Values, LoadNavMesh);
            return true;
        }

        public static void LoadNavMesh(Zone zone)
        {
            if (!zone.InGame)
                return;

            ushort id = zone.ID;
            string path = Path.GetFullPath(Path.Join("navmesh", $"zone{id:D3}.nav"));

            if (!File.Exists(path))
            {
                // Fall back to old "pathing" folder for backwards compatibility.
                path = Path.GetFullPath(Path.Join("pathing", $"zone{id:D3}.nav"));

                if (!File.Exists(path))
                {
                    if (log.IsDebugEnabled)
                        log.Debug($"Loading NavMesh failed for zone {id}! (File not found: {path})");

                    return;
                }
            }

            DetourNavMesh mesh = DetourNavMesh.TryLoad(path);

            if (mesh == null)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Loading NavMesh failed for zone {id}!");

                return;
            }

            KeepWallTileStates wallStates = null;
            if (Properties.ENABLE_KEEP_WALL_PATHFINDING)
            {
                try
                {
                    if (KeepWallStateArchive.HasStates(path))
                    {
                        wallStates = KeepWallTileStates.Load(mesh, path);
                        wallStates.InitializeIntact();
                        log.Info($"Loaded intact/breached keep-wall tile states for zone {id}");
                    }
                }
                catch (Exception ex)
                {
                    mesh.Dispose();
                    log.Error($"Cannot load keep-wall states for zone {id}; refusing incompatible navigation data", ex);
                    return;
                }
            }

            try
            {
                int blocked = ClientZoneBoundaries.Apply(mesh, zone);
                if (blocked > 0)
                    log.Info($"Applied client zone boundary walls for zone {id}: {blocked} blocked polygons");
            }
            catch (Exception ex)
            {
                mesh.Dispose();
                log.Error($"Cannot apply client zone boundary walls for zone {id}; refusing unsafe navigation data", ex);
                return;
            }

            if (log.IsInfoEnabled)
                log.Info($"Loading NavMesh successful for zone {id}");

            lock (_navMeshesLock)
            {
                Dictionary<ushort, NavMeshEntry> navMeshes = new(_navMeshes);

                if (navMeshes.TryGetValue(zone.ID, out NavMeshEntry existing))
                    existing.Mesh.Dispose();

                // Every load starts a distinct revision range, so anything keyed on the revision sees the new mesh.
                navMeshes[zone.ID] = new(mesh, ++_navMeshLoadCount << 32);
                Volatile.Write(ref _navMeshes, navMeshes);
                _navMeshSourceBytes[zone.ID] = new FileInfo(path).Length;
                _keepWallStates.Remove(zone.ID);
                if (wallStates != null) _keepWallStates[zone.ID] = wallStates;
            }

            LoadKeepWallClaims(zone.ID, Path.ChangeExtension(path, ".keepwalls"));

            zone.IsPathfindingEnabled = true;
        }

        private static void LoadKeepWallClaims(ushort zoneId, string path)
        {
            lock (_keepWallPolyRefsLock)
            {
                foreach (var key in _keepWallClaims.Keys.Where(key => key.ZoneId == zoneId).ToArray())
                    _keepWallClaims.Remove(key);

                if (!File.Exists(path))
                    return;

                foreach (string line in File.ReadLines(path))
                {
                    string[] values = line.Split(',');
                    if (values.Length != 8 ||
                        !int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int keepId) ||
                        !int.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int componentId) ||
                        !float.TryParse(values[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                        !float.TryParse(values[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ||
                        !float.TryParse(values[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) ||
                        !float.TryParse(values[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float xRange) ||
                        !float.TryParse(values[6], NumberStyles.Float, CultureInfo.InvariantCulture, out float yRange) ||
                        !float.TryParse(values[7], NumberStyles.Float, CultureInfo.InvariantCulture, out float zRange))
                        continue;

                    _keepWallClaims[(zoneId, keepId, componentId)] =
                        new(new(x, y, z), new(xRange, yRange, zRange));
                }
            }

            if (log.IsInfoEnabled)
                log.Info($"Loaded baked keep-wall claims for zone {zoneId} from {path}");
        }

        public static void UnloadNavMesh(Zone zone)
        {
            DetourNavMesh mesh;

            lock (_navMeshesLock)
            {
                Dictionary<ushort, NavMeshEntry> navMeshes = new(_navMeshes);

                if (!navMeshes.Remove(zone.ID, out NavMeshEntry entry))
                    return;

                mesh = entry.Mesh;
                Volatile.Write(ref _navMeshes, navMeshes);
                _navMeshSourceBytes.Remove(zone.ID);
                _keepWallStates.Remove(zone.ID);
            }

            lock (_keepWallPolyRefsLock)
            {
                foreach (var key in _keepWallClaims.Keys.Where(key => key.ZoneId == zone.ID).ToArray())
                    _keepWallClaims.Remove(key);
            }

            zone.IsPathfindingEnabled = false;
            ClearQueriesForZone(zone.ID);
            mesh.Dispose();
        }

        public override void Stop()
        {
            lock (_navMeshesLock)
            {
                foreach (NavMeshEntry entry in _navMeshes.Values)
                    entry.Mesh.Dispose();

                Volatile.Write(ref _navMeshes, new Dictionary<ushort, NavMeshEntry>());
                _navMeshSourceBytes.Clear();
                _keepWallStates.Clear();
            }

            _doorPolyRefs.Clear();
            _keepWallPolyRefs.Clear();
            _keepWallClaims.Clear();
            _navmeshQueries.Value.Clear();
        }

        public override bool RegisterDoor(GameDoorBase door)
        {
            const int MAX_DOOR_POLYS = 24;

            Zone zone = door.CurrentZone;

            if (zone == null)
                return false;

            ulong[] candidatePolyRefs = GetNearestPolys(
                zone,
                new(door.X, door.Y, door.Z),
                _doorMask,
                128f, 128f, 32f,
                MAX_DOOR_POLYS);

            if (candidatePolyRefs.Length == 0)
                return false;

            lock (_doorPolyRefsLock)
            {
                if (_doorPolyRefs.ContainsKey(door))
                {
                    if (log.IsErrorEnabled)
                        log.Error($"Door (ID: {door.DoorId}) at {door.X},{door.Y},{door.Z} in zone {zone.ID} is already registered.");

                    return false;
                }

                if (log.IsWarnEnabled)
                {
                    HashSet<ulong> claimedPolyRefs = new();

                    foreach (var pair in _doorPolyRefs)
                    {
                        if (pair.Key.CurrentZone?.ID == zone.ID)
                        {
                            foreach (ulong poly in pair.Value)
                                claimedPolyRefs.Add(poly);
                        }
                    }

                    int claimedCount = 0;

                    foreach (ulong poly in candidatePolyRefs)
                    {
                        if (claimedPolyRefs.Contains(poly))
                            claimedCount++;
                    }

                    if (claimedCount == candidatePolyRefs.Length)
                    {
                        log.Warn($"Door (ID: {door.DoorId}) at {door.X},{door.Y},{door.Z} in zone {zone.ID} " +
                            "overlaps entirely with another door's polygons.");
                    }
                    else if (claimedCount > 0)
                    {
                        log.Warn($"Door (ID: {door.DoorId}) at {door.X},{door.Y},{door.Z} in zone {zone.ID} " +
                            $"has {claimedCount} overlapping polygons with another door.");
                    }
                }

                _doorPolyRefs.Add(door, candidatePolyRefs);
            }

            UpdateDoorFlags(zone, door);
            return true;
        }

        public override void UnregisterDoor(GameDoorBase door)
        {
            if (door == null)
                return;

            lock (_doorPolyRefsLock)
                _doorPolyRefs.Remove(door);
        }

        public override bool UpdateDoorFlags(GameDoorBase door)
        {
            Zone zone = door.CurrentZone;

            return zone != null && UpdateDoorFlags(zone, door);
        }

        private static bool UpdateDoorFlags(Zone zone, GameDoorBase door)
        {
            ulong[] polyRef;

            lock (_doorPolyRefsLock)
            {
                if (!_doorPolyRefs.TryGetValue(door, out polyRef))
                    return false;
            }

            if (!TryGetMesh(zone, out DetourNavMesh mesh) || !UpdateDoorFlags(mesh, polyRef, door))
                return false;
            IncrementNavigationRevision(zone);
            return true;
        }

        private static bool UpdateDoorFlags(DetourNavMesh mesh, ulong[] polyRefs, GameDoorBase door)
        {
            bool isBlockingDoor = door.State is eDoorState.Closed && !door.CanBeOpenedViaInteraction;
            EDtPolyFlags flagsToRemove = isBlockingDoor ? EDtPolyFlags.Door : EDtPolyFlags.BlockingDoor;
            EDtPolyFlags flagsToAdd = isBlockingDoor ? EDtPolyFlags.BlockingDoor : EDtPolyFlags.Door;
            EDtStatus status = mesh.UpdateFlags(polyRefs, flagsToRemove, flagsToAdd);

            return status.Succeeded();
        }

        public override bool RegisterKeepWall(GameKeepComponent component)
        {
            const int MAX_WALL_POLYS = 128;

            Zone zone = component.CurrentZone;
            if (zone == null)
                return false;

            if (TryGetWallStates(zone, component, out _))
                return UpdateKeepWallFlags(component);

            KeepWallClaim claim;
            lock (_keepWallPolyRefsLock)
            {
                if (!_keepWallClaims.TryGetValue((zone.ID, component.Keep.KeepID, component.ID), out claim))
                    return false;
            }

            // Query the exact authored breach volume emitted by BuildNav. A keep-piece
            // NIF pivot is not its breach center, and the offset varies by wall shape.
            ulong[] polyRefs = GetNearestPolys(zone, claim.Center,
                _keepWallClaimFilter, claim.HalfExtents.X, claim.HalfExtents.Y,
                claim.HalfExtents.Z, MAX_WALL_POLYS);

            if (polyRefs.Length == 0)
                return false;

            lock (_keepWallPolyRefsLock)
            {
                if (!_keepWallPolyRefs.TryAdd(component, polyRefs))
                    return false;
            }

            if (log.IsDebugEnabled)
                log.Debug($"Registered keep-wall breach polygons (KeepId: {component.Keep.KeepID}) " +
                    $"(ComponentId: {component.ID}) (ZoneId: {zone.ID}) (Polygons: {polyRefs.Length}) " +
                    $"(State: {(component.Health > 0 ? "intact" : "breached")})");

            return UpdateKeepWallFlags(component);
        }

        public override void UnregisterKeepWall(GameKeepComponent component)
        {
            if (component == null)
                return;

            lock (_keepWallPolyRefsLock)
                _keepWallPolyRefs.Remove(component);
        }

        public override bool UpdateKeepWallFlags(GameKeepComponent component)
        {
            Zone zone = component.CurrentZone;
            if (zone == null)
                return false;

            if (TryGetWallStates(zone, component, out KeepWallTileStates states))
            {
                if (!TryGetMesh(zone, out DetourNavMesh stateMesh)) return false;
                bool changed;
                lock (stateMesh.SyncRoot)
                {
                    try
                    {
                        changed = states.SetState(component.Keep.KeepID, component.ID, component.Health <= 0,
                            () =>
                            {
                                RefreshDoorClaims(zone, stateMesh);
                                ClientZoneBoundaries.Apply(stateMesh, zone);
                            });
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Keep-wall tile update failed (Zone: {zone.ID}, Keep: {component.Keep.KeepID}, Component: {component.ID})", ex);
                        return false;
                    }
                }
                if (changed)
                {
                    IncrementNavigationRevision(zone);
                    log.Info($"Keep-wall navigation changed to {(component.Health > 0 ? "intact" : "breached")} " +
                        $"(Zone: {zone.ID}, Keep: {component.Keep.KeepID}, Component: {component.ID})");
                }
                return true;
            }

            ulong[] polyRefs;
            lock (_keepWallPolyRefsLock)
            {
                if (!_keepWallPolyRefs.TryGetValue(component, out polyRefs))
                    return false;
            }

            if (!TryGetMesh(zone, out DetourNavMesh mesh))
                return false;

            List<ulong> blocked = new(polyRefs.Length);
            List<ulong> open = new(polyRefs.Length);

            // Adjacent wall claim boxes can share floor polygons. Recompute each
            // affected polygon from all owners instead of letting the last wall
            // update win and accidentally open an intact neighbor (or vice versa).
            lock (_keepWallPolyRefsLock)
            {
                foreach (ulong polyRef in polyRefs)
                {
                    bool hasIntactOwner = false;

                    foreach ((GameKeepComponent owner, ulong[] ownerPolys) in _keepWallPolyRefs)
                    {
                        if (owner.CurrentZone?.ID == zone.ID && owner.Health > 0 && Array.IndexOf(ownerPolys, polyRef) >= 0)
                        {
                            hasIntactOwner = true;
                            break;
                        }
                    }

                    (hasIntactOwner ? blocked : open).Add(polyRef);
                }
            }

            EDtStatus blockedStatus = blocked.Count == 0 ? EDtStatus.DT_SUCCESS :
                mesh.UpdateFlags(CollectionsMarshal.AsSpan(blocked), 0, EDtPolyFlags.BlockingWall);
            EDtStatus openStatus = open.Count == 0 ? EDtStatus.DT_SUCCESS :
                mesh.UpdateFlags(CollectionsMarshal.AsSpan(open), EDtPolyFlags.BlockingWall, 0);

            if (!blockedStatus.Succeeded() || !openStatus.Succeeded())
                return false;

            IncrementNavigationRevision(zone);
            return true;
        }

        public override bool UpdateKeepAppearance(AbstractGameKeep keep)
        {
            Zone zone = null;
            foreach (GameKeepComponent component in keep.KeepComponents)
            {
                if (component.CurrentZone != null)
                {
                    zone = component.CurrentZone;
                    break;
                }
            }

            if (zone == null || !TryGetMesh(zone, out DetourNavMesh mesh))
                return false;

            KeepWallTileStates states;
            lock (_navMeshesLock)
            {
                if (!_keepWallStates.TryGetValue(zone.ID, out states) || !states.ContainsAppearance(keep.KeepID))
                    return false;
            }

            // Levels 1..10 use the four client collision layouts. Higher levels
            // keep the highest baked layout until a later catalog adds more.
            int appearance = Math.Min(3, Math.Max(0, keep.Height));
            bool changed;
            lock (mesh.SyncRoot)
            {
                try
                {
                    changed = states.SetAppearance(keep.KeepID, appearance,
                        () => RefreshDoorClaims(zone, mesh));
                }
                catch (Exception ex)
                {
                    log.Error($"Keep appearance tile update failed (Zone: {zone.ID}, Keep: {keep.KeepID}, Appearance: {appearance})", ex);
                    return false;
                }
            }

            if (changed)
            {
                IncrementNavigationRevision(zone);
                log.Info($"Keep navigation appearance changed (Zone: {zone.ID}, Keep: {keep.KeepID}, Appearance: {appearance})");
            }
            return true;
        }

        public override long GetNavigationRevision(Zone zone)
        {
            if (!TryGetEntry(zone, out NavMeshEntry entry, out _))
                return 0;

            return Volatile.Read(ref entry.Revision);
        }

        private static void IncrementNavigationRevision(Zone zone)
        {
            if (TryGetEntry(zone, out NavMeshEntry entry, out _))
                Interlocked.Increment(ref entry.Revision);
        }

        private static bool TryGetWallStates(Zone zone, GameKeepComponent component, out KeepWallTileStates states)
        {
            lock (_navMeshesLock)
                return _keepWallStates.TryGetValue(zone.ID, out states) && states.Contains(component.Keep.KeepID, component.ID);
        }

        private static void RefreshDoorClaims(Zone zone, DetourNavMesh mesh)
        {
            // Tile replacement invalidates refs in those tiles. Re-query all
            // registered doors before releasing the mesh lock to gameplay queries.
            using DetourNavMeshQuery query = mesh.CreateQuery();
            lock (_doorPolyRefsLock)
            {
                EDtPolyFlags[] doorAreas = [EDtPolyFlags.Door | EDtPolyFlags.BlockingDoor, 0];
                ulong[] buffer = new ulong[128];
                var refreshed = new List<(GameDoorBase Door, ulong[] Refs)>();
                foreach (GameDoorBase door in _doorPolyRefs.Keys.ToArray())
                {
                    if (door.CurrentZone?.ID != zone.ID) continue;
                    int count = query.GetPolysInBox(new(door.X, door.Y, door.Z), new(128, 128, 32), doorAreas, buffer);
                    if (count == buffer.Length) throw new InvalidOperationException("Door claim truncated after tile replacement.");
                    ulong[] refs = buffer.AsSpan(0, count).ToArray();
                    if (!UpdateDoorFlags(mesh, refs, door)) throw new InvalidOperationException("Could not restore door flags after tile replacement.");
                    refreshed.Add((door, refs));
                }
                foreach (var (door, refs) in refreshed) _doorPolyRefs[door] = refs;
            }

            // Keep-wall polygon references are also invalidated by replacement.
            // Refresh them before the new mesh is released to gameplay queries.
            RefreshKeepWallClaims(zone, mesh);
        }

        private static void RefreshKeepWallClaims(Zone zone, DetourNavMesh mesh)
        {
            using DetourNavMeshQuery query = mesh.CreateQuery();
            lock (_keepWallPolyRefsLock)
            {
                ulong[] buffer = new ulong[128];
                foreach (GameKeepComponent component in _keepWallPolyRefs.Keys.ToArray())
                {
                    if (component.CurrentZone?.ID != zone.ID ||
                        !_keepWallClaims.TryGetValue((zone.ID, component.Keep.KeepID, component.ID), out KeepWallClaim claim))
                        continue;

                    int count = query.GetPolysInBox(claim.Center, claim.HalfExtents,
                        _keepWallClaimFilter, buffer);
                    if (count == buffer.Length)
                        throw new InvalidOperationException("Keep-wall claim truncated after tile replacement.");
                    _keepWallPolyRefs[component] = buffer.AsSpan(0, count).ToArray();
                }
            }
        }

        private static bool TryGetMesh(Zone zone, out DetourNavMesh mesh)
        {
            if (TryGetEntry(zone, out NavMeshEntry entry, out _))
            {
                mesh = entry.Mesh;
                return true;
            }

            mesh = null;
            return false;
        }

        /// <summary>
        /// The navmesh entry a zone uses, and the id it is stored under. Instance zones (e.g. Time Trials)
        /// get new ids but are copies of the zone they were made from, so they share its mesh.
        /// </summary>
        private static bool TryGetEntry(Zone zone, out NavMeshEntry entry, out ushort key)
        {
            entry = null;
            key = 0;
            if (zone == null)
                return false;

            Dictionary<ushort, NavMeshEntry> navMeshes = Volatile.Read(ref _navMeshes);
            if (navMeshes.TryGetValue(zone.ID, out entry))
            {
                key = zone.ID;
                return true;
            }

            if (zone.ZoneSkinID != zone.ID && navMeshes.TryGetValue(zone.ZoneSkinID, out entry))
            {
                key = zone.ZoneSkinID;
                return true;
            }

            return false;
        }

        private static bool TryGetQuery(Zone zone, out DetourNavMeshQuery query)
        {
            if (!TryGetEntry(zone, out NavMeshEntry entry, out ushort key))
            {
                query = null;
                return false;
            }

            DetourNavMesh mesh = entry.Mesh;
            if (!_navmeshQueries.Value.TryGetValue(key, out query) || !ReferenceEquals(query.Mesh, mesh))
            {
                query?.Dispose();
                query = mesh.CreateQuery();
                _navmeshQueries.Value[key] = query;
            }

            return true;
        }

        private static void ClearQueriesForZone(ushort zoneId)
        {
            // ThreadLocal: best-effort clear on the current thread only.
            if (_navmeshQueries.IsValueCreated && _navmeshQueries.Value.Remove(zoneId, out DetourNavMeshQuery query))
                query.Dispose();
        }

        public override PathfindingResult GetPathStraight(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters, Span<WrappedPathfindingNode> nodes)
        {
            if (!TryGetQuery(zone, out DetourNavMeshQuery query))
                return new(PathfindingStatus.NavmeshUnavailable, 0);

            Span<Vector3> positions = stackalloc Vector3[DetourNavMeshQuery.MAX_POLY];
            Span<EDtPolyFlags> flags = stackalloc EDtPolyFlags[DetourNavMeshQuery.MAX_POLY];

            PathQueryResult result = query.PathStraight(
                start, end, _defaultHalfExtents, filters,
                EDtStraightPathOptions.DT_STRAIGHTPATH_ALL_CROSSINGS,
                positions, flags);

            if (!result.Success)
                return new(PathfindingStatus.NoPathFound, 0);

            if (result.BufferTooSmall || nodes.Length < result.PointCount)
                return new(PathfindingStatus.BufferTooSmall, result.PointCount);

            for (int i = 0; i < result.PointCount; i++)
                nodes[i] = new(positions[i], flags[i]);

            PathfindingStatus pathfindingStatus = result.Partial ? PathfindingStatus.PartialPathFound : PathfindingStatus.PathFound;
            return new(pathfindingStatus, result.PointCount);
        }

        private static bool _connectivitySupported = true;
        public override bool TryGetConnectivityComponent(Zone zone, Vector3 position, out ulong component, out bool complete)
        {
            component = 0;
            complete = false;
            if (!_connectivitySupported || !TryGetQuery(zone, out DetourNavMeshQuery query))
                return false;
            try
            {
                return query.TryGetConnectivityComponent(position, _defaultHalfExtents, DefaultFilters, (ulong) GetNavigationRevision(zone), out component, out complete);
            }
            catch (EntryPointNotFoundException)
            {
                _connectivitySupported = false;
                return false;
            }
        }

        public override Vector3? GetMoveAlongSurface(Zone zone, Vector3 start, Vector3 end, EDtPolyFlags[] filters)
        {
            // Confusing name, see Detour docs for what it does.
            // Should not be used for pathfinding, only for small adjustments to positions.

            if (!TryGetQuery(zone, out DetourNavMeshQuery query))
                return null;

            return query.MoveAlongSurface(start, end, _defaultHalfExtents, filters);
        }

        public override Vector3? GetRandomPoint(Zone zone, Vector3 position, float radius, EDtPolyFlags[] filters)
        {
            if (!TryGetQuery(zone, out DetourNavMeshQuery query))
                return null;

            return query.FindRandomPointAroundCircle(position, radius, _defaultHalfExtents, filters);
        }

        public override Vector3? GetClosestPoint(Zone zone, Vector3 position, EDtPolyFlags[] filters)
        {
            if (!TryGetQuery(zone, out DetourNavMeshQuery query))
                return null;

            return query.FindClosestPoint(position, _defaultHalfExtents, filters);
        }

        public override Vector3? GetClosestPoint(Zone zone, Vector3 position, float xRange, float yRange, float zRange, EDtPolyFlags[] filters)
        {
            if (!TryGetQuery(zone, out DetourNavMeshQuery query))
                return null;

            return query.FindClosestPoint(position, new(xRange, yRange, zRange), filters);
        }

        public override Vector3? GetClosestPointInBounds(Zone zone, Vector3 origin, Vector3 minOffset, Vector3 maxOffset, EDtPolyFlags[] filters)
        {
            if (!TryGetQuery(zone, out DetourNavMeshQuery query))
                return null;

            return query.FindClosestPointInBounds(origin, minOffset, maxOffset, filters);
        }

        public override Vector3? GetRoofAbove(Zone zone, Vector3 position, float maxHeight, EDtPolyFlags[] filters)
        {
            const float RADIUS = 3f;

            return GetClosestPointInBounds(
                zone, position,
                new(-RADIUS, -RADIUS, 20f), // Slightly above current position to avoid getting the current floor.
                new(RADIUS, RADIUS, maxHeight),
                filters
            );
        }

        public override Vector3? GetHighestRoofAbove(Zone zone, Vector3 position, float maxHeight, EDtPolyFlags[] filters)
        {
            const float RADIUS = 3f;
            const float MIN_HEIGHT = 20f;
            if (maxHeight < MIN_HEIGHT || !TryGetQuery(zone, out DetourNavMeshQuery query))
                return null;

            float height = maxHeight - MIN_HEIGHT;
            return query.FindHighestPointInBox(
                new(position.X, position.Y, position.Z + MIN_HEIGHT + height * 0.5f),
                new(RADIUS, RADIUS, height * 0.5f),
                position,
                filters
            );
        }

        public override Vector3? GetFloorBeneath(Zone zone, Vector3 position, float maxDepth, EDtPolyFlags[] filters)
        {
            const float RADIUS = 3f;

            return GetClosestPointInBounds(
                zone, position,
                new(-RADIUS, -RADIUS, -maxDepth),
                new(RADIUS, RADIUS, 20f), // Slightly above current position to allow getting the current floor.
                filters
            );
        }

        public override bool TryGetSurfaceFlags(Zone zone, Vector3 position, out EDtPolyFlags flags)
        {
            flags = 0;
            if (!TryGetQuery(zone, out DetourNavMeshQuery query)
                || !query.TryGetPolyAt(position, RecastCoords.DefaultHalfExtents, _unrestrictedFilter, out ulong polyRef, out _))
                return false;

            Span<Vector3> vertices = stackalloc Vector3[12];
            return query.TryGetPolyVertices(polyRef, vertices, out _, out flags);
        }

        public override bool TrySnapToMesh(Zone zone, ref Vector3 position, float range)
        {
            Vector3? closestPoint = GetClosestPoint(
                zone,
                position,
                range,
                range,
                range,
                PathfindingProvider.Instance.DefaultFilters);

            if (!closestPoint.HasValue)
                return false;

            position = closestPoint.Value;
            return true;
        }

        public override bool HasLineOfSight(Zone zone, Vector3 position, Vector3 target, EDtPolyFlags[] filters)
        {
            if (!TryGetQuery(zone, out DetourNavMeshQuery query))
                return false;

            return query.HasLineOfSight(position, target, _defaultHalfExtents, filters);
        }

        private static ulong[] GetNearestPolys(Zone zone, Vector3 point, EDtPolyFlags[] filters, float xRange, float yRange, float zRange, int maxPolyCount)
        {
            if (!TryGetQuery(zone, out DetourNavMeshQuery query))
                return [];

            Span<ulong> polyRefs = stackalloc ulong[maxPolyCount];
            int count = query.GetPolysInBox(point, new(xRange, yRange, zRange), filters, polyRefs);

            if (count == 0)
                return [];

            // Buffer-too-small is not exposed as a separate code path here; the native call may still return success with a truncated set.
            if (count >= maxPolyCount && log.IsWarnEnabled)
                log.Warn($"{nameof(GetNearestPolys)} may have found more than {maxPolyCount} polygons near point {point} in zone {zone.ID}");

            return polyRefs[..count].ToArray();
        }

        public override bool HasNavmesh(Zone zone)
        {
            if (zone == null)
                return false;

            return TryGetEntry(zone, out _, out _);
        }

        public static void GetLoadedNavMeshStats(out int loadedCount, out long sourceBytes)
        {
            lock (_navMeshesLock)
            {
                loadedCount = Volatile.Read(ref _navMeshes).Count;
                sourceBytes = 0;

                foreach (long bytes in _navMeshSourceBytes.Values)
                    sourceBytes += bytes;
            }
        }

        public override bool IsAvailable => true;
    }
}
