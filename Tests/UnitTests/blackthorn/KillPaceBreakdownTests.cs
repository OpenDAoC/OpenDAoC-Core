using Blackthorn.GS.Experience;
using System;

namespace Blackthorn.UnitTests;

public sealed class KillPaceBreakdownTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void FirstKillStartsSessionWithoutAddingMeasuredTime()
    {
        KillPaceBreakdown pace = new();
        pace.RecordKill(3, "yellow", 100, new DateTime(2026, 7, 27, 12, 0, 0, DateTimeKind.Utc));

        KillPaceGroupBucket bucket = pace.ByGroupSize["3"];
        Assert.Equal(1, bucket.Kills);
        Assert.Equal(1, bucket.Sessions);
        Assert.Equal(0, bucket.IntervalCount);
        Assert.Equal(0, bucket.MeasuredIntervalSeconds);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ConsecutiveKillsAccumulateIntervalsAndHistogram()
    {
        KillPaceBreakdown pace = new();
        DateTime start = new(2026, 7, 27, 12, 0, 0, DateTimeKind.Utc);
        pace.RecordKill(3, "yellow", 100, start);
        pace.RecordKill(3, "orange", 150, start.AddSeconds(20));
        pace.RecordKill(3, "orange", 150, start.AddSeconds(45));

        KillPaceGroupBucket bucket = pace.ByGroupSize["3"];
        Assert.Equal(3, bucket.Kills);
        Assert.Equal(45, bucket.MeasuredIntervalSeconds);
        Assert.Equal(2, bucket.IntervalCount);
        Assert.Equal(1, bucket.Intervals["10_20"]);
        Assert.Equal(1, bucket.Intervals["20_30"]);
        Assert.Equal(400, bucket.NpcXp);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GapOverFiveMinutesStartsNewSession()
    {
        KillPaceBreakdown pace = new();
        DateTime start = new(2026, 7, 27, 12, 0, 0, DateTimeKind.Utc);
        pace.RecordKill(1, "blue", 100, start);
        pace.RecordKill(1, "blue", 100, start.AddSeconds(301));

        KillPaceGroupBucket bucket = pace.ByGroupSize["1"];
        Assert.Equal(2, bucket.Sessions);
        Assert.Equal(0, bucket.IntervalCount);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void DifferentGroupSizesMaintainIndependentSessions()
    {
        KillPaceBreakdown pace = new();
        DateTime start = new(2026, 7, 27, 12, 0, 0, DateTimeKind.Utc);
        pace.RecordKill(2, "yellow", 100, start);
        pace.RecordKill(3, "yellow", 100, start.AddSeconds(10));
        pace.RecordKill(2, "yellow", 100, start.AddSeconds(20));

        Assert.Equal(2, pace.ByGroupSize["2"].Sessions);
        Assert.Equal(1, pace.ByGroupSize["3"].Sessions);
        Assert.Equal(0, pace.ByGroupSize["3"].IntervalCount);
        Assert.Equal(0, pace.ByGroupSize["2"].IntervalCount);
        Assert.Equal(2, pace.GroupSizeChanges);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GroupCompositionOrZoneChangeStartsNewSession()
    {
        KillPaceBreakdown pace = new();
        DateTime start = new(2026, 7, 27, 12, 0, 0, DateTimeKind.Utc);
        pace.RecordKill(2, "yellow", 100, start, "a|b", 1);
        pace.RecordKill(2, "yellow", 100, start.AddSeconds(10), "a|c", 1);
        pace.RecordKill(2, "yellow", 100, start.AddSeconds(20), "a|c", 2);

        KillPaceGroupBucket bucket = pace.ByGroupSize["2"];
        Assert.Equal(3, bucket.Sessions);
        Assert.Equal(0, bucket.IntervalCount);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExclusionsAreCountedSeparately()
    {
        KillPaceBreakdown pace = new();
        pace.RecordExcluded("named");
        pace.RecordExcluded("named");

        Assert.Equal(2, pace.Excluded["named"]);
        Assert.Empty(pace.ByGroupSize);
    }
}
