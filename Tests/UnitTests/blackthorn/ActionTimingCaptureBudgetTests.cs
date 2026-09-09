using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS.AntiCheat;

namespace DOL.UnitTests.Blackthorn;

public sealed class ActionTimingCaptureBudgetTests
{
    private static readonly DateTime Today = new(2026, 9, 9, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void NewPatternsCanRestartButRepeatsCannotConsumeMoreRecordings()
    {
        var budget = new ActionTimingCaptureBudget(Today, Array.Empty<KeyValuePair<string, string>>());
        Assert.True(budget.TryReserve("account", "first", Today));
        Assert.False(budget.TryReserve("ACCOUNT", "first", Today));
        Assert.True(budget.TryReserve("ACCOUNT", "second", Today));
        for (int i = 2; i < 8; i++) Assert.True(budget.TryReserve("account", "pattern" + i, Today));
        Assert.False(budget.TryReserve("account", "ninth", Today));
        Assert.True(budget.TryReserve("other", "ninth", Today));
        Assert.True(budget.TryReserve("account", "first", Today.AddDays(1)));
        Assert.False(budget.TryReserve("account", "backwards", Today));
    }

    [Fact]
    public void RestartRestoresBudgetAndPatternDeduplication()
    {
        var existing = new List<KeyValuePair<string, string>>();
        for (int i = 0; i < 7; i++) existing.Add(new("account", "pattern" + i));
        var budget = new ActionTimingCaptureBudget(Today, existing);
        Assert.False(budget.TryReserve("account", "pattern0", Today));
        Assert.True(budget.TryReserve("account", "last", Today));
        Assert.False(budget.TryReserve("account", "over-budget", Today));
    }

    [Fact]
    public void HistoricalDuplicatesStillCountAgainstTheLimit()
    {
        var existing = new List<KeyValuePair<string, string>>();
        for (int i = 0; i < 8; i++) existing.Add(new("account", "duplicate"));
        var budget = new ActionTimingCaptureBudget(Today, existing);
        Assert.False(budget.TryReserve("account", "new", Today));
    }

    [Fact]
    public void ConcurrentConnectionsShareOneAccountBudget()
    {
        var budget = new ActionTimingCaptureBudget(Today, Array.Empty<KeyValuePair<string, string>>());
        int accepted = 0;
        Parallel.For(0, 100, i => { if (budget.TryReserve("account", "pattern" + i, Today)) Interlocked.Increment(ref accepted); });
        Assert.Equal(ActionTimingCaptureBudget.DailyCaptureLimit, accepted);
    }
}
