using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class GroupLevelSyncPolicyTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void ComputeSyncTargetLevel_NormalGroup_ReturnsLowestLevel()
    {
        byte target = GroupLevelSyncPolicy.ComputeSyncTargetLevel(new byte[] { 50, 20, 30 });

        Assert.Equal((byte) 20, target);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ComputeSyncTargetLevel_TieAtLowest_ReturnsLowestLevel()
    {
        byte target = GroupLevelSyncPolicy.ComputeSyncTargetLevel(new byte[] { 20, 20, 50 });

        Assert.Equal((byte) 20, target);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ComputeSyncTargetLevel_SingleMember_ReturnsZero()
    {
        byte target = GroupLevelSyncPolicy.ComputeSyncTargetLevel(new byte[] { 50 });

        Assert.Equal((byte) 0, target);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ComputeSyncTargetLevel_Empty_ReturnsZero()
    {
        byte target = GroupLevelSyncPolicy.ComputeSyncTargetLevel(System.Array.Empty<byte>());

        Assert.Equal((byte) 0, target);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ComputeSyncTargetLevel_LowestBelowMinimum_ReturnsMinimumSyncLevel()
    {
        byte target = GroupLevelSyncPolicy.ComputeSyncTargetLevel(new byte[] { 50, 5 });

        Assert.Equal((byte) 10, target);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ComputeSyncTargetLevel_AllEqual_ReturnsThatLevel()
    {
        byte target = GroupLevelSyncPolicy.ComputeSyncTargetLevel(new byte[] { 30, 30 });

        Assert.Equal((byte) 30, target);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetMemberTarget_TargetBelowMemberLevel_ReturnsTarget()
    {
        byte target = GroupLevelSyncPolicy.GetMemberTarget(memberRealLevel: 50, syncTargetLevel: 20);

        Assert.Equal((byte) 20, target);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetMemberTarget_TargetEqualsMemberLevel_ReturnsZero()
    {
        byte target = GroupLevelSyncPolicy.GetMemberTarget(memberRealLevel: 20, syncTargetLevel: 20);

        Assert.Equal((byte) 0, target);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetMemberTarget_TargetAboveMemberLevel_ReturnsZero()
    {
        byte target = GroupLevelSyncPolicy.GetMemberTarget(memberRealLevel: 20, syncTargetLevel: 25);

        Assert.Equal((byte) 0, target);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetMemberTarget_TargetIsZero_ReturnsZero()
    {
        byte target = GroupLevelSyncPolicy.GetMemberTarget(memberRealLevel: 20, syncTargetLevel: 0);

        Assert.Equal((byte) 0, target);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_NoCurrentNoTarget_ReturnsNone()
    {
        GroupLevelSyncPolicy.SyncAdjustment adjustment = GroupLevelSyncPolicy.Classify(currentDownLevelTo: 0, memberTarget: 0);

        Assert.Equal(GroupLevelSyncPolicy.SyncAdjustment.None, adjustment);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_NoCurrentWithTarget_ReturnsFreshActivation()
    {
        GroupLevelSyncPolicy.SyncAdjustment adjustment = GroupLevelSyncPolicy.Classify(currentDownLevelTo: 0, memberTarget: 20);

        Assert.Equal(GroupLevelSyncPolicy.SyncAdjustment.FreshActivation, adjustment);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_CurrentWithNoTarget_ReturnsRemove()
    {
        GroupLevelSyncPolicy.SyncAdjustment adjustment = GroupLevelSyncPolicy.Classify(currentDownLevelTo: 20, memberTarget: 0);

        Assert.Equal(GroupLevelSyncPolicy.SyncAdjustment.Remove, adjustment);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_TargetAboveCurrent_ReturnsRising()
    {
        GroupLevelSyncPolicy.SyncAdjustment adjustment = GroupLevelSyncPolicy.Classify(currentDownLevelTo: 20, memberTarget: 25);

        Assert.Equal(GroupLevelSyncPolicy.SyncAdjustment.Rising, adjustment);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_TargetBelowCurrent_ReturnsFalling()
    {
        GroupLevelSyncPolicy.SyncAdjustment adjustment = GroupLevelSyncPolicy.Classify(currentDownLevelTo: 25, memberTarget: 20);

        Assert.Equal(GroupLevelSyncPolicy.SyncAdjustment.Falling, adjustment);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Classify_TargetEqualsCurrent_ReturnsNone()
    {
        GroupLevelSyncPolicy.SyncAdjustment adjustment = GroupLevelSyncPolicy.Classify(currentDownLevelTo: 20, memberTarget: 20);

        Assert.Equal(GroupLevelSyncPolicy.SyncAdjustment.None, adjustment);
    }
}
