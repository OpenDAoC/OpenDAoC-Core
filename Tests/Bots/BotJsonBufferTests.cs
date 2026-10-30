using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using DOL.GS.Bots;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Blackthorn.Bots.Tests;

public sealed class BotJsonBufferTests
{
    static BotQuestClient.Response ReadQuest(string metadata)
    {
        string json = "{\"success\":true,\"quests\":[{\"Markers\":[{\"metadata\":" + metadata + "}]}]}";
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(json));
        return BotQuestClient.ReadQuestResponse(stream);
    }

    static void AssertTree(JToken expected, JToken actual)
    {
        Assert.Equal(expected.Type, actual.Type);
        Assert.Equal(((IJsonLineInfo)expected).HasLineInfo(), ((IJsonLineInfo)actual).HasLineInfo());
        Assert.Equal(((IJsonLineInfo)expected).LineNumber, ((IJsonLineInfo)actual).LineNumber);
        Assert.Equal(((IJsonLineInfo)expected).LinePosition, ((IJsonLineInfo)actual).LinePosition);
        if (expected is JValue value) Assert.Equal(value.Value?.GetType(), ((JValue)actual).Value?.GetType());
        using IEnumerator<JToken> a = expected.Children().GetEnumerator(), b = actual.Children().GetEnumerator();
        while (a.MoveNext()) { Assert.True(b.MoveNext()); AssertTree(a.Current, b.Current); }
        Assert.False(b.MoveNext());
        Assert.Equal(expected.ToString(Formatting.None), actual.ToString(Formatting.None));
    }

    [Theory]
    [InlineData("{\n  \"same\": 1, \"array\": [true, null, 1.25],\n  \"same\": 2, \"date\": \"2026-10-29T12:00:00Z\"\n}")]
    [InlineData("[1234567890123456789012345678901234567890, -0, 1e400, 1e-400, \"/Date(0)/\", {\"é\":\"雪\\nvalue\"}]")]
    public void MetadataRetainsJsonNetTypesOrderAndLineInformation(string metadata)
    {
        JToken expected = JToken.Parse(metadata);
        JToken actual = Assert.IsAssignableFrom<JToken>(ReadQuest(metadata).Quests[0].Markers[0].metadata);
        AssertTree(expected, actual);
    }

    [Fact]
    public void ReusedBuffersDoNotRetainFieldsOrMutateEarlierResults()
    {
        string content = new('雪', 40000);
        JToken first = (JToken)ReadQuest(JsonConvert.SerializeObject(new { large = content })).Quests[0].Markers[0].metadata;
        for (int i = 0; i < 30; i++)
        {
            JToken small = (JToken)ReadQuest("{\"small\":1}").Quests[0].Markers[0].metadata;
            Assert.Single(small.Children()); Assert.Equal(1, (int)small["small"]!);
        }
        Assert.Equal(content, (string)first["large"]!);
    }

    [Fact]
    public async Task ConcurrentQuestAndActionReadersKeepIndependentBuffers()
    {
        Task[] tasks = new Task[8];
        for (int worker = 0; worker < tasks.Length; worker++)
        {
            int id = worker;
            tasks[worker] = Task.Run(() =>
            {
                string text = id + ":" + new string((char)('a' + id), id % 2 == 0 ? 8000 : 20);
                string json = JsonConvert.SerializeObject(new { success = true, text });
                for (int i = 0; i < 30; i++)
                {
                    JObject metadata = (JObject)ReadQuest(json).Quests[0].Markers[0].metadata;
                    Assert.Equal(text, (string)metadata["text"]!);
                    using MemoryStream stream = new(Encoding.UTF8.GetBytes(json));
                    JObject action = BotQuestClient.ReadActionResponse("market/search", stream).Json;
                    Assert.Equal(text, (string)action["text"]!);
                    Assert.NotSame(metadata, action);
                }
            });
        }
        await Task.WhenAll(tasks);
    }

    [Fact]
    public void MalformedAndTrailingActionRepliesDoNotPoisonTheNextReader()
    {
        foreach (string json in new[] { "{\"text\":\"" + new string('x', 10000), "{\"success\":true} {}" })
        {
            using MemoryStream stream = new(Encoding.UTF8.GetBytes(json));
            Assert.ThrowsAny<JsonException>(() => BotQuestClient.ReadActionResponse("market/search", stream));
        }
        using MemoryStream valid = new(Encoding.UTF8.GetBytes("{\"success\":true}"));
        JObject result = BotQuestClient.ReadActionResponse("market/search", valid).Json;
        Assert.Single(result.Properties()); Assert.True(result.Value<bool>("success"));
    }
}
