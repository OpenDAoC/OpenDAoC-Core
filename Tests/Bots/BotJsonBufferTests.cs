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
        string json = "{\"success\":true,\"quests\":[{\"ID\":7,\"Markers\":[{\"name\":\"target\",\"metadata\":" + metadata + "}]}]}";
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(json));
        return BotQuestClient.ReadQuestResponse(stream);
    }

    [Theory]
    [InlineData("{\"same\":1,\"array\":[true,null,1.25],\"same\":2}")]
    [InlineData("[1234567890123456789012345678901234567890,1e400,\"雪\"]")]
    public void UnusedMetadataIsSkippedWithoutNumericOrCompatibilityConversion(string metadata)
    {
        var marker = Assert.Single(Assert.Single(ReadQuest(metadata).Quests).Markers);
        Assert.Equal("target", marker.name);
        Assert.Null(marker.metadata);
    }

    [Fact]
    public void LargeDiscardedFieldsDoNotAffectSubsequentReplies()
    {
        var first = ReadQuest(JsonConvert.SerializeObject(new { large = new string('雪', 40000) }));
        for (int i = 0; i < 30; i++)
        {
            var small = ReadQuest("{\"small\":1}");
            Assert.Null(small.Quests[0].Markers[0].metadata);
            Assert.Equal("target", small.Quests[0].Markers[0].name);
        }
        Assert.Null(first.Quests[0].Markers[0].metadata);
    }

    [Fact]
    public async Task ConcurrentQuestAndActionReadersKeepIndependentResults()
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
                    Assert.Null(ReadQuest(json).Quests[0].Markers[0].metadata);
                    using MemoryStream stream = new(Encoding.UTF8.GetBytes(json));
                    JObject action = BotQuestClient.ReadActionResponse("market/search", stream).Json;
                    Assert.Equal(text, (string)action["text"]!);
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
        Assert.True(BotQuestClient.ReadActionResponse("market/search", valid).Json.Value<bool>("success"));
    }
}
