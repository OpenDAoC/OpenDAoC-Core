using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>Authoritative 3D visibility. Queries never perform I/O or trust client flags.</summary>
    public static class ServerLineOfSight
    {
        private static readonly Logger log = LoggerManager.Create(typeof(ServerLineOfSight));
        private static AssetSnapshot _assets = new(new(), ServerLosModelHeights.Empty, ServerLosKeepCatalog.Empty);
        private sealed record AssetSnapshot(Dictionary<ushort, ZoneGeometry> Geometry, ServerLosModelHeights Heights, ServerLosKeepCatalog Keeps);

        public static int LoadedZoneCount => Volatile.Read(ref _assets).Geometry.Count;

        // Fallback for players and models without a known positive table height.
        internal const float LivingEyeHeight = 64;

        public static bool Init()
        {
            long started = Stopwatch.GetTimestamp();
            string directory = Environment.GetEnvironmentVariable("BLACKTHORN_LOS_DIRECTORY");
            if (string.IsNullOrWhiteSpace(directory))
                directory = Path.Combine(AppContext.BaseDirectory, "collision");
            try
            {
                if (Directory.Exists(directory))
                    LoadDirectory(directory);
                if (LoadedZoneCount == 0)
                    log.Warn($"No server LoS geometry in {directory}. Visibility checks fail closed until collision assets are installed.");
                else
                    log.Info($"Server LoS loaded collision geometry for {LoadedZoneCount} zones from {directory} in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms.");
                return true;
            }
            catch (Exception exception)
            {
                log.Error($"Cannot initialize server LoS geometry from {directory}", exception);
                return false;
            }
        }

        /// <summary>Cold startup/admin operation; publish only a completely validated snapshot.</summary>
        public static void LoadDirectory(string directory)
        {
            if (!Directory.Exists(directory))
                throw new DirectoryNotFoundException($"LoS asset directory does not exist: {directory}");
            Dictionary<ushort, ZoneGeometry> loaded = new();
            string[] paths = Directory.GetFiles(directory, "zone*.json");
            var zones = new (ushort Id, ZoneGeometry Geometry)[paths.Length];
            // Mesh parsing and hierarchy construction are independent per zone. Bound
            // the workers to avoid multiplying temporary mesh memory on large hosts.
            try
            {
                Parallel.For(0, paths.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8) }, index =>
                {
                    string path = paths[index];
                    Manifest manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path))
                        ?? throw new InvalidDataException($"Empty LoS manifest: {path}");
                    if (!manifest.Complete || manifest.Version != 1 || manifest.Coordinates != "recast-world-1/32")
                        throw new InvalidDataException($"Unsupported LoS manifest format: {path}");
                    LosCollisionMesh mesh = LoadMesh(directory, manifest.StaticMesh);
                    DoorManifest[] doors = manifest.Doors ?? [];
                    DoorGeometry[] dynamicDoors = new DoorGeometry[doors.Length];
                    HashSet<int> ids = new();
                    for (int i = 0; i < doors.Length; i++)
                    {
                        DoorManifest door = doors[i];
                        if (door.Id <= 0 || !ids.Add(door.Id))
                            throw new InvalidDataException($"Invalid/duplicate door ID in {path}");
                        dynamicDoors[i] = new(door.Id, LoadMesh(directory, door.ClosedMesh),
                            door.OpenMesh == null ? null : LoadMesh(directory, door.OpenMesh));
                    }
                    zones[index] = (manifest.ZoneId, new(mesh, dynamicDoors, manifest.Grounding == null ? null : LoadGrounding(directory, manifest.Grounding)));
                });
            }
            catch (AggregateException exception)
            {
                // Preserve the loader's existing failure types for callers and never
                // publish partial geometry after a worker fails validation.
                ExceptionDispatchInfo.Capture(exception.Flatten().InnerExceptions[0]).Throw();
            }
            foreach (var zone in zones)
                if (!loaded.TryAdd(zone.Id, zone.Geometry))
                    throw new InvalidDataException($"Duplicate LoS zone {zone.Id}");
            string heightPath = Path.Combine(directory, "model-heights.json");
            bool hasHeights = File.Exists(heightPath);
            ServerLosModelHeights heights = hasHeights
                ? ServerLosModelHeights.Load(heightPath) : ServerLosModelHeights.Empty;
            ServerLosKeepCatalog keeps = ServerLosKeepCatalog.LoadDirectory(directory);
            // Component placements are rebuilt on this cold path. A concurrent
            // query using the previous catalog fails closed during publication.
            ServerLosDynamicCoverage.PublishCatalog(keeps, (zone, x, y) =>
            {
                if (loaded.TryGetValue(zone.ID, out ZoneGeometry geometry) && geometry.Grounding != null)
                {
                    float floor = geometry.Grounding.TerrainFloor(x, y, float.NegativeInfinity, out _);
                    if (float.IsFinite(floor)) return floor;
                }
                // A component can occupy the neighboring zone while its keep
                // center (the native elevation anchor) lies across the boundary.
                foreach (Zone candidate in zone.ZoneRegion.Zones)
                {
                    if (!loaded.TryGetValue(candidate.ID, out geometry) || geometry.Grounding == null)
                        continue;
                    float floor = geometry.Grounding.TerrainFloor(x, y, float.NegativeInfinity, out _);
                    if (float.IsFinite(floor)) return floor;
                }
                return null;
            });
            Volatile.Write(ref _assets, new(loaded, heights, keeps));
            log.Info($"Server LoS loaded {keeps.SupportedTemplateCount} dynamic keep collision templates.");
            if (!hasHeights)
                log.Warn($"No LoS model-height asset at {heightPath}; NPC eyes fall back to 64 world units.");
        }

        private static LosCollisionMesh LoadMesh(string directory, string file)
        {
            // Asset manifests may reference only direct children, not arbitrary host files.
            if (string.IsNullOrWhiteSpace(file) || file != Path.GetFileName(file) ||
                file.Contains('/') || file.Contains('\\') || !file.EndsWith(".obj", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("LoS mesh must be a local .obj filename.");
            return LosCollisionMesh.Load(Path.Combine(directory, file));
        }

        public static bool HasLineOfSight(GameObject source, GameObject target)
        {
            if (source == null || target == null || source.CurrentRegion == null ||
                !ReferenceEquals(source.CurrentRegion, target.CurrentRegion) ||
                source.ObjectState != GameObject.eObjectState.Active || target.ObjectState != GameObject.eObjectState.Active)
                return false;
            if (ReferenceEquals(source, target))
                return true;
            AssetSnapshot snapshot = Volatile.Read(ref _assets);
            // A selected door or keep component is the surface being hit, so its own geometry doesn't block.
            GameObject ownGeometry = target is GameDoorBase or Keeps.GameKeepComponent ? target : null;
            return HasLineOfSight(source.CurrentRegion, EyePosition(source, snapshot), EyePosition(target, snapshot), snapshot, ownGeometry);
        }

        public static bool HasLineOfSight(GameLiving source, GroundTarget target)
        {
            if (source == null || target == null || !target.IsValid || source.CurrentRegion == null ||
                source.ObjectState != GameObject.eObjectState.Active)
                return false;
            // Raise the destination one world unit above the terrain surface.
            AssetSnapshot snapshot = Volatile.Read(ref _assets);
            return HasLineOfSight(source.CurrentRegion, EyePosition(source, snapshot), new(target.X, target.Y, target.Z + 1f), snapshot);
        }

        /// <summary>
        /// True when the server answers LoS for this pair. False when server LoS is turned off
        /// or the ray crosses a zone without collision assets; callers then use client LoS.
        /// </summary>
        public static bool IsAuthoritative(GameObject source, GameObject target)
        {
            if (!ServerProperties.Properties.SERVER_LOS_ENABLED || source == null || target == null)
                return false;
            // HasLineOfSight rejects these pairs without geometry.
            if (source.CurrentRegion == null || !ReferenceEquals(source.CurrentRegion, target.CurrentRegion) || ReferenceEquals(source, target))
                return true;
            AssetSnapshot snapshot = Volatile.Read(ref _assets);
            return IsCovered(source.CurrentRegion, EyePosition(source, snapshot), EyePosition(target, snapshot), snapshot.Geometry);
        }

        public static bool IsAuthoritative(GameLiving source, GroundTarget target)
        {
            if (!ServerProperties.Properties.SERVER_LOS_ENABLED || source == null || target == null || !target.IsValid)
                return false;
            if (source.CurrentRegion == null)
                return true;
            AssetSnapshot snapshot = Volatile.Read(ref _assets);
            return IsCovered(source.CurrentRegion, EyePosition(source, snapshot), new(target.X, target.Y, target.Z + 1f), snapshot.Geometry);
        }

        /// <summary>Server LoS where authoritative, otherwise the client's last report for the source's target.</summary>
        public static bool CanSeeTarget(GameLiving source, GameObject target) =>
            IsAuthoritative(source, target) ? HasLineOfSight(source, target) : source.TargetInView;

        public static bool HasZoneGeometry(Zone zone) => zone != null && Volatile.Read(ref _assets).Geometry.ContainsKey(zone.ID);

        private static bool IsCovered(Region region, Vector3 source, Vector3 target, Dictionary<ushort, ZoneGeometry> geometry)
        {
            if (region == null || !IsFinite(source) || !IsFinite(target) || !IsFinite(target - source))
                return true;
            List<Zone> zones = region.Zones;
            bool found = false;
            for (int i = 0; i < zones.Count; i++)
            {
                if (!ClipZone(zones[i], source, target, out float enter, out float exit) || (enter == exit && source != target))
                    continue;
                found = true;
                if (!geometry.ContainsKey(zones[i].ID))
                    return false;
            }
            return found && SpansWithoutGap(zones, source, target);
        }

        internal static Vector3 EyePosition(GameObject obj) => EyePosition(obj, Volatile.Read(ref _assets));

        private static Vector3 EyePosition(GameObject obj, AssetSnapshot snapshot)
        {
            float feet = obj.Z;
            if (obj is GameNPC npc)
            {
                Zone zone = npc.CurrentZone;
                if (zone != null && snapshot.Geometry.TryGetValue(zone.ID, out var geometry) && geometry.Grounding != null)
                {
                    feet = geometry.Grounding.TerrainFloor(npc.X, npc.Y, feet, out float water);
                    // Underwater state matters only when water would raise this
                    // endpoint above both its feet and the terrain floor.
                    if (water > feet && (npc.Model & 0x8000) == 0 && !npc.IsUnderwater)
                        feet = water;
                }
                return new(obj.X, obj.Y, feet + snapshot.Heights.VisualOffset(npc.Model) + snapshot.Heights.EyeHeight(npc.Model, npc.Size));
            }
            if (obj is GamePlayer player && player.movementComponent != null &&
                player.movementComponent.TryGetPrecisePosition(out Vector3 precise))
                return new(precise.X, precise.Y, precise.Z + LivingEyeHeight);
            return new(obj.X, obj.Y, feet + (obj is GameLiving ? LivingEyeHeight : 0));
        }

        private static ServerLosGrounding LoadGrounding(string directory, string file)
        {
            if (string.IsNullOrWhiteSpace(file) || file != Path.GetFileName(file) || file.Contains('/') ||
                file.Contains('\\') || !file.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("LoS grounding must be a local .json filename.");
            return ServerLosGrounding.Load(Path.Combine(directory, file));
        }

        internal static Vector3 ToMesh(Vector3 position) => new(position.X / 32, position.Z / 32, position.Y / 32);

        public static bool HasLineOfSight(Region region, Vector3 source, Vector3 target) =>
            HasLineOfSight(region, source, target, Volatile.Read(ref _assets));

        private static bool HasLineOfSight(Region region, Vector3 source, Vector3 target, AssetSnapshot assets, GameObject ownGeometry = null)
        {
            if (region == null || !IsFinite(source) || !IsFinite(target) || !IsFinite(target - source))
                return false;

            Dictionary<ushort, ZoneGeometry> snapshot = assets.Geometry;
            Vector3 start = ToMesh(source);
            Vector3 end = ToMesh(target);
            List<Zone> zones = region.Zones;
            bool found = false;
            bool fullCoverage = false;
            // Check every crossed zone, including intermediate zones, not just endpoints.
            for (int i = 0; i < zones.Count; i++)
            {
                Zone zone = zones[i];
                if (!ClipZone(zone, source, target, out float enter, out float exit) ||
                    (enter == exit && source != target))
                    continue;
                found = true;
                fullCoverage |= enter == 0 && exit == 1;
                if (!snapshot.TryGetValue(zone.ID, out ZoneGeometry geometry) ||
                    geometry.Intersects(region, start, end, ownGeometry as GameDoorBase))
                    return false;
            }
            if (!found)
                return false;
            // Keep pieces can protrude beyond their origin zone. Test the
            // region's dynamic components once, independently of zone clipping.
            if (ServerLosDynamicCoverage.BlocksOrUnsupported(region, source, target, assets.Keeps, ownGeometry))
                return false;
            // A containing zone already proves continuous coverage. Still check
            // every overlapping zone above before skipping the gap-search pass.
            if (fullCoverage)
                return true;

            return SpansWithoutGap(zones, source, target);
        }

        private static bool SpansWithoutGap(List<Zone> zones, Vector3 source, Vector3 target)
        {
            // A ray through an uncovered gap is unknown, even if both endpoints are loaded.
            float covered = 0;
            for (int pass = 0; pass <= zones.Count; pass++)
            {
                float extended = covered;
                for (int i = 0; i < zones.Count; i++)
                    if (ClipZone(zones[i], source, target, out float enter, out float exit) && enter <= covered)
                        extended = MathF.Max(extended, exit);
                if (extended >= 1)
                    return true;
                if (extended <= covered)
                    return false;
                covered = extended;
            }
            return false;
        }

        private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

        internal static bool ClipZone(Zone zone, Vector3 source, Vector3 target, out float enter, out float exit)
        {
            enter = 0;
            exit = 1;
            return ClipAxis(source.X, target.X - source.X, zone.XOffset, (float)zone.XOffset + zone.Width, ref enter, ref exit) &&
                ClipAxis(source.Y, target.Y - source.Y, zone.YOffset, (float)zone.YOffset + zone.Height, ref enter, ref exit);
        }

        private static bool ClipAxis(float origin, float direction, float min, float max, ref float enter, ref float exit)
        {
            if (direction == 0)
                return origin >= min && origin <= max;
            float a = (min - origin) / direction;
            float b = (max - origin) / direction;
            if (a > b)
                (a, b) = (b, a);
            enter = MathF.Max(enter, a);
            exit = MathF.Min(exit, b);
            return enter <= exit;
        }

        private sealed record ZoneGeometry(LosCollisionMesh StaticMesh, DoorGeometry[] Doors, ServerLosGrounding Grounding)
        {
            public bool Intersects(Region region, Vector3 start, Vector3 end, GameDoorBase targetDoor)
            {
                // The provider has already checked finite world endpoints and
                // direction. Reuse their mesh-space direction for every door.
                Vector3 direction = end - start;
                if (StaticMesh.IntersectsValidated(start, end, direction))
                    return true;
                for (int i = 0; i < Doors.Length; i++)
                {
                    DoorGeometry shape = Doors[i];
                    // Neither state can block a ray outside both meshes; skip the live door lookup.
                    if (!shape.ClosedMesh.MayIntersect(start, end) && (shape.OpenMesh == null || !shape.OpenMesh.MayIntersect(start, end)))
                        continue;
                    GameDoorBase door = DoorMgr.GetDoorByID(shape.Id);
                    // The selected door is the surface being attacked. Other panels
                    // and the surrounding static geometry still occlude the ray.
                    if (targetDoor != null && ReferenceEquals(door, targetDoor))
                        continue;
                    // A missing or wrong-instance runtime door cannot prove an opening.
                    bool open = door != null && ReferenceEquals(door.CurrentRegion, region) &&
                        door.ObjectState == GameObject.eObjectState.Active && door.State == eDoorState.Open;
                    LosCollisionMesh mesh = open ? shape.OpenMesh : shape.ClosedMesh;
                    if (mesh != null && mesh.IntersectsValidated(start, end, direction))
                        return true;
                }
                return false;
            }
        }

        private sealed record DoorGeometry(int Id, LosCollisionMesh ClosedMesh, LosCollisionMesh OpenMesh);

        public sealed class Manifest
        {
            public bool Complete { get; set; }
            public int Version { get; set; }
            public string Coordinates { get; set; }
            public ushort ZoneId { get; set; }
            public string StaticMesh { get; set; }
            public string Grounding { get; set; }
            public DoorManifest[] Doors { get; set; }
        }

        public sealed class DoorManifest
        {
            public int Id { get; set; }
            public string ClosedMesh { get; set; }
            public string OpenMesh { get; set; }
        }
    }
}
