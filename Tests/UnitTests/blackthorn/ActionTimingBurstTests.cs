using System;
using System.Collections.Generic;
using System.Text.Json;
using DOL.GS.AntiCheat;

namespace DOL.UnitTests.Blackthorn;

public sealed class ActionTimingBurstTests
{
    private static readonly ActionTimingKey Style = new(ActionTimingKind.Skill, 1, 1, "Annihilation", "S:9:1");
    private static readonly ActionTimingKey Backup = new(ActionTimingKind.Skill, 2, 1, "Doublefrost", "S:9:2");
    private static readonly ActionTimingKey Nuke = new(ActionTimingKind.Spell, 3, 1, "Lifetap", "P:3");
    private static readonly ActionTimingKey Face = new(ActionTimingKind.Command, 0, 0, "face", "C:face");

    [Fact]
    public void OneKeySendingThreeActionsIsFlaggedOnceItRepeats()
    {
        var player = new Player();
        for (int press = 0; press < 30; press++)
            player.Press(press * 1_500u, 0, Style, Backup, Nuke);
        player.Finish();

        Assert.Equal(30, player.Bursts.Count);
        Assert.All(player.Bursts, burst => Assert.Equal("S:9:1 → S:9:2 → P:3", burst.Signature));
        ActionTimingBurstAssessment last = player.Assessments[^1];
        Assert.True(last.OneKeyLike);
        Assert.Equal(1, last.TightRate);
        Assert.Equal(1, last.DominantOrderShare);
        Assert.Contains("at key-script speed, in the same order", last.Reason);
        Assert.Equal(1, last.Coverage);
        Assert.False(player.Assessments[ActionTimingBurstModel.MinimumBurstCount - 2].OneKeyLike);
        Assert.True(player.Assessments[ActionTimingBurstModel.MinimumBurstCount - 1].OneKeyLike);
    }

    [Fact]
    public void HeldKeyRepeatsTheSameBurstInsteadOfOneLongRun()
    {
        var player = new Player();
        // Key repeat every 32 ms, two actions 16 ms apart: every gap is inside the burst window.
        for (int repeat = 0; repeat < 40; repeat++)
            player.Press((uint)(repeat * 32), 16, Style, Backup);
        player.Finish();

        Assert.Equal(40, player.Bursts.Count);
        Assert.All(player.Bursts, burst => Assert.Equal(2, burst.Actions.Length));
        Assert.True(player.Assessments[^1].OneKeyLike);
    }

    [Fact]
    public void TwoKeysRolledByHandAreNotBursts()
    {
        var player = new Player();
        int[] gaps = { 90, 95, 120, 84, 88, 150, 93, 110 };
        for (int press = 0; press < 40; press++)
            player.Press(press * 1_500u, gaps[press % gaps.Length], Style, Backup);
        player.Finish();

        Assert.Empty(player.Bursts);
    }

    [Fact]
    public void ShufflingTheOrderDoesNotHideTheKey()
    {
        var player = new Player();
        ActionTimingKey[][] orders =
        {
            new[] { Style, Backup, Nuke }, new[] { Nuke, Style, Backup }, new[] { Backup, Nuke, Style },
            new[] { Style, Nuke, Backup }, new[] { Backup, Style, Nuke }, new[] { Nuke, Backup, Style },
        };
        for (int press = 0; press < 60; press++)
            player.Press(press * 1_500u, 16, orders[press % orders.Length]);
        player.Finish();

        Assert.Equal(60, player.Bursts.Count);
        ActionTimingBurstAssessment last = player.Assessments[^1];
        Assert.True(last.OneKeyLike);
        Assert.Equal(60, last.BurstCount);
        Assert.InRange(last.DominantOrderShare, 0.15, 0.2);
        Assert.Contains("in shuffled order", last.Reason);
        Assert.True(player.Assessments[ActionTimingBurstModel.MinimumBurstCount - 1].OneKeyLike);
    }

    [Fact]
    public void ScriptWithShortPausesIsFlaggedToo()
    {
        var player = new Player();
        int[] pauses = { 31, 47, 62, 47, 79, 32, 63, 46 };
        for (int press = 0; press < 40; press++)
            player.Press(press * 1_500u, pauses[press % pauses.Length], Style, Backup, Nuke);
        player.Finish();

        ActionTimingBurstAssessment last = player.Assessments[^1];
        Assert.True(last.OneKeyLike);
        Assert.InRange(last.TightRate, 0.55, 0.7);
        Assert.Contains("with short pauses", last.Reason);
    }

