using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;

namespace DOL.GS.MapFog
{
    /// <summary>
    /// The BT Map fog of war for one zone: a fixed 128 x 128 grid of revealed cells, one bit each (2 KB).
    /// Cells cover the zone's own coordinate space, so a 65536 unit zone has 512 unit cells.
    ///
    /// Bit layout (shared with the launcher's mapFog.ts, keep them identical):
    /// cell index = cellY * GridSize + cellX, byte = index >> 3, bit = index &amp; 7 (least significant first).
    ///
    /// A reveal marks every cell whose centre lies within RevealRadius of the centre of the cell the player
    /// stands in. Using the cell centre (not the exact position) makes a reveal a pure function of the cell,
    /// so the launcher can predict it exactly and the server only needs to work when the player changes cell.
    /// </summary>
    public static class MapFogGrid
    {
        public const int GridSize = 128;
        public const int ByteCount = GridSize * GridSize / 8;
        public const int RevealRadius = 4000;

        // Row spans of the reveal disc, keyed by zone size. Index i holds the half width of row dy = i - radius.
        private static readonly ConcurrentDictionary<(int, int), RevealDisc> Discs = new();

        public sealed class RevealDisc
        {
            public int RadiusRows;
            public int[] HalfWidths;
        }

        public static RevealDisc GetDisc(int zoneWidth, int zoneHeight)
        {
            return Discs.GetOrAdd((zoneWidth, zoneHeight), static key => BuildDisc(key.Item1, key.Item2));
        }

        private static RevealDisc BuildDisc(int zoneWidth, int zoneHeight)
        {
            double cellW = Math.Max(1, zoneWidth) / (double)GridSize;
            double cellH = Math.Max(1, zoneHeight) / (double)GridSize;
            double r2 = (double)RevealRadius * RevealRadius;
            int rows = (int)Math.Floor(RevealRadius / cellH);
            int[] half = new int[rows * 2 + 1];
            for (int dy = -rows; dy <= rows; dy++)
            {
                double y = dy * cellH;
                double rest = r2 - y * y;
                half[dy + rows] = rest < 0 ? -1 : (int)Math.Floor(Math.Sqrt(rest) / cellW + 1e-9);
            }

            return new RevealDisc { RadiusRows = rows, HalfWidths = half };
        }

        /// <summary>Cell index for a zone-local position, or -1 when it lies outside the zone.</summary>
        public static int CellIndex(int zoneX, int zoneY, int zoneWidth, int zoneHeight)
        {
            if (zoneWidth <= 0 || zoneHeight <= 0 || zoneX < 0 || zoneY < 0 || zoneX >= zoneWidth || zoneY >= zoneHeight)
            {
                return -1;
            }

            int cx = (int)((long)zoneX * GridSize / zoneWidth);
            int cy = (int)((long)zoneY * GridSize / zoneHeight);
            return cy * GridSize + cx;
        }

        /// <summary>Reveals the disc around a cell. Returns true when at least one cell was newly revealed.</summary>
        public static bool Stamp(byte[] grid, int cellIndex, RevealDisc disc)
        {
            int cx = cellIndex % GridSize;
            int cy = cellIndex / GridSize;
            bool changed = false;
            int rows = disc.RadiusRows;
            for (int dy = -rows; dy <= rows; dy++)
            {
                int y = cy + dy;
                int half = disc.HalfWidths[dy + rows];
                if (half < 0 || y < 0 || y >= GridSize)
                {
                    continue;
                }

                int x0 = Math.Max(0, cx - half);
                int x1 = Math.Min(GridSize - 1, cx + half);
                changed |= SetRow(grid, y, x0, x1);
            }

            return changed;
        }

        private static bool SetRow(byte[] grid, int y, int x0, int x1)
        {
            bool changed = false;
            int start = y * GridSize + x0;
            int end = y * GridSize + x1;
            for (int i = start; i <= end;)
            {
                int b = i >> 3;
                int firstBit = i & 7;
                int lastBit = Math.Min(7, firstBit + (end - i));
                byte mask = (byte)(((1 << (lastBit + 1)) - 1) & ~((1 << firstBit) - 1));
                byte old = grid[b];
                byte now = (byte)(old | mask);
                if (now != old)
                {
                    grid[b] = now;
                    changed = true;
                }

                i += lastBit - firstBit + 1;
            }

            return changed;
        }

        public static bool IsSet(byte[] grid, int cellIndex)
        {
            return (grid[cellIndex >> 3] & (1 << (cellIndex & 7))) != 0;
        }

        public static void Set(byte[] grid, int cellIndex)
        {
            grid[cellIndex >> 3] |= (byte)(1 << (cellIndex & 7));
        }

        public static int CountRevealed(byte[] grid)
        {
            int count = 0;
            for (int i = 0; i < grid.Length; i++)
            {
                count += System.Numerics.BitOperations.PopCount(grid[i]);
            }

            return count;
        }

        /// <summary>ORs <paramref name="source"/> into <paramref name="target"/>. Returns true when target changed.</summary>
        public static bool Merge(byte[] target, byte[] source)
        {
            bool changed = false;
            int n = Math.Min(target.Length, source.Length);
            for (int i = 0; i < n; i++)
            {
                byte now = (byte)(target[i] | source[i]);
                if (now != target[i])
                {
                    target[i] = now;
                    changed = true;
                }
            }

            return changed;
        }

        /// <summary>Storage form: deflated grid, base64. A mostly fogged zone stores in a few dozen bytes.</summary>
        public static string Pack(byte[] grid)
        {
            using var output = new MemoryStream();
            using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true))
            {
                deflate.Write(grid, 0, grid.Length);
            }

            return Convert.ToBase64String(output.ToArray());
        }

        public static byte[] Unpack(string packed)
        {
            byte[] grid = new byte[ByteCount];
            if (string.IsNullOrEmpty(packed))
            {
                return grid;
            }

            try
            {
                using var input = new MemoryStream(Convert.FromBase64String(packed));
                using var deflate = new DeflateStream(input, CompressionMode.Decompress);
                int read = 0;
                while (read < grid.Length)
                {
                    int n = deflate.Read(grid, read, grid.Length - read);
                    if (n <= 0)
                    {
                        break;
                    }

                    read += n;
                }
            }
            catch (Exception)
            {
                Array.Clear(grid);
            }

            return grid;
        }
    }
}
