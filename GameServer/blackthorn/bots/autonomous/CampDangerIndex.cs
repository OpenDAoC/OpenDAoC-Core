using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Threats indexed by region and exclusion-radius cells. Built once, then shared read only by every
    /// party choosing a camp from the same scan.
    /// </summary>
    internal sealed class CampDangerIndex
    {
        private readonly float _radius;
        private readonly float _radiusSquared;
        private readonly Dictionary<(ushort Region, int X, int Y), List<Vector2>> _cells = new();

        internal CampDangerIndex(float radius)
        {
            _radius = radius;
            _radiusSquared = radius * radius;
        }

        private int Cell(float coordinate) => (int)MathF.Floor(coordinate / _radius);

        internal void Add(ushort region, Vector3 position)
        {
            var key = (region, Cell(position.X), Cell(position.Y));
            if (!_cells.TryGetValue(key, out List<Vector2> points))
                _cells.Add(key, points = new());
            points.Add(new(position.X, position.Y));
        }

        internal bool IsSafe(ushort region, Vector3 position)
        {
            int x = Cell(position.X), y = Cell(position.Y);
            Vector2 center = new(position.X, position.Y);
            // A point less than one cell-width away can only lie in these nine
            // cells. Keep the exact distance check at cell and radius boundaries.
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (_cells.TryGetValue((region, x + dx, y + dy), out List<Vector2> points))
                        foreach (Vector2 point in points)
                            if (Vector2.DistanceSquared(center, point) < _radiusSquared) return false;
            return true;
        }
    }
}
