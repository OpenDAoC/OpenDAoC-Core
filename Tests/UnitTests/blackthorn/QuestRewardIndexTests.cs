using DOL.Database;
using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

public sealed class QuestRewardIndexTests
{
    [Fact]
    public void UuidTakesPrecedenceOverNumericIdAndKeepsSourceOrder()
    {
        var legacy = new DBRewardQuestReward { QuestID = 42 };
        var code = new DBRewardQuestReward { QuestID = 99, DataQuestCode = "quest-a", IsOptional = true };
        var wrongCode = new DBRewardQuestReward { QuestID = 42, DataQuestCode = "quest-b" };
        var whitespace = new DBRewardQuestReward { QuestID = 42, DataQuestCode = " " };
        var index = new QuestRewardIndex(new[] { code, wrongCode, legacy, null!, whitespace });

        Assert.Equal(new[] { code, legacy, whitespace }, index.GetRewards(42, "quest-a"));
        Assert.Equal(new[] { legacy, whitespace }, index.GetRewards(42, "QUEST-A"));
        Assert.Equal(new[] { legacy, whitespace }, index.GetRewards(42, null!));
        Assert.Empty(index.GetRewards(99, null!));
    }

    [Fact]
    public void NewSnapshotDoesNotChangeOldIndex()
    {
        var oldReward = new DBRewardQuestReward { QuestID = 42 };
        var newReward = new DBRewardQuestReward { QuestID = 42 };
        var source = new List<DBRewardQuestReward> { oldReward };
        var before = new QuestRewardIndex(source);
        source.Clear();
        source.Add(newReward);
        var after = new QuestRewardIndex(source);
        Assert.Same(oldReward, Assert.Single(before.GetRewards(42, null!)));
        Assert.Same(newReward, Assert.Single(after.GetRewards(42, null!)));
    }
}
