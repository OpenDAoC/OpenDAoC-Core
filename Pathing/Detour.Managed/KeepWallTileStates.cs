using System.Text.Json;

namespace OpenDAoC.Pathing;

/// <summary>
/// Prebaked, independently selectable keep appearance and wall-state variants
/// for affected Detour tiles.
/// </summary>
public sealed class KeepWallTileStates
{
    public sealed record Wall(int Keep, int Component);
    public sealed record Tile(int X, int Y, int Layer, int[] Keeps, Wall[] Walls, byte[][] Variants);
    public sealed record Catalog(int Version, string NavSha256, int AppearanceCount, int DefaultAppearance, Tile[] Tiles);

    private sealed record LegacyTile(int X, int Y, int Layer, Wall[] Walls, byte[][] Variants);
    private sealed record LegacyCatalog(int Version, string NavSha256, LegacyTile[] Tiles);

    private readonly DetourNavMesh _mesh;
    private readonly Tile[] _tiles;
    private readonly HashSet<Wall> _breached = new();
    private readonly HashSet<Wall> _walls;
    private readonly HashSet<int> _keeps;
    private readonly Dictionary<int, int> _appearances = new();
    private readonly int _appearanceCount;
    private readonly int _defaultAppearance;
    private readonly int[] _active;

    private KeepWallTileStates(DetourNavMesh mesh, Tile[] tiles, int appearanceCount, int defaultAppearance)
    {
        _mesh = mesh;
        _tiles = tiles;
        _appearanceCount = appearanceCount;
        _defaultAppearance = defaultAppearance;
        _walls = _tiles.SelectMany(tile => tile.Walls).ToHashSet();
        _keeps = _tiles.SelectMany(tile => tile.Keeps).ToHashSet();
        _active = Enumerable.Repeat(-1, _tiles.Length).ToArray();
    }

