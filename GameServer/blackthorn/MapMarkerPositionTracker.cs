using Blackthorn.GS;
using System;
using System.Collections.Generic;

namespace DOL.GS
{
    internal sealed class MapMarkerPositionTracker
    {
        private readonly List<MarkerPosition> _lastPositions = new List<MarkerPosition>();

        public bool HasChanged(IReadOnlyList<BTUIMapMarker> markers)
        {
            int markerCount = markers?.Count ?? 0;
            bool changed = markerCount != _lastPositions.Count;

            if (!changed)
            {
                for (int i = 0; i < markerCount; i++)
                {
                    if (!_lastPositions[i].Matches(markers[i]))
                    {
                        changed = true;
                        break;
                    }
                }
            }

            if (!changed)
                return false;

            _lastPositions.Clear();
            if (_lastPositions.Capacity < markerCount)
                _lastPositions.Capacity = markerCount;

            for (int i = 0; i < markerCount; i++)
                _lastPositions.Add(new MarkerPosition(markers[i]));

            return true;
        }

        private readonly struct MarkerPosition
        {
            private readonly string _id;
            private readonly int _x;
            private readonly int _y;
            private readonly int _z;
            private readonly ushort _heading;
            private readonly ushort? _zoneId;

            public MarkerPosition(BTUIMapMarker marker)
            {
                _id = marker?.id;
                _x = marker?.x ?? 0;
                _y = marker?.y ?? 0;
                _z = marker?.z ?? 0;
                _heading = marker?.heading ?? 0;
                _zoneId = marker?.zoneId;
            }

            public bool Matches(BTUIMapMarker marker)
            {
                return marker != null &&
                       string.Equals(_id, marker.id, StringComparison.Ordinal) &&
                       _x == marker.x &&
                       _y == marker.y &&
                       _z == marker.z &&
                       _heading == marker.heading &&
                       _zoneId == marker.zoneId;
            }
        }
    }
}