    [Fact]
    public void HandMashThatOnlySometimesLandsTogetherIsNotOneKeyLike()
    {
        var player = new Player();
        // Three fingers at once: frames collapse some keys, others arrive late.
        for (int press = 0; press < 90; press++)
        {
            switch (press % 3)
            {
                case 0: player.Press(press * 1_500u, 31, Style, Backup, Nuke); break;
                case 1: player.Press(press * 1_500u, 16, Backup, Style); player.Press(press * 1_500u + 140, 0, Nuke); break;
                default: player.Press(press * 1_500u, 110, Style, Nuke, Backup); break;
            }
        }
        player.Finish();

        Assert.DoesNotContain(player.Assessments, assessment => assessment.OneKeyLike);
    }

    [Fact]
    public void CoverageUsesTheSecondLeastUsedActionOfThreeOrMore()
    {
        Assert.Equal(30, ActionTimingBurstModel.ReferenceCount(new[] { 45, 30 }));
        Assert.Equal(45, ActionTimingBurstModel.ReferenceCount(new[] { 45, 30, 46 }));
        Assert.Equal(40, ActionTimingBurstModel.ReferenceCount(new[] { 90, 40, 40, 40 }));

        // A mash that often loses one key: that key alone must not make the set look bound.
        var player = new Player();
        for (int press = 0; press < 60; press++)
        {
            if (press % 2 == 0) player.Press(press * 1_500u, 16, Style, Backup, Nuke);
            else player.Press(press * 1_500u, 16, Style, Backup);
        }
        player.Finish();
        Assert.DoesNotContain(player.Assessments, assessment => assessment.OneKeyLike);

        // A key script whose first action is also on a key of its own is still flagged.
        var scripted = new Player();
        for (int press = 0; press < 40; press++)
        {
            scripted.Press(press * 3_000u, 16, Style, Backup, Nuke);
            scripted.Press(press * 3_000u + 1_500, 0, Style);
        }
        scripted.Finish();
        Assert.True(scripted.Assessments[^1].OneKeyLike);
    }

    [Fact]
    public void SyntheticKeyPressesFlagAScriptThatLosesKeys()
    {
        // Measured with a real AutoHotkey script: 28 full bursts in 44 presses, the rest lost one key.
        const int Bursts = 28, Tight = 28, TopOrder = 28, Reference = 36;
        ActionTimingBurstAssessment timingOnly = ActionTimingBurstModel.Evaluate("set", "sig", 3, Bursts, Tight, TopOrder, Reference, 0);
        Assert.False(timingOnly.OneKeyLike);

        ActionTimingBurstAssessment synthetic = ActionTimingBurstModel.Evaluate("set", "sig", 3, Bursts, Tight, TopOrder, Reference, 0, 84, 84, 80, 78);
        Assert.True(synthetic.OneKeyLike);
        Assert.Contains("by short synthetic key presses", synthetic.Reason);
        Assert.Equal(1, synthetic.SyntheticShare);

        // The same bursts from a real keyboard, or with too little key data, are not flagged this way.
        Assert.False(ActionTimingBurstModel.Evaluate("set", "sig", 3, Bursts, Tight, TopOrder, Reference, 0, 84, 0, 80, 78).OneKeyLike);
        Assert.False(ActionTimingBurstModel.Evaluate("set", "sig", 3, Bursts, Tight, TopOrder, Reference, 0, 10, 10, 10, 10).OneKeyLike);
        Assert.False(ActionTimingBurstModel.Evaluate("set", "sig", 3, 19, 19, 19, Reference, 0, 57, 57, 57, 57).OneKeyLike);

        // A person playing through a remote-desktop tool: synthetic presses, but held like a person holds them.
        Assert.False(ActionTimingBurstModel.Evaluate("set", "sig", 3, Bursts, Tight, TopOrder, Reference, 0, 84, 84, 80, 4).OneKeyLike);
        // Synthetic presses without any hold data are not enough either.
        Assert.False(ActionTimingBurstModel.Evaluate("set", "sig", 3, Bursts, Tight, TopOrder, Reference, 0, 84, 84).OneKeyLike);

        // Through the tracker: every other press loses its first key; keys held 16 ms.
        Assert.True(LossyPresses(16).Exists(assessment => assessment.OneKeyLike && assessment.ActionCount == 3));
        // The same presses relayed from a person's hands (about 90 ms holds) are left alone.
        Assert.DoesNotContain(LossyPresses(94), assessment => assessment.OneKeyLike);
    }

