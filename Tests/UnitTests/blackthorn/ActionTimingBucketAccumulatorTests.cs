using System;
using System.Text.Json;
using DOL.GS.AntiCheat;

namespace DOL.UnitTests.Blackthorn;

public sealed class ActionTimingBucketAccumulatorTests
{
    private static readonly DateTime Start = new(2026, 10, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly ActionTimingKey First = new(ActionTimingKind.Spell, 1, 1, "First", "spell:1");
    private static readonly ActionTimingKey Second = new(ActionTimingKind.Spell, 2, 1, "Second", "spell:2");

    [Fact]
    public void RepeatedFlushesKeepOneBucketAndPreserveAllStatistics()
    {
        var accumulator = new ActionTimingBucketAccumulator();
        int[] gaps = { 10, 30, 75, 150, 300 };
        for (int i = 0; i < gaps.Length; i++)
        {
            accumulator.Record(Start, "account", "character", "Name", Feature(gaps[i], i != 1));
            accumulator.Drain(Start, false, 5000, out var actions, out var pairs, out var chains);
            Assert.Empty(actions);
            Assert.Empty(pairs);
            Assert.Empty(chains);
        }

        accumulator.Drain(Start.AddMinutes(5), false, 5000, out var completedActions, out var completedPairs, out var completedChains);
        var action = Assert.Single(completedActions);
        Assert.Equal(5, action.AttemptCount);
        Assert.Equal(4, action.AcceptedCount);
        Assert.Equal(1, action.RejectedCount);
        var pair = Assert.Single(completedPairs);
        Assert.Equal(5, pair.PairCount);
        Assert.Equal(4, pair.AcceptedPairCount);
        Assert.Equal(565, pair.GapSumMs);
        Assert.Equal(119125, pair.GapSquareSum);
        Assert.Equal(10, pair.MinimumGapMs);
        Assert.Equal(300, pair.MaximumGapMs);
        Assert.Equal(1, pair.Gap0To20Count);
        Assert.Equal(1, pair.Gap21To50Count);
        Assert.Equal(1, pair.Gap51To100Count);
        Assert.Equal(1, pair.Gap101To200Count);
        Assert.Equal(1, pair.Gap201To350Count);
        Assert.Equal(5, pair.ClientClockCount);
        Assert.Equal(5, pair.ContinuousSequenceCount);
        var chain = Assert.Single(completedChains);
        Assert.Equal(5, chain.OccurrenceCount);
        Assert.Equal(4, chain.AcceptedCount);
        Assert.Equal(565, chain.DurationSumMs);
        Assert.Equal(119125, chain.DurationSquareSum);
        Assert.Equal(10, chain.MinimumDurationMs);
        Assert.Equal(300, chain.MaximumDurationMs);
        Assert.Equal(new long[] { 565 }, JsonSerializer.Deserialize<long[]>(chain.StepGapSumsJson));
        Assert.Equal(new double[] { 119125 }, JsonSerializer.Deserialize<double[]>(chain.StepGapSquareSumsJson));
        Assert.Equal(0, accumulator.Count);
        accumulator.Drain(DateTime.MaxValue, true, 5000, out var againActions, out var againPairs, out var againChains);
        Assert.Empty(againActions);
        Assert.Empty(againPairs);
        Assert.Empty(againChains);
    }

    [Fact]
    public void BoundaryRetainsCurrentBucketAndSeparatesSessionsCharactersAndAccounts()
    {
        var accumulator = new ActionTimingBucketAccumulator();
        accumulator.Record(Start, "a", "c", "Name", Feature());
        accumulator.Record(Start.AddMinutes(5), "a", "c", "Name", Feature());
        accumulator.Record(Start, "a", "c", "Name", Feature(session: "another"));
        accumulator.Record(Start, "a", "other-character", "Name", Feature());
        accumulator.Record(Start, "other-account", "c", "Name", Feature());
        accumulator.Drain(Start.AddMinutes(5), false, 5000, out var actions, out var pairs, out var chains);
        Assert.Equal(4, actions.Count);
        Assert.Equal(4, pairs.Count);
        Assert.Equal(4, chains.Count);
        Assert.All(actions, row => Assert.Equal(Start, row.BucketStart));
        Assert.Equal(3, accumulator.Count);
        accumulator.Drain(Start.AddMinutes(5), true, 5000, out actions, out pairs, out chains);
        Assert.Equal(Start.AddMinutes(5), Assert.Single(actions).BucketStart);
        Assert.Single(pairs);
        Assert.Single(chains);
    }

    [Fact]
    public void ForcedDrainIncludesUnfinishedBucketWithoutCountingFinalChainAsAnotherAction()
    {
        var accumulator = new ActionTimingBucketAccumulator();
        var feature = Feature();
        accumulator.Record(Start, "a", "c", "Name", feature);
        accumulator.Record(Start, "a", "c", "Name", new ActionTimingFeature(feature.Sample, null, feature.CompletedChain), countSample: false);
        accumulator.Drain(Start, true, 5000, out var actions, out var pairs, out var chains);
        Assert.Equal(1, Assert.Single(actions).AttemptCount);
        Assert.Equal(1, Assert.Single(pairs).PairCount);
        Assert.Equal(2, Assert.Single(chains).OccurrenceCount);
    }

    [Fact]
    public void PressureDrainsAreBoundedAndLaterObservationsDoNotMutateRetryRows()
    {
        var accumulator = new ActionTimingBucketAccumulator(maximumGroups: 3);
        accumulator.Record(Start, "a", "c", "Name", Feature());
        accumulator.Record(Start, "b", "c", "Name", Feature());
        accumulator.Drain(DateTime.MinValue, false, 1, out var firstActions, out var firstPairs, out var firstChains);
        Assert.Single(firstActions);
        Assert.Single(firstPairs);
        Assert.Single(firstChains);
        Assert.Equal(3, accumulator.Count);
        accumulator.Record(Start, "a", "c", "Name", Feature(30));
        accumulator.Drain(DateTime.MinValue, true, 5000, out var remainingActions, out var remainingPairs, out var remainingChains);
        Assert.Equal(2, remainingActions.Count);
        Assert.Equal(2, remainingPairs.Count);
        Assert.Equal(2, remainingChains.Count);
        Assert.Equal(1, firstActions[0].AttemptCount);
        Assert.Equal(10, firstPairs[0].GapSumMs);
        Assert.Equal("[10]", firstChains[0].StepGapSumsJson);
        Assert.Equal(0, accumulator.Count);
    }

    private static ActionTimingFeature Feature(int gap = 10, bool accepted = true, string session = "session") =>
        new(new ActionTimingSample(100, 100, 1, session, Second,
                accepted ? ActionTimingOutcome.Accepted : ActionTimingOutcome.Rejected),
            new ActionTimingPair(First, Second, gap, true, true, session, accepted),
            new ActionTimingChain(new[] { First, Second }, new[] { gap }, session, accepted));
}
