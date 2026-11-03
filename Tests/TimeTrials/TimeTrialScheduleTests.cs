using System;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.TimeTrials.Tests;

public sealed class TimeTrialScheduleTests
{
    private static readonly DateTime Start = new(2026, 10, 16, 18, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = new(2026, 12, 16, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ExplicitWindowIncludesStartAndExcludesEndAcrossWeekBoundaries()
    {
        var trial = new TimeTrialDefinition { Enabled = true, StartsAtUtc = Start, EndsAtUtc = End };

        Assert.False(trial.IsAvailableAt(Start.AddTicks(-1)));
        Assert.True(trial.IsAvailableAt(Start));
        Assert.True(trial.IsAvailableAt(Start.AddDays(30)));
        Assert.True(trial.IsAvailableAt(End.AddTicks(-1)));
        Assert.False(trial.IsAvailableAt(End));
    }

    [Fact]
    public void InvalidAndLegacyWeeklySchedulesDoNotActivate()
    {
        var trial = new TimeTrialDefinition { Enabled = true, StartsAtUtc = End, EndsAtUtc = Start };
        Assert.False(trial.IsAvailableAt(Start));

        trial.StartsAtUtc = Start;
        trial.EndsAtUtc = End;
        trial.WeekKey = "2026-10-12";
        Assert.False(trial.IsAvailableAt(Start));

        trial.WeekKey = string.Empty;
        trial.Enabled = false;
        Assert.False(trial.IsAvailableAt(Start));
    }

    [Fact]
    public void UnboundedSeedRemainsAvailableAndDatabaseTimesAreUtc()
    {
        var trial = TimeTrialDefinition.FromDatabase(new DbTimeTrialDefinition
        {
            DefinitionId = "test",
            StartsAtUtc = DateTime.SpecifyKind(Start, DateTimeKind.Unspecified),
            EndsAtUtc = DateTime.SpecifyKind(End, DateTimeKind.Unspecified)
        });

        Assert.Equal(DateTimeKind.Utc, trial.StartsAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, trial.EndsAtUtc.Kind);
        Assert.True(trial.IsAvailableAt(Start));
        var seed = TimeTrialDefinition.FromDatabase(new DbTimeTrialDefinition { DefinitionId = "seed" });
        Assert.Equal(DateTime.MinValue, seed.StartsAtUtc);
        Assert.Equal(DateTime.MinValue, seed.EndsAtUtc);
        Assert.True(seed.IsAvailableAt(DateTime.UtcNow));
    }
}
