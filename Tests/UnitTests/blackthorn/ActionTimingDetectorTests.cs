using DOL.GS.AntiCheat;

namespace DOL.UnitTests.Blackthorn;

public sealed class ActionTimingDetectorTests
{
    private static readonly ActionTimingKey First = new(ActionTimingKind.Spell, 1, 2);
    private static readonly ActionTimingKey Second = new(ActionTimingKind.Spell, 1, 30);
    private static readonly ActionTimingKey Third = new(ActionTimingKind.Spell, 0, 33);

    [Fact]
    public void RepeatedTwoActionCouplingAcrossSessionsBecomesEligibleEvidence()
    {
        var analyzer = new ActionTimingAnalyzer();
        var accumulator = new ActionTimingEvidenceAccumulator();

        PlayPairs(analyzer, accumulator, "session-a", 10, First, Second, 16);
        PlayPairs(analyzer, accumulator, "session-b", 10, First, Second, 15);

        ActionTimingPatternEvidence evidence = accumulator.GetEvidence(First, Second);
        ActionTimingRiskAssessment assessment = ActionTimingRiskModel.Evaluate(evidence);

        Assert.Equal(20, evidence.InitiatorCount);
        Assert.Equal(20, evidence.PairCount);
        Assert.Equal(2, evidence.SessionCount);
        Assert.Equal(1, evidence.CouplingRate);
        Assert.True(assessment.HasSufficientEvidence);
        Assert.True(assessment.AutomationLikeCoupling);
    }

    [Fact]
    public void TenLegitimateChordsInOneSessionRemainInsufficientEvidence()
    {
        var analyzer = new ActionTimingAnalyzer();
        var accumulator = new ActionTimingEvidenceAccumulator();

        for (int i = 0; i < 10; i++)
        {
            long start = i * 1_000L;
            Record(analyzer, accumulator, start, (uint)start, (ushort)(i * 3), "manual", First);
            Record(analyzer, accumulator, start + 15, (uint)(start + 15), (ushort)(i * 3 + 1), "manual", Second);
            Record(analyzer, accumulator, start + 30, (uint)(start + 30), (ushort)(i * 3 + 2), "manual", Third);
        }

        ActionTimingPatternEvidence evidence = accumulator.GetEvidence(First, Second);
        ActionTimingRiskAssessment assessment = ActionTimingRiskModel.Evaluate(evidence);

        Assert.Equal(10, evidence.PairCount);
        Assert.False(assessment.HasSufficientEvidence);
        Assert.False(assessment.AutomationLikeCoupling);
    }

    [Fact]
    public void InconsistentFollowersProduceLowCoupling()
    {
        var analyzer = new ActionTimingAnalyzer();
        var accumulator = new ActionTimingEvidenceAccumulator();

        for (int i = 0; i < 20; i++)
        {
            string session = i < 10 ? "session-a" : "session-b";
            long start = i * 1_000L;
            Record(analyzer, accumulator, start, (uint)start, (ushort)(i * 2), session, First);
            ActionTimingKey follower = i % 4 == 0 ? Second : Third;
            Record(analyzer, accumulator, start + 80 + i, (uint)(start + 80 + i), (ushort)(i * 2 + 1), session, follower);
        }

        ActionTimingPatternEvidence evidence = accumulator.GetEvidence(First, Second);
        ActionTimingRiskAssessment assessment = ActionTimingRiskModel.Evaluate(evidence);

        Assert.Equal(20, evidence.InitiatorCount);
        Assert.Equal(5, evidence.PairCount);
        Assert.Equal(0.25, evidence.CouplingRate);
        Assert.True(assessment.HasSufficientEvidence);
        Assert.False(assessment.AutomationLikeCoupling);
    }

    [Fact]
    public void ClientClockWrapPreservesSmallPairGap()
    {
        var analyzer = new ActionTimingAnalyzer();
        uint tick = uint.MaxValue - 8;

        analyzer.Record(Sample(0, tick, 1, "session", First));
        ActionTimingFeature feature = analyzer.Record(Sample(12, unchecked(tick + 12), 2, "session", Second));

        Assert.NotNull(feature.Pair);
        Assert.Equal(12, feature.Pair!.Value.GapMs);
        Assert.True(feature.Pair.Value.UsedClientClock);
    }

