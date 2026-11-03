using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using DOL.GS.Keeps;

namespace DOL.GS;

/// <summary>World-lifecycle snapshots of dynamic keep geometry; queries never load assets.</summary>
public static class ServerLosDynamicCoverage
{
    private static readonly Lock Sync = new();
    private static readonly Dictionary<GameObject, Zone> Components = new(ReferenceEqualityComparer.Instance);
    private static Snapshot _snapshot = new(ServerLosKeepCatalog.Empty, new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance));
    private static Func<Zone, int, int, float?> _terrain;

    // Compatibility diagnostic: a registration is no longer blanket-unsupported once its current template is represented.
    public static bool IsUnsupported(Zone zone)
    {
        if (zone == null) return false;
        Snapshot snapshot = Volatile.Read(ref _snapshot);
        if (!snapshot.Zones.TryGetValue(zone, out Entry[] entries)) return false;
        foreach (Entry entry in entries)
            if (!entry.TryTemplate(snapshot.Catalog, out _, out _, out _)) return true;
        return false;
    }

    internal static void PublishCatalog(ServerLosKeepCatalog catalog, Func<Zone, int, int, float?> terrain)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        lock (Sync)
        {
            _terrain = terrain;
            Publish(catalog);
        }
    }

    public static void Register(GameObject component, Zone zone)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(zone);
        lock (Sync)
        {
            // The client's component packet handler ignores slots outside 0..31.
            if (component is GameKeepComponent keepComponent && (uint)keepComponent.ID >= 32)
            {
                if (Components.Remove(component)) Publish(_snapshot.Catalog);
                return;
            }
            if (Components.TryGetValue(component, out Zone previous) && ReferenceEquals(previous, zone)) return;
            Components[component] = zone;
            Publish(_snapshot.Catalog);
        }
    }

    public static void Unregister(GameObject component)
    {
        ArgumentNullException.ThrowIfNull(component);
        lock (Sync)
            if (Components.Remove(component)) Publish(_snapshot.Catalog);
    }

    /// <summary>Called once per region ray, so geometry protruding across a zone boundary is not missed.</summary>
    /// <param name="ownGeometry">Target keep door or component; its own geometry is skipped.</param>
    internal static bool BlocksOrUnsupported(Region region, Vector3 source, Vector3 target, ServerLosKeepCatalog catalog, GameObject ownGeometry = null)
    {
        Snapshot snapshot = Volatile.Read(ref _snapshot);
        if (region == null || !Finite(source) || !Finite(target)) return true;
        if (!snapshot.Regions.TryGetValue(region, out Group[] groups)) return false;
        Vector3 rayMin = Vector3.Min(source, target), rayMax = Vector3.Max(source, target);
        bool published = ReferenceEquals(snapshot.Catalog, catalog);
        foreach (Group group in groups)
        {
            // Outside its conservative world box an entry can block only by
            // failing closed, and that claim is limited to its own zone.
            bool clipsZone = ServerLineOfSight.ClipZone(group.Zone, source, target, out _, out _);
            if (!clipsZone && !group.Box.Overlaps(rayMin, rayMax)) continue;
            foreach (Entry entry in group.Entries)
            {
                if (ownGeometry != null && ReferenceEquals(entry.Component, ownGeometry)) continue;
                if (!clipsZone && !entry.Box.Overlaps(rayMin, rayMax)) continue;
                // While the skin is unchanged, any template TryTemplate can pick lies in
                // SkinBounds; the slab test is monotone, so missing it misses the template.
                if (published && !entry.SkinBounds.Intersects(entry.Local(source), entry.Local(target)) &&
                    entry.SkinUnchanged() && (!clipsZone || entry.TemplateCertain()))
                    continue;
                if (Blocks(entry, region, source, target, catalog, snapshot.Catalog, ownGeometry)) return true;
            }
        }
        return false;
    }

    private static bool Blocks(Entry entry, Region region, Vector3 source, Vector3 target, ServerLosKeepCatalog catalog, ServerLosKeepCatalog published, GameObject ownGeometry)
    {
        if (!ReferenceEquals(published, catalog) || !entry.TryTemplate(catalog, out var template, out bool destroyed, out bool climbing))
        {
            // Retain the old fail-closed coverage claim for unavailable component assets.
            return ServerLineOfSight.ClipZone(entry.Zone, source, target, out _, out _);
        }
        Vector3 start = entry.Local(source), end = entry.Local(target);
        if (!template.Bounds.Intersects(start, end)) return false;
        var mesh = destroyed ? template.Destroyed : template.Intact;
        if (mesh?.Intersects(start, end) == true) return true;
        if (climbing)
        {
            if (!template.ClimbSupported) return true;
            if (template.Climb?.Intersects(start, end) == true) return true;
        }
        foreach (ServerLosKeepCatalog.Door door in template.Doors)
        {
            if (destroyed ? !door.DestroyedPresent : !door.IntactPresent) continue;
            // A missing swept envelope cannot establish that a moving/open panel misses this component ray.
            var envelope = door.Swept.IsEmpty ? template.Bounds : door.Swept;
            if (!envelope.Intersects(start, end)) continue;
            long id = entry.DoorBase + door.Number;
            if (id <= 0 || id > int.MaxValue) return true;
            GameDoorBase liveDoor = DoorMgr.GetDoorByID((int)id);
            if (liveDoor is not GameKeepDoor keepDoor || liveDoor.ObjectState != GameObject.eObjectState.Active || !ReferenceEquals(keepDoor.Component, entry.Component) ||
                !ReferenceEquals(liveDoor.CurrentRegion, region)) return true;
            if (ReferenceEquals(liveDoor, ownGeometry)) continue;
            long changedAt = liveDoor.CollisionStateChangedAt;
            eDoorState state = liveDoor.State;
            if (changedAt != liveDoor.CollisionStateChangedAt || Environment.TickCount64 - changedAt < 2000) return true;
            if (state == eDoorState.Open)
            {
                if (!door.OpenSupported) return true;
                if (door.Open.Intersects(start, end)) return true;
            }
            else if (state == eDoorState.Closed)
            {
                if (door.Closed.Intersects(start, end)) return true;
            }
            else return true;
        }
        return false;
    }

    private static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static void Publish(ServerLosKeepCatalog catalog)
    {
        var zones = new Dictionary<Zone, List<Entry>>(ReferenceEqualityComparer.Instance);
        var regions = new Dictionary<Region, List<Group>>(ReferenceEqualityComparer.Instance);
        foreach (var pair in Components)
        {
            Entry entry = new(pair.Key, pair.Value, _terrain, catalog);
            if (!zones.TryGetValue(pair.Value, out var zoneEntries)) zones.Add(pair.Value, zoneEntries = new());
            zoneEntries.Add(entry);
        }
        var zoneSnapshot = new Dictionary<Zone, Entry[]>(zones.Count, ReferenceEqualityComparer.Instance);
        foreach (var pair in zones)
        {
            Entry[] entries = pair.Value.ToArray();
            zoneSnapshot.Add(pair.Key, entries);
            if (pair.Key.ZoneRegion is not Region region) continue;
            WorldBox box = WorldBox.Empty;
            foreach (Entry entry in entries) box = box.Include(entry.Box);
            if (!regions.TryGetValue(region, out var regionGroups)) regions.Add(region, regionGroups = new());
            regionGroups.Add(new(pair.Key, entries, box));
        }
        var regionSnapshot = new Dictionary<Region, Group[]>(regions.Count, ReferenceEqualityComparer.Instance);
        foreach (var pair in regions) regionSnapshot.Add(pair.Key, pair.Value.ToArray());
        Volatile.Write(ref _snapshot, new(catalog, zoneSnapshot, regionSnapshot));
    }

    private sealed record Snapshot(ServerLosKeepCatalog Catalog, Dictionary<Zone, Entry[]> Zones, Dictionary<Region, Group[]> Regions);
    private sealed record Group(Zone Zone, Entry[] Entries, WorldBox Box);

    /// <summary>Axis-aligned world box; empty boxes overlap nothing.</summary>
    private readonly record struct WorldBox(Vector3 Min, Vector3 Max)
    {
        internal static WorldBox Empty => new(new(float.PositiveInfinity), new(float.NegativeInfinity));
        internal WorldBox Include(WorldBox other) => new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));
        internal bool Overlaps(Vector3 min, Vector3 max) =>
            min.X <= Max.X && max.X >= Min.X && min.Y <= Max.Y && max.Y >= Min.Y && min.Z <= Max.Z && max.Z >= Min.Z;
    }
    private sealed class Entry
    {
        internal readonly Zone Zone;
        internal readonly GameKeepComponent Component;
        internal readonly long DoorBase;
        private readonly AbstractGameKeep _keep;
        private readonly bool _valid;
        private readonly int _keepX, _keepY, _keepHeading, _x, _y, _heading, _objectX, _objectY, _objectZ, _componentId, _keepId;
        private readonly float _worldX, _worldY, _ground, _cos, _sin;
        // World box holding every catalog template at this placement, padded far
        // beyond float rounding in Local(). Empty while no template can apply.
        internal readonly WorldBox Box = WorldBox.Empty;
        // Local union of the supported _skin templates at every height.
        internal readonly ServerLosKeepCatalog.Bounds SkinBounds = ServerLosKeepCatalog.Bounds.Empty;
        // Heights 0..4 whose template for _skin is supported, climbing included.
        private readonly int _skin, _certainHeights;

        internal Entry(GameObject component, Zone zone, Func<Zone, int, int, float?> terrain, ServerLosKeepCatalog catalog)
        {
            Zone = zone;
            Component = component as GameKeepComponent;
            _keep = Component?.Keep;
            if (_keep?.DBKeep == null || !ReferenceEquals(Component.CurrentRegion, zone.ZoneRegion) ||
                !ReferenceEquals(_keep.CurrentRegion, zone.ZoneRegion)) return;
            _keepX = _keep.X; _keepY = _keep.Y; _keepHeading = _keep.Heading;
            _x = Component.ComponentX; _y = Component.ComponentY; _heading = Component.ComponentHeading;
            _objectX = Component.X; _objectY = Component.Y; _objectZ = Component.Z; _componentId = Component.ID; _keepId = _keep.KeepID;
            if (_heading < 0 || _heading > 3) return;
            Zone centerZone = zone.ZoneRegion.GetZone(_keepX, _keepY);
            if (centerZone == null || terrain == null) return;
            float? ground = terrain(centerZone, _keepX, _keepY);
            if (!ground.HasValue || !float.IsFinite(ground.Value) || ground.Value < 0 || ground.Value > 65535) return;
            _ground = (int)ground.Value;
            double angle = _keepHeading * (Math.PI / 180), c = Math.Cos(angle), s = Math.Sin(angle);
            int gridX = unchecked((sbyte)_x), gridY = unchecked((sbyte)_y);
            _worldX = (float)(_keepX + gridX * 150 * c + gridY * 150 * s);
            _worldY = (float)(_keepY + gridX * 150 * s - gridY * 150 * c);
            double orientation = (_keepHeading + _heading * 90) * (Math.PI / 180);
            _cos = (float)Math.Cos(orientation); _sin = (float)Math.Sin(orientation);
            int owner = _keep.KeepID, towerIndex = 0;
            if (_keep is GameKeepTower tower)
            {
                owner = tower.Keep?.KeepID ?? tower.OwnerKeepID;
                towerIndex = tower.KeepID >> 8;
            }
            DoorBase = 700000000L + owner * 100000L + towerIndex * 10000L + Component.ID * 100L;
            _valid = true;
            _skin = Component.Skin;
            for (int height = 0; height <= 4; height++)
            {
                if (!catalog.TryGet(_skin, height, out var template) || !template.Supported) continue;
                SkinBounds = SkinBounds.Include(template.Bounds);
                if (template.ClimbSupported) _certainHeights |= 1 << height;
            }
            Box = World(catalog.Extent);
        }

        /// <summary>Padded world AABB of a local box; inverts Local() (its rotation is its own inverse).</summary>
        private WorldBox World(ServerLosKeepCatalog.Bounds local)
        {
            if (local.IsEmpty) return WorldBox.Empty;
            const double padding = 64;
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            foreach (float x in (ReadOnlySpan<float>)[local.Min.X, local.Max.X])
                foreach (float z in (ReadOnlySpan<float>)[local.Min.Z, local.Max.Z])
                {
                    double worldX = _worldX + 32d * ((double)_cos * x + (double)_sin * z);
                    double worldY = _worldY + 32d * ((double)_sin * x - (double)_cos * z);
                    minX = Math.Min(minX, worldX); maxX = Math.Max(maxX, worldX);
                    minY = Math.Min(minY, worldY); maxY = Math.Max(maxY, worldY);
                }
            return new(new((float)(minX - padding), (float)(minY - padding), (float)(_ground + local.Min.Y * 32d - padding)),
                new((float)(maxX + padding), (float)(maxY + padding), (float)(_ground + local.Max.Y * 32d + padding)));
        }

        internal bool TryTemplate(ServerLosKeepCatalog catalog, out ServerLosKeepCatalog.Template template, out bool destroyed, out bool climbing)
        {
            template = null; destroyed = climbing = false;
            if (!PlacementMatches()) return false;
            bool tower = _keep is GameKeepTower;
            // Mirror the sent packet flags without calling Status (its getter can repair razed state).
            bool razed = Component.IsRaized && (!tower || Component.HealthPercent < 25);
            int status = tower ? razed ? 2 : Component.HealthPercent < 35 ? 1 : 0 : Component.IsAlive ? 0 : 1;
            int flags = status | (razed ? 4 : 0);
            if (flags == 0 && Component.Climbing) flags = 2;
            int height = (flags & 4) != 0 ? 4 : Math.Min(4, Component.Height);
            destroyed = (flags & 1) != 0;
            climbing = (flags & 2) != 0;
            return catalog.TryGet(Component.Skin, height, out template) && template.Supported && (!climbing || template.ClimbSupported);
        }

        /// <summary>
        /// True only when <see cref="TryTemplate"/> with the published catalog must succeed:
        /// both heights it can pick (razed forces 4) are supported whatever the status flags.
        /// </summary>
        internal bool TemplateCertain()
        {
            if ((_certainHeights & (1 << 4)) == 0 || !PlacementMatches() || Component.Skin != _skin) return false;
            int height = Math.Min(4, Component.Height);
            return height >= 0 && (_certainHeights & (1 << height)) != 0;
        }

        internal bool SkinUnchanged() => _valid && Component.Skin == _skin;

        private bool PlacementMatches() =>
            _valid && ReferenceEquals(Component.Keep, _keep) && ReferenceEquals(Component.CurrentRegion, Zone.ZoneRegion) &&
            ReferenceEquals(_keep.CurrentRegion, Zone.ZoneRegion) && _keep.X == _keepX && _keep.Y == _keepY && _keep.Heading == _keepHeading &&
            Component.ComponentX == _x && Component.ComponentY == _y && Component.ComponentHeading == _heading &&
            Component.X == _objectX && Component.Y == _objectY && Component.Z == _objectZ && Component.ID == _componentId && _keep.KeepID == _keepId;

        internal Vector3 Local(Vector3 world)
        {
            float dx = world.X - _worldX, dy = world.Y - _worldY;
            return new((_cos * dx + _sin * dy) / 32, (world.Z - _ground) / 32, (_sin * dx - _cos * dy) / 32);
        }
    }
}
