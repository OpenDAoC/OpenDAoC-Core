using System;
using System.Collections.Generic;

namespace DOL.GS.Bots
{
    /// <summary>
    /// A single camp scan's zone order and coarse lookup buckets. Zone bounds are
    /// immutable; taking a fresh snapshot for each scan avoids a global index whose
    /// invalidation would depend on mutations of Region.Zones.
    /// </summary>
    internal sealed class BotScanZoneLookup
    {
        internal const int MaximumCachedCells = 256;
        private readonly Zone[] _zones;
        private Dictionary<(int, int), List<Zone>> _cells;
        internal int CachedCellCount => _cells?.Count ?? 0;

        internal BotScanZoneLookup(IReadOnlyList<Zone> zones)
        {
            _zones = new Zone[zones.Count];
            for (int i = 0; i < _zones.Length; i++) _zones[i] = zones[i];
        }

        internal Zone Find(int x, int y)
        {
            if (_zones.Length <= 4) return FindLinear(x, y);
            // Signed shifts also floor correctly for negative world coordinates.
            (int, int) cell = (x >> 16, y >> 16);
            _cells ??= new();
            if (!_cells.TryGetValue(cell, out List<Zone> candidates))
            {
                // Sparse/off-map inputs cannot grow the index without bound.
                if (_cells.Count >= MaximumCachedCells) return FindLinear(x, y);
                candidates = BuildCell(cell.Item1, cell.Item2);
                _cells.Add(cell, candidates);
            }
            foreach (Zone zone in candidates)
                if (zone.IsPointInZone(x, y)) return zone;
            return null;
        }

        private Zone FindLinear(int x, int y)
        {
            foreach (Zone zone in _zones)
                if (zone.IsPointInZone(x, y)) return zone;
            return null;
        }

        private List<Zone> BuildCell(int cellX, int cellY)
        {
            long left = (long)cellX << 16, top = (long)cellY << 16;
            long right = left + 65536, bottom = top + 65536;
            List<Zone> candidates = new();
            foreach (Zone zone in _zones)
            {
                // Retain unusual/null entries so the final native predicate keeps
                // its original behavior, including overflow and exception cases.
                if (zone == null) { candidates.Add(zone); continue; }
                long endX = (long)zone.XOffset + zone.Width;
                long endY = (long)zone.YOffset + zone.Height;
                bool overflow = endX < int.MinValue || endX > int.MaxValue || endY < int.MinValue || endY > int.MaxValue;
                if (overflow || (zone.XOffset < right && endX > left && zone.YOffset < bottom && endY > top))
                    candidates.Add(zone);
            }
            // Original zone order is important when bounds overlap. The native
            // IsPointInZone check above still decides exact, half-open boundaries.
            return candidates;
        }
    }
}
