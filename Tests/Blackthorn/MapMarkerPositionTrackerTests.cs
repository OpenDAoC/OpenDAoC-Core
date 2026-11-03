using Blackthorn.GS;
using NUnit.Framework;

namespace DOL.GS
{
    [TestFixture]
    public class MapMarkerPositionTrackerTests
    {
        [Test]
        public void HasChanged_SuppressesAnIdenticalSnapshot()
        {
            var tracker = new MapMarkerPositionTracker();
            var markers = new[] { CreateMarker("main_player", 100, 200, 300, 400, 10) };

            Assert.That(tracker.HasChanged(markers), Is.True);
            Assert.That(tracker.HasChanged(markers), Is.False);
        }

        [TestCase("x")]
        [TestCase("y")]
        [TestCase("z")]
        [TestCase("heading")]
        [TestCase("zone")]
        public void HasChanged_DetectsEveryPositionField(string field)
        {
            var tracker = new MapMarkerPositionTracker();
            var marker = CreateMarker("main_player", 100, 200, 300, 400, 10);
            Assert.That(tracker.HasChanged(new[] { marker }), Is.True);

            switch (field)
            {
                case "x": marker.x++; break;
                case "y": marker.y++; break;
                case "z": marker.z++; break;
                case "heading": marker.heading++; break;
                case "zone": marker.zoneId++; break;
            }

            Assert.That(tracker.HasChanged(new[] { marker }), Is.True);
            Assert.That(tracker.HasChanged(new[] { marker }), Is.False);
        }

        [Test]
        public void HasChanged_DetectsGroupMembershipChanges()
        {
            var tracker = new MapMarkerPositionTracker();
            var mainPlayer = CreateMarker("main_player", 100, 200, 300, 400, 10);
            var groupMember = CreateMarker("group_member_42", 500, 600, 700, 800, 10);

            Assert.That(tracker.HasChanged(new[] { mainPlayer }), Is.True);
            Assert.That(tracker.HasChanged(new[] { mainPlayer, groupMember }), Is.True);
            Assert.That(tracker.HasChanged(new[] { mainPlayer, groupMember }), Is.False);
            Assert.That(tracker.HasChanged(new[] { mainPlayer }), Is.True);
        }

        [Test]
        public void HasChanged_IgnoresNonPositionPayloadChanges()
        {
            var tracker = new MapMarkerPositionTracker();
            var marker = CreateMarker("main_player", 100, 200, 300, 400, 10);
            Assert.That(tracker.HasChanged(new[] { marker }), Is.True);

            marker.name = "Renamed";
            marker.metadata = new { Level = 50 };

            Assert.That(tracker.HasChanged(new[] { marker }), Is.False);
        }

        private static BTUIMapMarker CreateMarker(string id, int x, int y, int z, ushort heading, ushort zoneId)
        {
            return new BTUIMapMarker
            {
                id = id,
                x = x,
                y = y,
                z = z,
                heading = heading,
                zoneId = zoneId
            };
        }
    }
}
