using Blackthorn.GS;

namespace Blackthorn.UnitTests;

public sealed class QuestMapMarkerCollectionTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void Enumeration_MaterializesCompleteMarkersFromSharedTemplateAndPoints()
    {
        var template = new BTUIMapMarker
        {
            id = "quest_step_goal_42",
            name = "Kill beetles",
            type = "QuestStepGoal",
            heading = 123,
            metadata = "shared metadata",
            questId = 7,
            questStepId = 42
        };
        var points = new[]
        {
            new BTUIQuestMapPoint(10, 20, 30, 1, "mob-a"),
            new BTUIQuestMapPoint(40, 50, 60, 2, "mob-b")
        };
        var markers = new BTUIQuestMapMarkerCollection();

        markers.Add(template, points);

        Assert.Equal(2, markers.Count);
        BTUIMapMarker first = markers[0];
        Assert.Equal(template.id, first.id);
        Assert.Equal(template.name, first.name);
        Assert.Equal(template.type, first.type);
        Assert.Equal(10, first.x);
        Assert.Equal(20, first.y);
        Assert.Equal(30, first.z);
        Assert.Equal((ushort)1, first.zoneId);
        Assert.Equal("mob-a", first.objectId);
        Assert.Equal(123, first.heading);
        Assert.Same(template.metadata, first.metadata);
        Assert.Equal(7, first.questId);
        Assert.Equal(42, first.questStepId);

        Assert.Equal(new[] { "mob-a", "mob-b" }, markers.Select(marker => marker.objectId));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Add_UsesCallerOwnedPointArrayWithoutCopyingItPerQuest()
    {
        var points = new[] { new BTUIQuestMapPoint(1, 2, 3, 4, "before") };
        var first = new BTUIQuestMapMarkerCollection();
        var second = new BTUIQuestMapMarkerCollection();

        first.Add(new BTUIMapMarker { questId = 10 }, points);
        second.Add(new BTUIMapMarker { questId = 20 }, points);
        points[0] = new BTUIQuestMapPoint(5, 6, 7, 8, "after");

        Assert.Equal("after", first[0].objectId);
        Assert.Equal("after", second[0].objectId);
        Assert.Equal(10, first[0].questId);
        Assert.Equal(20, second[0].questId);
    }
}
