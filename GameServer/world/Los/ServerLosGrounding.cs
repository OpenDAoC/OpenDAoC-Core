using System;
using System.IO;
using System.Text.Json;

namespace DOL.GS;

/// <summary>Immutable outdoor floor data. No I/O or allocations in endpoint queries.</summary>
internal sealed class ServerLosGrounding
{
    private readonly int _x, _y;
    private readonly int[] _heights;
    private readonly int[] _waterHeights;

    private ServerLosGrounding(Data data)
    {
        if (data.Version != 1 || data.Heights == null || data.Heights.Length != 256 * 256 ||
            data.OriginX < 0 || data.OriginY < 0 || data.OriginX > int.MaxValue - 65536 || data.OriginY > int.MaxValue - 65536)
            throw new InvalidDataException("Invalid outdoor LoS floor grid.");
        foreach (int height in data.Heights)
            if (height < 0 || height > 65535) throw new InvalidDataException("Invalid LoS terrain height.");
        _x = data.OriginX; _y = data.OriginY; _heights = data.Heights;
        if (data.WaterHeights == null || data.WaterHeights.Length != 256 * 256)
            throw new InvalidDataException("Invalid LoS water grid.");
        foreach (int height in data.WaterHeights)
            if (height < 0 || height > 65535) throw new InvalidDataException("Invalid LoS water height.");
        _waterHeights = data.WaterHeights;
    }

    internal static ServerLosGrounding Load(string path) => new(
        JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty LoS grounding asset."));

    internal float Lift(int x, int y, float z, bool underwater)
    {
        float floor = TerrainFloor(x, y, z, out float water);
        return underwater ? floor : MathF.Max(floor, water);
    }

    internal float TerrainFloor(int x, int y, float z, out float water)
    {
        water = float.NegativeInfinity;
        double localX = (double)x - _x, localY = (double)y - _y;
        if (localX < 0 || localY < 0 || localX >= 65536 || localY >= 65536) return z;
        int cx = (int)localX / 256, cy = (int)localY / 256;
        float u = ((float)localX - cx * 256) / 256, v = ((float)localY - cy * 256) / 256;
        int nx = Math.Min(cx + 1, 255), ny = Math.Min(cy + 1, 255);
        float a = _heights[cy * 256 + cx], b = _heights[cy * 256 + nx];
        float c = _heights[ny * 256 + cx], d = _heights[ny * 256 + nx];
        float floor = u + v <= 1 ? a + (b - a) * u + (c - a) * v
            : d + (c - d) * (1 - u) + (b - d) * (1 - v);
        // Native water.pcx lookup is a cell value, not interpolated polygon geometry.
        water = _waterHeights[cy * 256 + cx] - 40;
        // Preserve elevated/flying/bridge origins; this reproduces the upward floor lift only.
        return MathF.Max(z, floor);
    }

    public sealed class Data
    {
        public int Version { get; set; }
        public int OriginX { get; set; }
        public int OriginY { get; set; }
        public int[] Heights { get; set; }
        public int[] WaterHeights { get; set; }
    }
}
