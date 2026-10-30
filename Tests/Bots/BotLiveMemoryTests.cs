using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using DOL.GS.Bots;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Blackthorn.Bots.Tests;

public sealed class BotLiveMemoryTests
{
    private static FieldInfo Field(Type type, string name) => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static BotQuestClient.Response Read(string json, bool catalog)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(json));
        return catalog ? BotQuestClient.ReadCatalogResponse(stream) : BotQuestClient.ReadQuestResponse(stream);
    }

    [Fact]
    public void CatalogSkipsObjectiveHeatmapsWhileJournalKeepsNavigation()
    {
        const string json = """
            {"success":true,"quests":[{"ID":555,"ActiveStepIds":[7],"ExperienceReward":200,"IsAreaQuest":true,"Markers":[
              {"metadata":{"type":"QuestAccept"},"type":"QuestStepGoal","questStepId":7,"objectId":"mob","x":10},
              {"metadata":{"type":"QuestAccept"},"objectId":"giver","x":20,"TyPe":"QuestAccept"},
              {"type":"QuestFinish","objectId":"finisher","x":30}]}]}
            """;
        var catalog = Assert.Single(Read(json, true).Quests);
        var journal = Assert.Single(Read(json, false).Quests);
        Assert.Equal("giver", Assert.Single(catalog.Markers).objectId);
        Assert.Equal(3, journal.Markers.Count);
        Assert.Equal(200, catalog.ExperienceReward);
        Assert.True(catalog.IsAreaQuest);
        Assert.Equal(7, Assert.Single(journal.ActiveStepIds));
    }

    [Fact]
    public void LargeStreamedCatalogSkipsHeatmapsAcrossJsonBufferBoundaries()
    {
        var heatmap = new StringBuilder();
        for (int i = 0; i < 1000; i++)
            heatmap.Append("{\"type\":\"QuestStepGoal\",\"metadata\":{\"text\":\"").Append(new string('x', 100)).Append("\"}},");
        string json = "{\"quests\":[{\"ID\":71,\"Markers\":[" + heatmap
            + "{\"type\":\"QuestAccept\",\"objectId\":\"giver\"}]},{\"ID\":72,\"Markers\":[]}]}";
        var result = Read(json, true);
        Assert.Equal(2, result.Quests.Count);
        Assert.Equal("giver", Assert.Single(result.Quests[0].Markers).objectId);
        Assert.Empty(result.Quests[1].Markers);
    }

    [Theory]
    [InlineData("{\"type\":\"QuestAccept\",\"type\":\"QuestStepGoal\"}", 0)]
    [InlineData("{\"type\":\"QuestStepGoal\",\"ty\\u0070e\":\"QuestAccept\"}", 1)]
    [InlineData("null", 0)]
    public void CatalogFilterHandlesDuplicateEscapedAndNullMarkers(string marker, int count)
        => Assert.Equal(count, Read("{\"quests\":[{\"Markers\":[" + marker + "]}]}", true).Quests[0].Markers.Count);

    [Theory]
    [InlineData("{\"quests\":[{\"Markers\":[{\"type\":\"QuestStepGoal\",\"metadata\":[1,}]}]}")]
    [InlineData("{\"quests\":[{\"Markers\":[{\"type\":{}}]}]}")]
    [InlineData("{\"quests\":[]} {}")]
    public void SkippedCatalogDataStillRequiresValidJson(string json)
        => Assert.ThrowsAny<JsonException>(() => Read(json, true));

    [Fact]
    public void OnlyTheMatchingCompletedActionCanReleaseItsTransportReference()
    {
        using var client = new BotQuestClient();
        var pending = new TaskCompletionSource<BotQuestClient.ActionResponse>();
        var field = Field(typeof(BotQuestClient), "_action");
        field.SetValue(client, pending.Task);
        client.ReleaseAction(pending.Task);
        Assert.Same(pending.Task, field.GetValue(client));
        var completed = Task.FromResult(new BotQuestClient.ActionResponse(new JObject()));
        client.ReleaseAction(completed);
        Assert.Same(pending.Task, field.GetValue(client));
        pending.SetResult(new BotQuestClient.ActionResponse(new JObject()));
        client.ReleaseAction(pending.Task);
        Assert.Null(field.GetValue(client));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EndedWorkshopVisitsReleaseJsonAfterObservingAnyInFlightReply(bool inFlight)
    {
        var economy = new BotEconomy(null!);
        var type = typeof(BotEconomy);
        Field(type, "_visiting").SetValue(economy, true);
        var orders = JObject.Parse("{\"assignedToMe\":[{\"id\":\"one\"}]}");
        Field(type, "_orders").SetValue(economy, orders);
        Field(type, "_openOrders").SetValue(economy, new JArray(new JObject()));
        Field(type, "_assignment").SetValue(economy, orders["assignedToMe"]![0]);
        int calls = 0;
        Field(type, "_completed").SetValue(economy, (Action<JObject>)(_ => calls++));
        var reply = new TaskCompletionSource<BotQuestClient.ActionResponse>();
        if (inFlight) Field(type, "_pending").SetValue(economy, reply.Task);
        economy.StopVisit(0);
        if (inFlight)
        {
            Assert.Same(orders, Field(type, "_orders").GetValue(economy));
            reply.SetResult(new BotQuestClient.ActionResponse(JObject.Parse("{\"success\":true}")));
            economy.Tick(1, false, enabled: false);
            Assert.Equal(1, calls);
        }
        foreach (string name in new[] { "_orders", "_openOrders", "_assignment", "_completed", "_pending" })
            Assert.Null(Field(type, name).GetValue(economy));
        Assert.Empty((IEnumerable)Field(type, "_recipes").GetValue(economy)!);
    }
}
