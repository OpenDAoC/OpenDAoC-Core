using System;
using System.Collections.Generic;
using Blackthorn.GS;

namespace DOL.GS.Bots
{
    // Bot navigation only reads these lists/markers. Share identical projected values, never
    // player eligibility, rewards or progress. Reloads/moving targets produce new snapshots.
    internal sealed class BotQuestMarkerCache
    {
        private readonly Dictionary<(int QuestId, int Hash), List<BTUIMapMarker>> _entries = new();
        private readonly object _lock = new();
        private readonly int _maxEntries;
        private readonly int _maxMarkers;
        private int _markerCount;

        internal BotQuestMarkerCache(int maxEntries = 1024, int maxMarkers = 100_000)
        {
            _maxEntries = maxEntries;
            _maxMarkers = maxMarkers;
        }

        internal List<BTUIMapMarker> Share(int questId, List<BTUIMapMarker> markers)
        {
            if (markers == null) return null;
            if (markers.Count == 0) return BTUIQuest.EmptyMarkers;
            if (markers.Count > _maxMarkers || _maxEntries <= 0) return markers;
            HashCode hash = new();
            hash.Add(markers.Count);
            foreach (BTUIMapMarker marker in markers)
            {
                hash.Add(marker != null);
                if (marker == null) continue;
                hash.Add(marker.name, StringComparer.Ordinal);
                hash.Add(marker.type, StringComparer.Ordinal);
                hash.Add(marker.objectId, StringComparer.Ordinal);
                hash.Add(marker.x); hash.Add(marker.y); hash.Add(marker.z);
                hash.Add(marker.zoneId); hash.Add(marker.questStepId);
            }
            var key = (questId, hash.ToHashCode());
            lock (_lock)
            {
                if (_entries.TryGetValue(key, out List<BTUIMapMarker> cached))
                {
                    if (Equal(cached, markers)) return cached;
                    // A hash collision is a cache miss, never a reason to share different data.
                    _markerCount -= cached.Count;
                    _entries.Remove(key);
                }
                if (_entries.Count >= _maxEntries || _markerCount + markers.Count > _maxMarkers)
                {
                    _entries.Clear();
                    _markerCount = 0;
                }
                _entries.Add(key, markers);
                _markerCount += markers.Count;
                return markers;
            }
        }

        private static bool Equal(List<BTUIMapMarker> left, List<BTUIMapMarker> right)
        {
            if (left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; i++)
            {
                BTUIMapMarker a = left[i], b = right[i];
                if (ReferenceEquals(a, b)) continue;
                if (a == null || b == null || a.name != b.name || a.type != b.type || a.objectId != b.objectId
                    || a.x != b.x || a.y != b.y || a.z != b.z || a.zoneId != b.zoneId || a.questStepId != b.questStepId)
                    return false;
            }
            return true;
        }
    }
}
