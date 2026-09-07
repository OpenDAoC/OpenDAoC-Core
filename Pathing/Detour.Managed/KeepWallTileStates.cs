using System.Text.Json;

namespace OpenDAoC.Pathing;

/// <summary>Prebaked, independently selectable wall states for affected Detour tiles.</summary>
public sealed class KeepWallTileStates
{
    public sealed record Wall(int Keep, int Component);
    public sealed record Tile(int X, int Y, int Layer, Wall[] Walls, byte[][] Variants);
    public sealed record Catalog(int Version, string NavSha256, Tile[] Tiles);

    private readonly DetourNavMesh _mesh;
    private readonly Tile[] _tiles;
    private readonly HashSet<Wall> _breached = new();
    private readonly HashSet<Wall> _walls;
    private readonly int[] _active;

    private KeepWallTileStates(DetourNavMesh mesh, Catalog catalog)
    {
        _mesh = mesh;
        _tiles = catalog.Tiles;
        _walls = _tiles.SelectMany(t => t.Walls).ToHashSet();
        _active = Enumerable.Repeat(-1, _tiles.Length).ToArray();
    }

    public static KeepWallTileStates Load(DetourNavMesh mesh, string navPath)
    {
        var (json, navHash) = KeepWallStateArchive.Read(navPath);
        Catalog catalog = JsonSerializer.Deserialize<Catalog>(json)
            ?? throw new InvalidDataException($"Empty keep-state catalog: {navPath}");
        if (catalog.Version != 1 || !string.Equals(navHash,
                catalog.NavSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Keep-state catalog does not match this navmesh. Deploy the pair together.");
        var coordinates = new HashSet<(int, int, int)>();
        foreach (Tile tile in catalog.Tiles)
        {
            if (!coordinates.Add((tile.X, tile.Y, tile.Layer)) || tile.Walls.Length is < 1 or > 8 ||
                tile.Walls.Distinct().Count() != tile.Walls.Length || tile.Variants.Length != 1 << tile.Walls.Length)
                throw new InvalidDataException("Invalid or incomplete keep-state tile combinations.");
            foreach (byte[] data in tile.Variants)
                if (data == null || (data.Length != 0 && (data.Length < 100 ||
                    BitConverter.ToInt32(data, 8) != tile.X || BitConverter.ToInt32(data, 12) != tile.Y ||
                    BitConverter.ToInt32(data, 16) != tile.Layer)))
                    throw new InvalidDataException("Keep-state tile coordinates do not match its catalog entry.");
        }
        return new(mesh, catalog);
    }

    public bool Contains(int keep, int component) => _walls.Contains(new(keep, component));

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

    public bool InitializeIntact()
    {
        lock (_mesh.SyncRoot) return Apply();
    }

    private bool Apply(Action? refreshClaims = null)
    {
        using var records = new MemoryStream();
        using var writer = new BinaryWriter(records);
        var pending = new List<(int Tile, int Mask)>();
        for (int i = 0; i < _tiles.Length; i++)
        {
            Tile tile = _tiles[i];
            int mask = 0;
            for (int bit = 0; bit < tile.Walls.Length; bit++)
                if (_breached.Contains(tile.Walls[bit])) mask |= 1 << bit;
            if (_active[i] == mask) continue;
            byte[] data = tile.Variants[mask];
            writer.Write(tile.X); writer.Write(tile.Y); writer.Write(tile.Layer);
            writer.Write(data.Length); writer.Write(data);
            pending.Add((i, mask));
        }
        if (pending.Count == 0) return false;
        _mesh.ReplaceTiles(records.GetBuffer().AsSpan(0, checked((int)records.Length)), refreshClaims);
        foreach (var (tile, mask) in pending) _active[tile] = mask;
        return true;
    }
}