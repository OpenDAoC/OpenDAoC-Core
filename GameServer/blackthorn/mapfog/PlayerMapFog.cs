using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS.MapFog
{
    /// <summary>
    /// One character's BT Map fog of war: a reveal grid per visited zone. Movement only costs a cell index
    /// compare until the player crosses into another cell, so this is safe on every position update.
    /// The fog is independent of exploration points; it never grants a discovery.
    /// </summary>
    public sealed class PlayerMapFog
    {
        private readonly object _lock = new();
        private readonly Dictionary<ushort, byte[]> _grids = new();
        private readonly HashSet<ushort> _dirty = new();
        private ushort _lastZoneId;
        private int _lastCell = -1;

        public string CharacterId { get; }

        public PlayerMapFog(string characterId)
        {
            CharacterId = characterId;
        }

        /// <summary>Called on every player move. Cheap unless the player entered a new cell.</summary>
        public void OnMove(Zone zone, int x, int y)
        {
            if (zone == null || zone.IsDungeon)
            {
                return;
            }

            OnMove(zone.ID, x - zone.XOffset, y - zone.YOffset, zone.Width, zone.Height);
        }

        /// <summary>Zone-local form of <see cref="OnMove(Zone, int, int)"/>. Returns true when a cell was newly revealed.</summary>
        public bool OnMove(ushort zoneId, int zoneX, int zoneY, int zoneWidth, int zoneHeight)
        {
            int cell = MapFogGrid.CellIndex(zoneX, zoneY, zoneWidth, zoneHeight);
            if (cell < 0 || (cell == _lastCell && zoneId == _lastZoneId))
            {
                return false;
            }

            _lastCell = cell;
            _lastZoneId = zoneId;
            MapFogGrid.RevealDisc disc = MapFogGrid.GetDisc(zoneWidth, zoneHeight);
            lock (_lock)
            {
                if (!_grids.TryGetValue(zoneId, out byte[] grid))
                {
                    grid = new byte[MapFogGrid.ByteCount];
                    _grids[zoneId] = grid;
                }

                if (!MapFogGrid.Stamp(grid, cell, disc))
                {
                    return false;
                }

                _dirty.Add(zoneId);
                return true;
            }
        }

        /// <summary>Forgets the last cell so the next move reveals again (after a teleport or zone change).</summary>
        public void ResetLastCell()
        {
            _lastCell = -1;
        }

        /// <summary>Copy of a zone's grid for the API, or null when nothing in it is revealed.</summary>
        public byte[] CopyGrid(ushort zoneId)
        {
            lock (_lock)
            {
                return _grids.TryGetValue(zoneId, out byte[] grid) ? (byte[])grid.Clone() : null;
            }
        }

        /// <summary>Loads stored rows. Rows OR into the grids, so reveals made before the load are kept.</summary>
        public void Load(IEnumerable<DBCharacterMapFog> rows)
        {
            if (rows == null)
            {
                return;
            }

            lock (_lock)
            {
                foreach (DBCharacterMapFog row in rows)
                {
                    if (row == null)
                    {
                        continue;
                    }

                    byte[] stored = MapFogGrid.Unpack(row.Cells);
                    // Reveals made before the rows arrived still need saving.
                    if (_grids.TryGetValue(row.ZoneID, out byte[] grid) && MapFogGrid.Merge(stored, grid))
                    {
                        _dirty.Add(row.ZoneID);
                    }

                    _grids[row.ZoneID] = stored;
                }
            }
        }

        public bool HasAnyZone
        {
            get
            {
                lock (_lock)
                {
                    return _grids.Count > 0;
                }
            }
        }

        /// <summary>Reveals cells that an earlier system already showed (used once, for migration).</summary>
        public void RevealCells(ushort zoneId, IEnumerable<int> cells)
        {
            lock (_lock)
            {
                if (!_grids.TryGetValue(zoneId, out byte[] grid))
                {
                    grid = new byte[MapFogGrid.ByteCount];
                    _grids[zoneId] = grid;
                }

                bool changed = false;
                foreach (int cell in cells)
                {
                    if (cell < 0 || cell >= MapFogGrid.GridSize * MapFogGrid.GridSize || MapFogGrid.IsSet(grid, cell))
                    {
                        continue;
                    }

                    MapFogGrid.Set(grid, cell);
                    changed = true;
                }

                if (changed)
                {
                    _dirty.Add(zoneId);
                }
            }
        }

        /// <summary>Fogs a zone again (GM and test use). The empty grid is saved like any other change.</summary>
        public void ClearZone(ushort zoneId)
        {
            lock (_lock)
            {
                _grids[zoneId] = new byte[MapFogGrid.ByteCount];
                _dirty.Add(zoneId);
            }

            _lastCell = -1;
        }

        /// <summary>Takes the zones changed since the last save, packed for storage.</summary>
        public List<(ushort ZoneId, string Cells)> TakeDirty()
        {
            lock (_lock)
            {
                if (_dirty.Count == 0)
                {
                    return null;
                }

                var result = new List<(ushort, string)>(_dirty.Count);
                foreach (ushort zoneId in _dirty)
                {
                    if (_grids.TryGetValue(zoneId, out byte[] grid))
                    {
                        result.Add((zoneId, MapFogGrid.Pack(grid)));
                    }
                }

                _dirty.Clear();
                return result;
            }
        }
    }
}
