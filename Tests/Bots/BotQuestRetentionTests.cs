using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Blackthorn.GS;
using DOL.GS;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class BotQuestRetentionTests
{
    private static BotQuestClient.Response Read(string json)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(json));
        return BotQuestClient.ReadQuestResponse(stream);
    }

    [Fact]
    public void BotsShareMarkersButKeepEligibilityAndProgressIndependent()
    {
        const string json = """
            {"success":true,"quests":[{"ID":129876,"IsLocked":false,"ActiveStepIds":[4],"ExperienceReward":99,
            "Markers":[{"name":"rat","type":"QuestStepGoal","questStepId":4,"zoneId":1,"x":10,"y":20,"objectId":"rat-1"}]}]}
            """;
        var first = Assert.Single(Read(json).Quests);
        for (int i = 0; i < 1000; i++)
        {
            var second = Assert.Single(Read(json.Replace("false", "true").Replace("[4]", "[5]")).Quests);
            Assert.NotSame(first, second);
            Assert.Same(first.Markers, second.Markers);
            Assert.False(first.IsLocked); Assert.True(second.IsLocked);
            Assert.Equal(4, Assert.Single(first.ActiveStepIds));
            Assert.Equal(5, Assert.Single(second.ActiveStepIds));
            Assert.Equal(99, second.ExperienceReward);
        }
    }

    [Fact]
    public void ReloadedMarkersDoNotChangePreviouslyPublishedNavigation()
    {
        const string json = """
            {"quests":[{"ID":129877,"Markers":[{"name":"giver","type":"QuestAccept","zoneId":1,"x":10,"objectId":"npc"}]}]}
            """;
        var before = Read(json).Quests[0].Markers;
        var after = Read(json.Replace("\"x\":10", "\"x\":20")).Quests[0].Markers;
        Assert.NotSame(before, after);
        Assert.Equal(10, before[0].x); Assert.Equal(20, after[0].x);
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(10, 1)]
    public void CacheEvictionDoesNotMutateSnapshotsOrGrowWithoutBound(int entries, int markers)
    {
        var cache = new BotQuestMarkerCache(entries, markers);
        var original = new List<BTUIMapMarker> { new() { x = 10 } };
        Assert.Same(original, cache.Share(1, original));
        for (int i = 2; i < 100; i++)
            cache.Share(i, new List<BTUIMapMarker> { new() { x = i } });
        var replacement = new List<BTUIMapMarker> { new() { x = 10 } };
        Assert.Same(replacement, cache.Share(1, replacement));
        Assert.NotSame(original, replacement);
        Assert.Equal(10, original[0].x);
    }

    [Fact]
    public void DisposeReleasesPublishedAndCompletedResponseReferences()
    {
        var response = Read("{\"success\":true,\"quests\":[{\"ID\":99}]}");
        var client = new BotQuestClient();
        typeof(BotQuestClient).GetProperty(nameof(BotQuestClient.Journal))!.SetValue(client, response.Quests);
        typeof(BotQuestClient).GetProperty(nameof(BotQuestClient.Catalog))!.SetValue(client, response.Quests);
        typeof(BotQuestClient).GetField("_pending", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(client, System.Threading.Tasks.Task.FromResult(response));
        client.Dispose();
        Assert.Empty(client.Journal); Assert.Empty(client.Catalog); Assert.False(client.Ready);
        Assert.Null(typeof(BotQuestClient).GetField("_pending", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client));
        client.Dispose();
    }
}