    private static List<ActionTimingBurstAssessment> LossyPresses(int holdMs)
    {
        var player = new Player(new ActionTimingKeyTelemetry(holdMs, true, false, true, true));
        for (int press = 0; press < 60; press++)
        {
            if (press % 2 == 0) player.Press(press * 1_500u, 16, Style, Backup, Nuke);
            else player.Press(press * 1_500u, 16, Backup, Nuke);
        }
        player.Finish();
        return player.Assessments;
    }

    [Fact]
    public void PairNeedsHigherCoverageThanThreeActions()
    {
        const int Least = 100;
        Assert.False(ActionTimingBurstModel.Evaluate("set", "sig", 2, 85, 85, 85, Least, 0).OneKeyLike);
        Assert.True(ActionTimingBurstModel.Evaluate("set", "sig", 2, 92, 92, 92, Least, 0).OneKeyLike);
        Assert.True(ActionTimingBurstModel.Evaluate("set", "sig", 3, 85, 85, 85, Least, 0).OneKeyLike);
        Assert.False(ActionTimingBurstModel.Evaluate("set", "sig", 3, 70, 70, 70, Least, 0).OneKeyLike);
    }

    [Fact]
    public void ActionsMostlyUsedAloneAreNotOneKeyLike()
    {
        var player = new Player();
        for (int press = 0; press < 30; press++)
        {
            player.Press(press * 3_000u, 0, Style, Backup);
            player.Press(press * 3_000u + 1_000, 0, Style);
            player.Press(press * 3_000u + 2_000, 0, Backup);
        }
        player.Finish();

        ActionTimingBurstAssessment last = player.Assessments[^1];
        Assert.True(last.HasSufficientEvidence);
        Assert.InRange(last.Coverage, 0.45, 0.55);
        Assert.False(last.OneKeyLike);
    }

    [Fact]
    public void CommandsAreSkippedAndMissingTimestampsBreakTheBurst()
    {
        var tracker = new ActionTimingBurstTracker();
        Assert.Null(tracker.Record(Sample(100, Style)));
        Assert.Null(tracker.Record(Sample(101, Face)));
        Assert.Null(tracker.Record(Sample(102, Backup)));
        ActionTimingBurst burst = tracker.Record(Sample(null, Nuke));
        Assert.Equal(new[] { Style, Backup }, burst.Actions);
        Assert.Equal(new[] { 2 }, burst.GapsMs);
        Assert.Null(tracker.Finish());
    }

    [Fact]
    public void ClientClockWrapStaysInsideOneBurst()
    {
        var tracker = new ActionTimingBurstTracker();
        tracker.Record(Sample(uint.MaxValue - 4, Style));
        tracker.Record(Sample(5, Backup));
        ActionTimingBurst burst = tracker.Finish();
        Assert.Equal(10, burst.SpanMs);
    }

