using System;
using DOL.GS.AntiCheat;

namespace DOL.UnitTests.Blackthorn;

public sealed class ActionTimingStoragePolicyTests
{
    [Fact]
    public void RepeatsAndHistoricalAliasesAreExcludedButDifferentActionsRemain()
    {
        var a = new ActionTimingKey(ActionTimingKind.Spell, 1, 1, "Shadowdoom", "P:1");
        var alias = new ActionTimingKey(ActionTimingKind.Spell, 2, 1, "Shadowdoom", "P:2");
        var b = new ActionTimingKey(ActionTimingKind.Spell, 3, 1, "Other spell", "P:3");
        Assert.False(ActionTimingStoragePolicy.DifferentActions(a, a));
        Assert.False(ActionTimingStoragePolicy.DifferentActions(a, alias));
        Assert.False(ActionTimingStoragePolicy.HasDifferentActions(new[] { a, alias, a }));
        Assert.True(ActionTimingStoragePolicy.DifferentActions(a, b));
        Assert.True(ActionTimingStoragePolicy.HasDifferentActions(new[] { a, a, b }));
    }

    [Fact]
    public void RecordingHasAnEventBudgetAndTimeLimitIncludingContext()
    {
        var start = new DateTime(2026, 9, 9, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(ActionTimingStoragePolicy.CanRecord(0, start, start.AddSeconds(-5)));
        Assert.True(ActionTimingStoragePolicy.CanRecord(511, start, start.AddSeconds(120)));
        Assert.False(ActionTimingStoragePolicy.CanRecord(512, start, start));
        Assert.False(ActionTimingStoragePolicy.CanRecord(20, start, start.AddSeconds(121)));
    }
}
