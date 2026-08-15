using DOL.GS.AntiCheat;

namespace DOL.UnitTests.Blackthorn;

public sealed class ActionTimingDetectorTests
{
    private static readonly ActionTimingKey[] Macro =
    {
        new(ActionTimingKind.Skill, 1, 0),
        new(ActionTimingKind.Skill, 2, 0),
        new(ActionTimingKind.Spell, 9, 44),
        new(ActionTimingKind.Skill, 3, 0),
        new(ActionTimingKind.Skill, 4, 0)
    };

    [Fact]
    public void HumanSpacedActionsDoNotAccrueSuspicion()
    {
        var detector = new ActionTimingDetector();
        ActionTimingObservation? observation = null;

        for (ushort i = 0; i < 20; i++)
            observation = detector.Record(Sample(i * 90L, (uint)(i * 90), i, Macro[i % Macro.Length]));

        Assert.NotNull(observation);
        Assert.False(observation.AlertRaised);
        Assert.Equal(0, detector.Score);
    }

    [Fact]
    public void OneRapidBurstIsEvidenceButNotAnAlert()
    {
        var detector = new ActionTimingDetector();
        ActionTimingObservation observation = PlayBurst(detector, 0, 0, 1);

        Assert.False(observation.AlertRaised);
        Assert.InRange(detector.Score, 2.9, 3.1);
    }

    [Fact]
    public void RepeatedClientTimedMacroSequenceRaisesAlert()
    {
        var detector = new ActionTimingDetector();
        PlayBurst(detector, 0, 0, 1);
        PlayBurst(detector, 1_000, 1_000, 20);
        ActionTimingObservation observation = detector.Record(Sample(2_000, 2_000, 40, Macro[0]));

        Assert.True(observation.AlertRaised);
        Assert.True(observation.BurstCompleted);
        Assert.Equal("repeated burst signature", observation.Reason);
        Assert.True(observation.Score >= 8);
    }

    [Fact]
    public void TwoActionPairsAreNotBursts()
    {
        var detector = new ActionTimingDetector();
        ushort sequence = 1;
        for (int pair = 0; pair < 10; pair++)
        {
            long start = pair * 500L;
            detector.Record(Sample(start, (uint)start, sequence++, Macro[0]));
            detector.Record(Sample(start + 10, (uint)(start + 10), sequence++, Macro[1]));
        }

        Assert.Equal(0, detector.Score);
    }

    [Fact]
    public void ClientClockWrapPreservesSmallGaps()
    {
        var detector = new ActionTimingDetector();
        uint tick = uint.MaxValue - 12;
        detector.Record(Sample(0, tick, 1, Macro[0]));
        detector.Record(Sample(10, unchecked(tick + 10), 2, Macro[1]));
        ActionTimingObservation observation = detector.Record(Sample(20, unchecked(tick + 20), 3, Macro[2]));

        Assert.Equal(3, observation.BurstSize);
        Assert.True(observation.UsedClientClock);
        Assert.Equal(20, observation.BurstDurationMs);
    }

    [Fact]
    public void CommandsParticipateInMixedBurstSignatures()
    {
        var detector = new ActionTimingDetector();
        detector.Record(Sample(0, 0, 1, Macro[0]));
        detector.Record(Sample(10, 10, 2, new ActionTimingKey(ActionTimingKind.Command, 0, 0, "assist")));
        ActionTimingObservation observation = detector.Record(Sample(20, 20, 3, Macro[2]));

        Assert.Equal(3, observation.BurstSize);
        Assert.Equal("K:01:00>C:assist>P:09:2C", observation.Signature);
    }

    private static ActionTimingObservation PlayBurst(
        ActionTimingDetector detector,
        long serverStart,
        uint clientStart,
        ushort sequenceStart)
    {
        ActionTimingObservation? observation = null;
        for (int i = 0; i < Macro.Length; i++)
            observation = detector.Record(Sample(serverStart + i * 10L, clientStart + (uint)(i * 10), (ushort)(sequenceStart + i), Macro[i]));

        return observation!;
    }

    private static ActionTimingSample Sample(long serverMs, uint clientMs, ushort sequence, ActionTimingKey action) =>
        new(serverMs, clientMs, sequence, action);
}
