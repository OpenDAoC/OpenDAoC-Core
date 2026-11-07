using System.IO;
using System.Text;
using DOL.GS.Bots;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Blackthorn.Bots.Tests;

public sealed class BotJsonResponseTests
{
    [Fact]
    public void QuestResponseKeepsDecisionDataAndSkipsUnknownEnvelopeFields()
    {
        const string json = """
            {"success":true,"playerLevel":40,"quests":[{"ID":901,"Name":"A test quest","Level":35,"Description":"A full quest response"}],"extra":{"unused":[1,2,3]}}
            """;
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        BotQuestClient.Response actual = BotQuestClient.ReadQuestResponse(reader);
        Assert.True(actual.Success);
        AssertQuestParity(json);
        Assert.Equal(901, Assert.Single(actual.Quests).ID);
    }

    [Fact]
    public void Utf8QuestReaderPreservesDecisionFieldsAndSkipsDisplayData()
    {
        const string json = """
            {"SUCCESS":true,"quests":[{"ID":"901","Name":"Ægir’s défi","CurrentStepId":2,"ActiveStepIds":[2,3],
            "ExperienceReward":9223372036854775806,"MoneyReward":1200,"ExpReward":1.25,"IsComplete":true,
            "PlayerHas":true,"Zone":"Camelot","ZoneId":10,"RecommendedLevel":40,
            "Steps":[{"ID":2,"Description":"A step","Current":1,"Max":3,"isActive":true,"GoalGroup":5,
            "TownInfluenceRewards":[{"Name":"Camelot","Value":8}]}],
            "Markers":[{"id":"m1","name":"Markér","type":"quest","x":120,"y":240,"z":20,"heading":65000,
            "zoneId":10,"objectId":"npc_1","questId":901,"questStepId":2,"metadata":{"isAreaQuest":true,"nested":[1,"2026-10-29T12:00:00Z"]}}],
            "FinalRewards":[{"id_nb":"reward","name":"Épée","utility":25.5,"level":40,"isTradable":true}],
            "OptionalRewards":[{"id_nb":"optional","count":2}]},{"ID":902}]}
            """;
        AssertQuestParity(json);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[1,true,{\"key\":\"value\"}]")]
    [InlineData("1234567890123")]
    [InlineData("123456789012345678901234567890")]
    [InlineData("1.25")]
    [InlineData("true")]
    [InlineData("\"plain text\"")]
    [InlineData("\"2026-10-29T12:00:00Z\"")]
    public void QuestMetadataIsNotRetainedByBots(string metadata)
    {
        string json = "{\"success\":true,\"quests\":[{\"Markers\":[{\"metadata\":" + metadata + "}]}]}";
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        BotQuestClient.Response actual = BotQuestClient.ReadQuestResponse(reader);
        object actualMetadata = actual.Quests[0].Markers[0].metadata;
        Assert.Null(actualMetadata);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"success\":false,\"quests\":null}")]
    public void Utf8QuestReaderPreservesEmptyAndRejectedEnvelopes(string json) => AssertQuestParity(json);

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"success\":true,\"quests\":[")]
    [InlineData("{\"quests\":[{\"ID\":{}}]}")]
    public void InvalidQuestResponsesKeepTheTransportFailureContract(string json)
    {
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        Assert.ThrowsAny<JsonException>(() => BotQuestClient.ReadQuestResponse(reader));
    }

    private static void AssertQuestParity(string json)
    {
        BotQuestClient.Response expected = JsonConvert.DeserializeObject<BotQuestClient.Response>(json)!;
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        var actual = BotQuestClient.ReadQuestResponse(reader);
        Assert.Equal(expected.Success, actual.Success);
        if (expected.Quests == null) { Assert.Null(actual.Quests); return; }
        Assert.Equal(expected.Quests.Count, actual.Quests.Count);
        for (int i = 0; i < expected.Quests.Count; i++)
        {
            var a = expected.Quests[i]; var b = actual.Quests[i];
            Assert.Equal(a.ID, b.ID);
            Assert.Equal(a.ActiveStepIds, b.ActiveStepIds);
            Assert.Equal(a.ExperienceReward, b.ExperienceReward);
            Assert.Equal(a.MinLevel, b.MinLevel);
            Assert.Equal(a.RecommendedLevel, b.RecommendedLevel);
            Assert.Equal(a.IsFinished, b.IsFinished);
            Assert.Equal(a.IsLocked, b.IsLocked);
            Assert.Equal(a.IsTimeTrial, b.IsTimeTrial);
            Assert.Equal(a.IsAreaQuest, b.IsAreaQuest);
            Assert.Null(b.Name); Assert.Null(b.Description); Assert.Null(b.Steps);
            Assert.Null(b.FinalRewards); Assert.Null(b.OptionalRewards);
            if (a.Markers == null) { Assert.Null(b.Markers); continue; }
            Assert.Equal(a.Markers.Count, b.Markers.Count);
            for (int j = 0; j < a.Markers.Count; j++)
            {
                var x = a.Markers[j]; var y = b.Markers[j];
                Assert.Equal(x.name, y.name); Assert.Equal(x.type, y.type);
                Assert.Equal(x.objectId, y.objectId); Assert.Equal(x.questStepId, y.questStepId);
                Assert.Equal(x.zoneId, y.zoneId);
                Assert.Equal(x.x, y.x); Assert.Equal(x.y, y.y); Assert.Equal(x.z, y.z);
                Assert.Null(y.metadata); Assert.Null(y.id);
            }
        }
    }

    [Fact]
    public void RecipeResponseKeepsDecisionFieldsAndSkipsRichItemDetails()
    {
        const string json = """
            {"success":true,"recipes":{"recipes":[{"id":123,"id_nb":"iron_dirk","name":"Iron Dirk","skill":115,
            "ingredients":[{"id_nb":"tanned_leather","count":2,"unused":"detail"}],
            "item":{"level":12,"bonus1":50,"spells":[{"description":"unused nested detail"}]}}],"ingredients":["unused catalog"]}}
            """;
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        JObject reply = ReadRecipeProjection(reader);
        Assert.True(reply.Value<bool>("success"));
        JToken recipe = Assert.Single((JArray)reply["recipes"]!["recipes"]!);
        Assert.Equal("iron_dirk", (string)recipe["id_nb"]!);
        Assert.Equal("Iron Dirk", (string)recipe["name"]!);
        Assert.Equal(115, (int)recipe["skill"]!);
        Assert.Equal(12, (int)recipe["item"]!["level"]!);
        Assert.Equal(2, (int)Assert.Single((JArray)recipe["ingredients"]!)["count"]!);
        Assert.Null(recipe["item"]!["bonus1"]);
        Assert.Null(recipe["item"]!["spells"]);
        Assert.Null(reply["recipes"]!["ingredients"]);
    }

    [Theory]
    [InlineData("{\"success\":false,\"error\":\"rejected\"}", false)]
    [InlineData("{\"error\":\"missing success flag\"}", null)]
    public void RecipeResponsePreservesRejectionAndUnexpectedEnvelopes(string json, bool? success)
    {
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        JObject reply = ReadRecipeProjection(reader);
        Assert.Equal(success, reply.Value<bool?>("success"));
    }

    [Theory]
    [InlineData("{\"success\":true}")]
    [InlineData("{\"success\":true,\"recipes\":null}")]
    public void EmptyRecipeCatalogCanBeIndexedWithoutThrowing(string json)
    {
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        JObject reply = ReadRecipeProjection(reader);
        Assert.True(reply.Value<bool>("success"));
        Assert.Null(reply["recipes"]?["recipes"]);
    }

    [Fact]
    public void Utf8RecipeReaderPreservesUnicodeAndNumericStrings()
    {
        const string json = """
            {"success":true,"recipes":{"recipes":[{"ID_NB":"café","name":"Rune d’Ægir","skill":"115",
            "ingredients":[{"id_nb":"leather","count":"2"}]}]}}
            """;
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        JToken recipe = Assert.Single((JArray)ReadRecipeProjection(reader)["recipes"]!["recipes"]!);
        Assert.Equal("café", (string)recipe["id_nb"]);
        Assert.Equal("Rune d’Ægir", (string)recipe["name"]);
        Assert.Equal(115, (int)recipe["skill"]!);
        Assert.Equal(2, (int)recipe["ingredients"]![0]!["count"]!);
        Assert.Null(recipe["item"]?["level"]);
    }

    [Theory]
    [InlineData("quests")]
    [InlineData("craft/recipes")]
    [InlineData("market/buy")]
    [InlineData("searchmarket")]
    [InlineData("craft/order/list")]
    public void ReadersRejectTrailingJson(string path)
    {
        using MemoryStream reader = new(Encoding.UTF8.GetBytes("{\"success\":true} {\"success\":false}"));
        Assert.ThrowsAny<JsonException>(() => {
            if (path == "quests") BotQuestClient.ReadQuestResponse(reader);
            else BotQuestClient.ReadActionResponse(path, reader);
        });
    }

    [Fact]
    public void OtherActionResponsesKeepAllTheirFields()
    {
        const string json = "{\"success\":true,\"crafting\":false,\"error\":\"missing skill\",\"items\":[{\"price\":25}]}";
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        BotQuestClient.ActionResponse reply = BotQuestClient.ReadActionResponse("craft-queue", reader);
        Assert.Null(reply.Catalog);
        Assert.True(reply.Success);
        Assert.True(JToken.DeepEquals(JObject.Parse(json), reply.Json));
    }

    [Fact]
    public void MarketSearchReplyKeepsOnlyOfferIdsAndScalars()
    {
        const string json = "{\"success\":true,\"total\":2,\"meta\":{\"page\":1},\"items\":[{\"objectId\":\"a1\",\"name\":\"Ring\",\"bonuses\":[1,2]},{\"objectId\":\"b2\",\"price\":5}]}";
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        BotQuestClient.ActionResponse reply = BotQuestClient.ReadActionResponse("searchmarket", reader);
        Assert.True(reply.Success);
        Assert.True(JToken.DeepEquals(JObject.Parse("{\"success\":true,\"total\":2,\"items\":[{\"objectId\":\"a1\"},{\"objectId\":\"b2\"}]}"), reply.Json));
    }

    [Fact]
    public void FailedMarketSearchReplyStillReadsAsRejected()
    {
        using MemoryStream reader = new(Encoding.UTF8.GetBytes("{\"success\":false,\"error\":\"nope\",\"items\":[]}"));
        BotQuestClient.ActionResponse reply = BotQuestClient.ReadActionResponse("searchmarket", reader);
        Assert.False(reply.Success);
        Assert.Equal("nope", (string)reply.Json["error"]);
        Assert.Empty((JArray)reply.Json["items"]!);
    }

    [Fact]
    public void OpenOrderListReplyKeepsWhatBiddingReads()
    {
        const string json = "{\"success\":true,\"players\":[{\"playerName\":\"Ann\",\"orderCount\":1,\"orders\":[{\"id\":\"o1\",\"itemIdNb\":\"sword\",\"itemName\":\"Sword\",\"itemStats\":{\"quality\":99,\"bonus\":[{\"t\":1}]},\"quantity\":1,\"createdAt\":\"2026-11-07T10:00:00Z\"}]}]}";
        using MemoryStream reader = new(Encoding.UTF8.GetBytes(json));
        JObject reply = BotQuestClient.ReadActionResponse("craft/order/list", reader).Json;
        JToken player = Assert.Single((JArray)reply["players"]!);
        Assert.Equal("Ann", (string)player["playerName"]);
        Assert.Null(player["orderCount"]);
        JToken order = Assert.Single((JArray)player["orders"]!);
        Assert.Equal("o1", (string)order["id"]);
        Assert.Equal("sword", (string)order["itemIdNb"]);
        Assert.Null(order["itemName"]);
        JToken original = JObject.Parse(json)["players"]![0]!["orders"]![0]!["itemStats"]!;
        // CraftOrderHelper.ItemMatchesOrderStats reads itemStats?.ToString(): it must be the same JSON.
        Assert.Equal(original.ToString(), order["itemStats"]!.ToString());
    }

    private static JObject ReadRecipeProjection(Stream stream)
    {
        BotQuestClient.ActionResponse reply = BotQuestClient.ReadActionResponse("craft/recipes", stream);
        Assert.Null(reply.Json);
        Assert.NotNull(reply.Catalog);
        Assert.Equal(reply.Catalog.success, reply.Success);
        return JObject.FromObject(reply.Catalog, JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
    }
}