    [Fact]
    public void BucketsKeepBurstTotalsAndAnOrderIndependentSetHash()
    {
        DateTime start = new(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc);
        var accumulator = new ActionTimingBucketAccumulator();
        var forward = new ActionTimingBurst(new[] { Style, Backup }, new[] { 0 }, "session", true);
        var loose = new ActionTimingBurst(new[] { Style, Backup }, new[] { 60 }, "session", false);
        var reversed = new ActionTimingBurst(new[] { Backup, Style }, new[] { 16 }, "session", true);
        foreach (ActionTimingBurst burst in new[] { forward, loose, reversed })
            accumulator.Record(start, "account", "character", "Name",
                new ActionTimingFeature(Sample(1, Style), null, null, burst), countSample: false);

        Assert.Empty(accumulator.DrainBursts(start, false, 5000));
        List<DOL.Database.DbActionTimingBurstBucket> rows = accumulator.DrainBursts(start.AddMinutes(5), false, 5000);
        Assert.Equal(2, rows.Count);
        DOL.Database.DbActionTimingBurstBucket row = rows.Find(r => r.ActionChain == forward.Signature);
        DOL.Database.DbActionTimingBurstBucket other = rows.Find(r => r.ActionChain == reversed.Signature);
        Assert.Equal(2, row.BurstCount);
        Assert.Equal(1, row.AcceptedCount);
        Assert.Equal(1, row.TightCount);
        Assert.Equal(1, row.SameTickCount);
        Assert.Equal(60, row.SpanSumMs);
        Assert.Equal(3600, row.SpanSquareSum);
        Assert.Equal(0, row.MinimumSpanMs);
        Assert.Equal(60, row.MaximumSpanMs);
        Assert.Equal(2, row.ActionCount);
        Assert.Equal(new[] { "Annihilation", "Doublefrost" }, JsonSerializer.Deserialize<string[]>(row.ActionNamesJson));
        Assert.Equal(row.SetHash, other.SetHash);
        Assert.NotEqual(row.BurstHash, other.BurstHash);
        Assert.Equal(0, accumulator.Count);
    }

    [Fact]
    public void KeyHoldsTravelWithTheNextActionAndLandOnTheRightOne()
    {
        var tracker = new ActionTimingBurstTracker();
        var injected = new ActionTimingKeyTelemetry(-1, true, false, true, true);
        ActionTimingSample first = Sample(1000, Style) with { PacketSequence = 10, Key = injected };
        ActionTimingSample second = Sample(1016, Backup) with { PacketSequence = 11, Key = injected with { PreviousHoldMs = 16 } };
        ActionTimingSample third = Sample(1047, Nuke) with { PacketSequence = 12, Key = injected with { PreviousHoldMs = 31 } };
        ActionTimingSample later = Sample(5000, Style) with { PacketSequence = 30, Key = new ActionTimingKeyTelemetry(15, false, true, false, false) };

        tracker.Record(first);
        tracker.SetHold(first.PacketSequence, 16);
        tracker.Record(second);
        tracker.SetHold(second.PacketSequence, 31);
        tracker.Record(third);
        // A hold for some other packet (a command in between) is not pinned on the last action.
        tracker.SetHold(99, 500);
        tracker.SetHold(third.PacketSequence, 15);
        ActionTimingBurst burst = tracker.Record(later);

        Assert.Equal(new[] { 16, 31, 15 }, burst.HoldsMs);
        Assert.Equal(3, burst.KeyPressCount);
        Assert.Equal(3, burst.InjectedCount);

        // Without key telemetry nothing is claimed.
        tracker.Finish();
        tracker.Record(Sample(9000, Style));
        tracker.Record(Sample(9010, Backup));
        ActionTimingBurst plain = tracker.Finish();
        Assert.Equal(new[] { -1, -1 }, plain.HoldsMs);
        Assert.Equal(0, plain.KeyPressCount);
    }

    [Fact]
    public void PairAndChainDataIsOnlyStoredWithThePairModelOn()
    {
        DateTime start = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);
        var pair = new ActionTimingPair(Style, Backup, 16, true, true, "session", true);
        var chain = new ActionTimingChain(new[] { Style, Backup, Nuke }, new[] { 16, 16 }, "session", true);
        var burst = new ActionTimingBurst(new[] { Style, Backup }, new[] { 16 }, "session", true);
        var feature = new ActionTimingFeature(Sample(16, Backup), pair, chain, burst, new ActionTimingHold(Style, 16));

        ActionTimingFeature off = ActionTimingPersistenceService.ForBuckets(feature, pairModelEnabled: false);
        Assert.Null(off.Pair);
        Assert.Null(off.CompletedChain);
        Assert.Same(burst, off.CompletedBurst);
        Assert.Equal(feature.PreviousHold, off.PreviousHold);
        Assert.Equal(feature, ActionTimingPersistenceService.ForBuckets(feature, pairModelEnabled: true));

