using Blackthorn.GS.Experience;
using DOL.Database;

namespace Blackthorn.UnitTests;

public sealed class KillPaceReportTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void BuildAggregatesTimeXLevelRowsByGroupSize()
    {
        DbTimeXLevel first = new()
        {
            ExperienceSourceData = """{"killPace":{"byGroupSize":{"2":{"kills":3,"sessions":1,"npcXp":3000,"intervalCount":2,"measuredIntervalSeconds":30,"intervals":{"10_20":2},"cons":{"yellow":3}}}}}"""
        };
        DbTimeXLevel second = new()
        {
            ExperienceSourceData = """{"killPace":{"byGroupSize":{"2":{"kills":2,"sessions":1,"npcXp":2000,"intervalCount":1,"measuredIntervalSeconds":30,"intervals":{"20_30":1},"cons":{"orange":2}}}}}"""
        };

        KillPaceReportRow row = Assert.Single(KillPaceReport.Build(new[] { first, second }));

        Assert.Equal(2, row.GroupSize);
        Assert.Equal(2, row.CharacterLevelSamples);
        Assert.Equal(5, row.Kills);
        Assert.Equal(3, row.IntervalCount);
        Assert.Equal(3.0, row.KillsPerMinute);
        Assert.Equal(5000.0, row.NpcXpPerMinute);
        Assert.Equal(15, row.P50Seconds);
        Assert.Equal(25, row.P75Seconds);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildIgnoresOldAndMalformedJson()
    {
        DbTimeXLevel old = new() { ExperienceSourceData = "{}" };
        DbTimeXLevel malformed = new() { ExperienceSourceData = "not-json" };

        Assert.Empty(KillPaceReport.Build(new[] { old, malformed }));
    }
}
