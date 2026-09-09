using DOL.GS;
using DOL.GS.AntiCheat;

namespace DOL.UnitTests.Blackthorn;

public sealed class ActionTimingIdentityTests
{
    [Fact]
    public void QueueStaysBoundedAndCountsDroppedObservations()
    {
        var queue = new ActionTimingQueue<int>(2);
        Assert.True(queue.Enqueue(1)); Assert.True(queue.Enqueue(2)); Assert.False(queue.Enqueue(3));
        Assert.Equal(1, queue.Dropped);
        Assert.True(queue.TryDequeue(out int first)); Assert.Equal(1, first);
        Assert.True(queue.Enqueue(4));
    }

    [Fact]
    public void StableIdentityDoesNotChangeWhenPacketIndexChanges()
    {
        var first = new ActionTimingKey(ActionTimingKind.Skill, 39, 1, "Backstab II", "S:4:100");
        var reindexed = new ActionTimingKey(ActionTimingKind.Skill, 42, 1, "Backstab II", "S:4:100");
        Assert.Equal(first, reindexed);
        Assert.Equal(first.GetHashCode(), reindexed.GetHashCode());
        Assert.NotEqual(first.PacketKey, reindexed.PacketKey);
        Assert.Equal("S:4:100", first.ToString());
        Assert.NotEqual(first, first with { StableId = "S:5:100" });
    }

    [Fact]
    public void AbilityRankChangeRefreshesCachedIdentity()
    {
        var skill = new NamedSkill("test-ability", "Test", 1, 0, 1, 0);
        string first = ActionTimingIdentity.Resolve(skill);
        skill.Level = 2;
        Assert.NotEqual(first, ActionTimingIdentity.Resolve(skill));
    }

    [Fact]
    public void FinishEmitsTrailingChainAndBreaksTheNextPair()
    {
        var analyzer = new ActionTimingAnalyzer();
        var key = new ActionTimingKey(ActionTimingKind.Skill, 1, 1);
        for (ushort i = 0; i < 3; i++) analyzer.Record(new ActionTimingSample(i * 16, (uint)(i * 16), i, "s", key, ActionTimingOutcome.Accepted));
        Assert.Equal(3, analyzer.Finish().Actions.Length);
        Assert.Null(analyzer.Record(new ActionTimingSample(48, 48, 3, "s", key, ActionTimingOutcome.Accepted)).Pair);
        Assert.Null(analyzer.Finish());
    }
}