    [Fact]
    public void PairsDoNotCrossSessionBoundaries()
    {
        var analyzer = new ActionTimingAnalyzer();

        analyzer.Record(Sample(0, 100, 1, "session-a", First));
        ActionTimingFeature feature = analyzer.Record(Sample(1, 101, 2, "session-b", Second));

        Assert.Null(feature.Pair);
    }

    [Fact]
    public void DelayedMacroPairWithinAnalysisWindowIsRecorded()
    {
        var analyzer = new ActionTimingAnalyzer();

        analyzer.Record(Sample(0, 100, 1, "session", First));
        ActionTimingFeature feature = analyzer.Record(Sample(250, 350, 2, "session", Second));

        Assert.Equal(250, feature.Pair?.GapMs);
    }

    [Fact]
    public void FourActionBurstIsEmittedAsOneCompletedChain()
    {
        var analyzer = new ActionTimingAnalyzer();
        ActionTimingKey fourth = new(ActionTimingKind.Skill, 36, 1);

        analyzer.Record(Sample(0, 100, 1, "session", First));
        analyzer.Record(Sample(80, 180, 2, "session", Second));
        analyzer.Record(Sample(175, 275, 3, "session", Third));
        analyzer.Record(Sample(285, 385, 4, "session", fourth));

        // The next action is outside the burst window and therefore closes it.
        ActionTimingFeature feature = analyzer.Record(Sample(1_000, 1_100, 5, "session", First));

        Assert.NotNull(feature.CompletedChain);
        Assert.Equal(new[] { First, Second, Third, fourth }, feature.CompletedChain!.Actions);
        Assert.Equal(new[] { 80, 95, 110 }, feature.CompletedChain.GapsMs);
        Assert.Equal(285, feature.CompletedChain.TotalDurationMs);
    }

    [Fact]
    public void TrustedClientGapPreventsTcpBatchingFromCreatingPair()
    {
        var analyzer = new ActionTimingAnalyzer();

        analyzer.Record(Sample(0, 100, 1, "session", First));
        ActionTimingFeature feature = analyzer.Record(Sample(5, 600, 2, "session", Second));

        Assert.Null(feature.Pair);
    }

    [Fact]
    public void MissingClientClockDoesNotProducePairEvidence()
    {
        var analyzer = new ActionTimingAnalyzer();
        analyzer.Record(new ActionTimingSample(0, null, 10, "session", First, ActionTimingOutcome.Accepted));

        ActionTimingFeature feature = analyzer.Record(
            new ActionTimingSample(80, null, 12, "session", Second, ActionTimingOutcome.Rejected));

        Assert.Null(feature.Pair);
    }

    private static void PlayPairs(
        ActionTimingAnalyzer analyzer,
        ActionTimingEvidenceAccumulator accumulator,
        string session,
        int count,
        ActionTimingKey first,
        ActionTimingKey second,
        int gapMs)
    {
        for (int i = 0; i < count; i++)
        {
            long start = (session == "session-a" ? 0 : 100_000) + i * 1_000L;
            Record(analyzer, accumulator, start, (uint)start, (ushort)(i * 2), session, first);
            Record(analyzer, accumulator, start + gapMs, (uint)(start + gapMs), (ushort)(i * 2 + 1), session, second);
        }
    }

    private static void Record(
        ActionTimingAnalyzer analyzer,
        ActionTimingEvidenceAccumulator accumulator,
        long serverMs,
        uint clientMs,
        ushort sequence,
        string session,
        ActionTimingKey action)
    {
        accumulator.Record(analyzer.Record(Sample(serverMs, clientMs, sequence, session, action)));
    }

    private static ActionTimingSample Sample(
        long serverMs,
        uint clientMs,
        ushort sequence,
        string session,
        ActionTimingKey action) =>
        new(serverMs, clientMs, sequence, session, action, ActionTimingOutcome.Accepted);
}