        var accumulator = new ActionTimingBucketAccumulator();
        accumulator.Record(start, "account", "character", "Name", off);
        accumulator.Drain(start.AddMinutes(5), false, 5000, out var actions, out var pairs, out var chains);
        Assert.Equal(2, actions.Count);   // the action itself and the earlier action its hold belongs to
        Assert.Empty(pairs);
        Assert.Empty(chains);
        Assert.Single(accumulator.DrainBursts(start.AddMinutes(5), false, 5000));
    }

    [Fact]
    public void BucketsKeepHoldStatisticsForActionsAndBursts()
    {
        DateTime start = new(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc);
        var accumulator = new ActionTimingBucketAccumulator();
        var key = new ActionTimingKeyTelemetry(-1, true, false, true, true);
        var burst = new ActionTimingBurst(new[] { Style, Backup }, new[] { 16 }, "session", true)
        {
            HoldsMs = new[] { 0, 31 },
            KeyPressCount = 2,
            InjectedCount = 2
        };
        // Style is used (by key), then Backup arrives carrying Style's hold.
        accumulator.Record(start, "account", "character", "Name",
            new ActionTimingFeature(Sample(1, Style) with { Key = key }, null));
        accumulator.Record(start, "account", "character", "Name",
            new ActionTimingFeature(Sample(17, Backup) with { Key = key with { PreviousHoldMs = 0 } }, null, null, burst,
                new ActionTimingHold(Style, 0)));
        accumulator.Record(start, "account", "character", "Name",
            new ActionTimingFeature(Sample(900, Backup), null, null, null, new ActionTimingHold(Style, 95)));

        accumulator.Drain(start.AddMinutes(5), false, 5000, out var actions, out _, out _);
        DOL.Database.DbActionTimingActionBucket style = actions.Find(a => a.ActionKey == Style.ToString());
        DOL.Database.DbActionTimingActionBucket backup = actions.Find(a => a.ActionKey == Backup.ToString());
        Assert.Equal(1, style.AttemptCount);
        Assert.Equal(1, style.KeyPressCount);
        Assert.Equal(1, style.InjectedCount);
        Assert.Equal(2, style.HoldCount);
        Assert.Equal(95, style.HoldSumMs);
        Assert.Equal(9025, style.HoldSquareSum);
        Assert.Equal(1, style.Hold0Count);
        Assert.Equal(1, style.Hold40To149Count);
        Assert.Equal(2, backup.AttemptCount);
        Assert.Equal(1, backup.KeyPressCount);
        Assert.Equal(0, backup.HoldCount);

        DOL.Database.DbActionTimingBurstBucket row = Assert.Single(accumulator.DrainBursts(start.AddMinutes(5), false, 5000));
        Assert.Equal(2, row.KeyPressCount);
        Assert.Equal(2, row.InjectedCount);
        Assert.Equal(2, row.HoldCount);
        Assert.Equal(31, row.HoldSumMs);
        Assert.Equal(0, row.MinimumHoldMs);
        Assert.Equal(31, row.MaximumHoldMs);
        Assert.Equal(2, row.ShortHoldCount);
    }

    private static ActionTimingSample Sample(uint? clientMs, ActionTimingKey action) =>
        new(clientMs ?? 0, clientMs, 0, "session", action, ActionTimingOutcome.Accepted);

    /// <summary>Feeds samples in the same order as ActionTimingMonitor.</summary>
    private sealed class Player
    {
        private readonly ActionTimingBurstTracker _tracker = new();
        private readonly ActionTimingBurstEvidence _evidence = new();
        private readonly ActionTimingKeyTelemetry? _key;
        private ushort _sequence;

        public Player(ActionTimingKeyTelemetry? key = null) => _key = key;
        public List<ActionTimingBurst> Bursts { get; } = new();
        public List<ActionTimingBurstAssessment> Assessments { get; } = new();

        public void Press(long clientMs, int stepMs, params ActionTimingKey[] actions)
        {
            for (int i = 0; i < actions.Length; i++)
            {
                ActionTimingSample sample = Sample((uint)(clientMs + i * stepMs), actions[i]) with { Key = _key, PacketSequence = ++_sequence };
                if (_key is { PreviousHoldMs: >= 0 } key)
                    _tracker.SetHold((ushort)(_sequence - 1), key.PreviousHoldMs);
                Closed(_tracker.Record(sample));
                _evidence.Count(sample);
            }
        }

        public void Finish() => Closed(_tracker.Finish());

        private void Closed(ActionTimingBurst burst)
        {
            if (burst == null) return;
            Bursts.Add(burst);
            Assessments.Add(_evidence.Record(burst));
        }
    }
}
