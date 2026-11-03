using Blackthorn.GS;

namespace Blackthorn.UnitTests;

public sealed class QuestArcParsingTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void ParseArcResponse_ReadsNameStoryAndStringSteps()
    {
        string raw = """
        {"name":"Salt for the Widow","story":"Maren lost her husband on that road.","steps":["Kill 8 bandit scouts.","Slay Ulfr the Gaunt."]}
        """;

        QuestGenBase.QuestArcInfo arc = QuestGenBase.ParseArcResponse(raw, 2);

        Assert.NotNull(arc);
        Assert.Equal("Salt for the Widow", arc.name);
        Assert.Equal("Maren lost her husband on that road.", arc.story);
        Assert.Equal(new[] { "Kill 8 bandit scouts.", "Slay Ulfr the Gaunt." }, arc.steps);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ParseArcResponse_AcceptsStepObjectsWithDescription()
    {
        string raw = """
        {"name":"Cut the Bridge Camp","story":"They burned the crossing.","steps":[{"description":"Kill 6 raiders."},{"description":"Kill their captain."}]}
        """;

        QuestGenBase.QuestArcInfo arc = QuestGenBase.ParseArcResponse(raw, 2);

        Assert.NotNull(arc);
        Assert.Equal(new[] { "Kill 6 raiders.", "Kill their captain." }, arc.steps);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ParseArcResponse_UnwrapsMarkdownCodeFences()
    {
        string raw = "```json\n{\"name\":\"Nine Head of Cattle\",\"story\":\"The herd is gone.\",\"steps\":[\"Kill 9 wolves.\"]}\n```";

        QuestGenBase.QuestArcInfo arc = QuestGenBase.ParseArcResponse(raw, 1);

        Assert.NotNull(arc);
        Assert.Equal("Nine Head of Cattle", arc.name);
        Assert.Single(arc.steps);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ParseArcResponse_KeepsTitleAndStoryWhenStepCountMismatches()
    {
        // A short steps array must not sink the whole arc; the caller still wants the
        // title and story and fills stage text from its own deterministic descriptions.
        string raw = """
        {"name":"They Took the Mill Road","story":"Nobody has come south in a week.","steps":["Kill 5 brigands."]}
        """;

        QuestGenBase.QuestArcInfo arc = QuestGenBase.ParseArcResponse(raw, 3);

        Assert.NotNull(arc);
        Assert.Equal("They Took the Mill Road", arc.name);
        Assert.Single(arc.steps);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("not json at all")]
    [InlineData("{\"story\":\"missing a name\",\"steps\":[\"a\"]}")]
    [InlineData("{\"name\":\"missing a story\",\"steps\":[\"a\"]}")]
    [InlineData("")]
    public void ParseArcResponse_ReturnsNullForUnusablePayloads(string raw)
    {
        Assert.Null(QuestGenBase.ParseArcResponse(raw, 1));
    }
}