    public static KeepWallTileStates Load(DetourNavMesh mesh, string navPath)
    {
        var (json, navHash) = KeepWallStateArchive.Read(navPath);
        using JsonDocument document = JsonDocument.Parse(json);
        int version = document.RootElement.GetProperty("Version").GetInt32();

        if (version == 1)
        {
            LegacyCatalog legacy = JsonSerializer.Deserialize<LegacyCatalog>(json)
                ?? throw new InvalidDataException($"Empty keep-state catalog: {navPath}");
            if (!string.Equals(navHash, legacy.NavSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Keep-state catalog does not match this navmesh. Deploy the pair together.");

            var tiles = legacy.Tiles.Select(tile => new Tile(tile.X, tile.Y, tile.Layer, [], tile.Walls, tile.Variants)).ToArray();
            ValidateTiles(tiles, 1, 0);
            return new(mesh, tiles, 1, 0);
        }

        if (version != 2)
            throw new InvalidDataException($"Unsupported keep-state catalog version {version}.");

        Catalog catalog = JsonSerializer.Deserialize<Catalog>(json)
            ?? throw new InvalidDataException($"Empty keep-state catalog: {navPath}");
        if (!string.Equals(navHash, catalog.NavSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Keep-state catalog does not match this navmesh. Deploy the pair together.");
        ValidateTiles(catalog.Tiles, catalog.AppearanceCount, catalog.DefaultAppearance);
        return new(mesh, catalog.Tiles, catalog.AppearanceCount, catalog.DefaultAppearance);
    }

    public bool Contains(int keep, int component) => _walls.Contains(new(keep, component));

    public bool ContainsAppearance(int keep) => _keeps.Contains(keep);

    public bool SetAppearance(int keep, int appearance, Action? refreshClaims = null)
    {
        if (_appearanceCount <= 1 || appearance < 0 || appearance >= _appearanceCount)
            return false;

        lock (_mesh.SyncRoot)
        {
            if (!_keeps.Contains(keep)) return false;
            int previous = _appearances.GetValueOrDefault(keep, _defaultAppearance);
            if (previous == appearance) return false;
            _appearances[keep] = appearance;
            try { return Apply(refreshClaims); }
            catch
            {
                if (previous == _defaultAppearance) _appearances.Remove(keep);
                else _appearances[keep] = previous;
                throw;
            }
        }
    }

    public bool InitializeIntact()
    {
        lock (_mesh.SyncRoot)
        {
            _appearances.Clear();
            _breached.Clear();
            return Apply();
        }
    }

    private static void ValidateTiles(Tile[] tiles, int appearanceCount, int defaultAppearance)
    {
        if (appearanceCount is < 1 or > 8 || defaultAppearance < 0 || defaultAppearance >= appearanceCount)
            throw new InvalidDataException("Invalid keep appearance state definition.");

        var coordinates = new HashSet<(int, int, int)>();
        foreach (Tile tile in tiles)
        {
            if (!coordinates.Add((tile.X, tile.Y, tile.Layer)) || tile.Keeps == null || tile.Walls == null ||
                tile.Keeps.Distinct().Count() != tile.Keeps.Length ||
                tile.Walls.Length > 8 || tile.Walls.Distinct().Count() != tile.Walls.Length)
                throw new InvalidDataException("Invalid keep-state tile owners.");

            int combinations = 1;
            for (int i = 0; i < tile.Keeps.Length; i++)
                combinations = checked(combinations * appearanceCount);
            combinations = checked(combinations * (1 << tile.Walls.Length));
            if (tile.Keeps.Length == 0 && tile.Walls.Length == 0 || tile.Variants == null || tile.Variants.Length != combinations)
                throw new InvalidDataException("Invalid or incomplete keep-state tile combinations.");

            foreach (byte[] data in tile.Variants)
            {
                if (data == null || (data.Length != 0 && (data.Length < 100 ||
                    BitConverter.ToInt32(data, 8) != tile.X ||
                    BitConverter.ToInt32(data, 12) != tile.Y ||
                    BitConverter.ToInt32(data, 16) != tile.Layer)))
                    throw new InvalidDataException("Keep-state tile coordinates do not match its catalog entry.");
            }
        }
    }

    /// <summary>Optionally refresh runtime polygon claims before committing the new mesh.</summary>
    public bool SetState(int keep, int component, bool breached, Action? refreshClaims = null)
    {
        lock (_mesh.SyncRoot)
        {
            Wall wall = new(keep, component);
            if (!_walls.Contains(wall)) return false;
            bool previous = _breached.Contains(wall);
            if (breached) _breached.Add(wall); else _breached.Remove(wall);
            try { return Apply(refreshClaims); }
            catch
            {
                if (previous) _breached.Add(wall); else _breached.Remove(wall);
                throw;
            }
        }
    }

    private bool Apply(Action? refreshClaims = null)
    {
        using var records = new MemoryStream();
        using var writer = new BinaryWriter(records);
        var pending = new List<(int Tile, int Variant)>();
        for (int i = 0; i < _tiles.Length; i++)
        {
            Tile tile = _tiles[i];
            int variant = 0;
            int multiplier = 1;
            foreach (int keep in tile.Keeps)
            {
                variant += _appearances.GetValueOrDefault(keep, _defaultAppearance) * multiplier;
                multiplier = checked(multiplier * _appearanceCount);
            }

            for (int bit = 0; bit < tile.Walls.Length; bit++)
            {
                if (_breached.Contains(tile.Walls[bit]))
                    variant += multiplier;
                multiplier <<= 1;
            }

            if (_active[i] == variant) continue;
            byte[] data = tile.Variants[variant];
            writer.Write(tile.X); writer.Write(tile.Y); writer.Write(tile.Layer);
            writer.Write(data.Length); writer.Write(data);
            pending.Add((i, variant));
        }

        if (pending.Count == 0) return false;
        _mesh.ReplaceTiles(records.GetBuffer().AsSpan(0, checked((int)records.Length)), refreshClaims);
        foreach (var (tile, variant) in pending) _active[tile] = variant;
        return true;
    }
}