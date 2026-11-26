using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS.MapFog
{
    /// <summary>
    /// One character's BT Map fog of war: which static map regions (see <see cref="MapRegions"/>) they have
    /// entered, as a bit mask per zone. Movement only costs a lookup cell compare until the player crosses
    /// into another cell, so this is safe on every position update. It never grants an exploration discovery.
    /// </summary>
    public sealed class PlayerMapFog
    {
        private readonly object _lock = new();
        private readonly Dictionary<ushort, ulong> _revealed = new();
        private readonly HashSet<ushort> _dirty = new();
        private readonly HashSet<ushort> _completionRewarded = new();
        private readonly HashSet<ushort> _halfwayRewarded = new();
        // Zones fogged again since the last save: their stored mask is replaced, not merged.
        private readonly HashSet<ushort> _cleared = new();
        private ushort _lastZoneId;
        private int _lastCell = -1;

        public string CharacterId { get; }

        public PlayerMapFog(string characterId)
        {
            CharacterId = characterId;
        }

        /// <summary>Called on every player move. Returns the newly revealed region id, or 0.</summary>
        public int OnMove(Zone zone, int x, int y)
        {
            if (zone == null || zone.IsDungeon)
            {
                return 0;
            }

            return OnMove(zone.ID, x - zone.XOffset, y - zone.YOffset, zone.Width, zone.Height);
        }

        /// <summary>Zone-local form of <see cref="OnMove(Zone, int, int)"/>.</summary>
        public int OnMove(ushort zoneId, int zoneX, int zoneY, int zoneWidth, int zoneHeight)
        {
            int cell = MapRegions.CellIndex(zoneX, zoneY, zoneWidth, zoneHeight);
            if (cell < 0 || (cell == _lastCell && zoneId == _lastZoneId))
            {
                return 0;
            }

            _lastCell = cell;
            _lastZoneId = zoneId;
            MapRegions.ZoneRegions regions = MapRegions.Get(zoneId);
            if (regions == null)
            {
                return 0;
            }

            int regionId = regions.Lookup[cell];
            return Reveal(zoneId, regionId) ? regionId : 0;
        }

        /// <summary>Reveals one region. True when it was hidden before.</summary>
        public bool Reveal(ushort zoneId, int regionId)
        {
            ulong bit = MapRegions.Bit(regionId);
            if (bit == 0)
            {
                return false;
            }

            lock (_lock)
            {
                _revealed.TryGetValue(zoneId, out ulong mask);
                if ((mask & bit) != 0)
                {
                    return false;
                }

                _revealed[zoneId] = mask | bit;
                _dirty.Add(zoneId);
                return true;
            }
        }

        /// <summary>Reveals every region of a zone (GM use). True when something changed.</summary>
        public bool RevealAll(ushort zoneId)
        {
            ulong all = MapRegions.Get(zoneId)?.AllMask ?? 0;
            lock (_lock)
            {
                _revealed.TryGetValue(zoneId, out ulong mask);
                if ((mask | all) == mask)
                {
                    return false;
                }

                _revealed[zoneId] = mask | all;
                _dirty.Add(zoneId);
                return true;
            }
        }

        /// <summary>
        /// True exactly once per zone: when every region of it is revealed and the completion bonus
        /// was not paid before. The claim is saved with the zone, so it is never paid twice.
        /// </summary>
        public bool TryClaimCompletion(ushort zoneId)
        {
            MapRegions.ZoneRegions regions = MapRegions.Get(zoneId);
            if (regions == null || regions.AllMask == 0)
            {
                return false;
            }

            lock (_lock)
            {
                _revealed.TryGetValue(zoneId, out ulong mask);
                if ((mask & regions.AllMask) != regions.AllMask || !_completionRewarded.Add(zoneId))
                {
                    return false;
                }

                _dirty.Add(zoneId);
                return true;
            }
        }

        /// <summary>Regions to reveal for the halfway bonus: half the zone, rounded up.</summary>
        public static int HalfwayCount(MapRegions.ZoneRegions regions) => (regions.Regions.Length + 1) / 2;

        /// <summary>
        /// True exactly once per zone: when at least half its regions are revealed and the halfway bonus
        /// was not paid before (a zone completed before the split counts as paid).
        /// </summary>
        public bool TryClaimHalfway(ushort zoneId)
        {
            MapRegions.ZoneRegions regions = MapRegions.Get(zoneId);
            if (regions == null || regions.AllMask == 0)
            {
                return false;
            }

            lock (_lock)
            {
                _revealed.TryGetValue(zoneId, out ulong mask);
                if (System.Numerics.BitOperations.PopCount(mask & regions.AllMask) < HalfwayCount(regions)
                    || _completionRewarded.Contains(zoneId) || !_halfwayRewarded.Add(zoneId))
                {
                    return false;
                }

                _dirty.Add(zoneId);
                return true;
            }
        }

        public bool IsHalfwayRewarded(ushort zoneId)
        {
            lock (_lock)
            {
                return _halfwayRewarded.Contains(zoneId) || _completionRewarded.Contains(zoneId);
            }
        }

        public bool IsCompletionRewarded(ushort zoneId)
        {
            lock (_lock)
            {
                return _completionRewarded.Contains(zoneId);
            }
        }

        /// <summary>Forgets the last cell so the next move checks again (after a reset).</summary>
        public void ResetLastCell()
        {
            _lastCell = -1;
        }

        public ulong GetRevealed(ushort zoneId)
        {
            lock (_lock)
            {
                return _revealed.TryGetValue(zoneId, out ulong mask) ? mask : 0;
            }
        }

        public bool HasAnyZone
        {
            get
            {
                lock (_lock)
                {
                    return _revealed.Count > 0;
                }
            }
        }

        /// <summary>Loads stored rows. Rows OR into what is there, so reveals made before the load are kept.</summary>
        public void Load(IEnumerable<DBCharacterMapRegions> rows)
        {
            if (rows == null)
            {
                return;
            }

            lock (_lock)
            {
                foreach (DBCharacterMapRegions row in rows)
                {
                    if (row == null)
                    {
                        continue;
                    }

                    ulong stored = unchecked((ulong)row.Revealed);
                    if (_revealed.TryGetValue(row.ZoneID, out ulong mask) && (mask | stored) != stored)
                    {
                        // Reveals made before the rows arrived still need saving.
                        _dirty.Add(row.ZoneID);
                    }

                    _revealed[row.ZoneID] = mask | stored;
                    if (row.CompletionRewarded)
                    {
                        _completionRewarded.Add(row.ZoneID);
                    }

                    if (row.HalfwayRewarded)
                    {
                        _halfwayRewarded.Add(row.ZoneID);
                    }
                }
            }
        }

        /// <summary>
        /// Fogs a zone again (GM and test use). The empty mask is saved like any other change; paid
        /// bonuses stay paid.
        /// </summary>
        public void ClearZone(ushort zoneId)
        {
            lock (_lock)
            {
                _revealed[zoneId] = 0;
                _dirty.Add(zoneId);
                _cleared.Add(zoneId);
            }

            _lastCell = -1;
        }

        /// <summary>
        /// Takes the zones changed since the last save. Stored masks are OR-merged with these, so a save
        /// never loses regions the database holds (say, after a failed load); Replace is set only for a
        /// zone fogged again with <see cref="ClearZone"/>.
        /// </summary>
        public List<(ushort ZoneId, ulong Revealed, bool CompletionRewarded, bool HalfwayRewarded, bool Replace)> TakeDirty()
        {
            lock (_lock)
            {
                if (_dirty.Count == 0)
                {
                    return null;
                }

                var result = new List<(ushort, ulong, bool, bool, bool)>(_dirty.Count);
                foreach (ushort zoneId in _dirty)
                {
                    result.Add((zoneId, _revealed.TryGetValue(zoneId, out ulong mask) ? mask : 0, _completionRewarded.Contains(zoneId), _halfwayRewarded.Contains(zoneId), _cleared.Contains(zoneId)));
                }

                _dirty.Clear();
                _cleared.Clear();
                return result;
            }
        }
    }
}
