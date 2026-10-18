using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class VeilDustEligibilityTests
{
    [Theory]
    [InlineData(false, false, false, 10)]
    [InlineData(true, false, false, 0)]
    [InlineData(true, true, false, 10)]
    [InlineData(true, true, true, 20)]
    [InlineData(false, true, false, 20)]
    [InlineData(false, true, true, 20)]
    [Trait("Category", "Unit")]
    public void DropChance_UsesEligibilityAndGroupComposition(bool downleveled, bool grouped, bool naturalMember, int expected)
    {
        GamePlayer player = CreatePlayer(downleveled);
        if (grouped)
            SetGroup(player, CreatePlayer(!naturalMember));

        Assert.Equal(expected, VeilDustLootGen.GetDropChancePercent(10, false, player));
        Assert.Equal(expected > 0, VeilDustLootGen.CanEarnVeilDust(player));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void LoneGroupMember_DoesNotQualifyAsGrouped()
    {
        GamePlayer player = CreatePlayer(true);
        SetGroup(player);

        Assert.False(VeilDustLootGen.CanEarnVeilDust(player));
        Assert.Equal(0, VeilDustLootGen.GiveChestReward(player, 1));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void LeavingGroup_RemovesDownleveledEligibility()
    {
        GamePlayer player = CreatePlayer(true);
        SetGroup(player, CreatePlayer(false));
        Assert.True(VeilDustLootGen.CanEarnVeilDust(player));

        player.Group = null;
        Assert.False(VeilDustLootGen.CanEarnVeilDust(player));
        Assert.Equal(0, VeilDustLootGen.GiveChestReward(player, 1));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GroupBonus_DoublesOnceAndDoesNotCreateIneligibleDrops()
    {
        GamePlayer player = CreatePlayer(true);
        SetGroup(player, CreatePlayer(false), CreatePlayer(false));

        Assert.Equal(100, VeilDustLootGen.GetDropChancePercent(10, true, player));
        Assert.Equal(10, VeilDustLootGen.GetDropChancePercent(20, false, player));
        Assert.Equal(0, VeilDustLootGen.GetDropChancePercent(50, false, player));
        Assert.Equal(0, VeilDustLootGen.GetDropChancePercent(51, true, player));
    }

    private static GamePlayer CreatePlayer(bool downleveled)
    {
        var player = (TestPlayer)RuntimeHelpers.GetUninitializedObject(typeof(TestPlayer));
        player.Level = 50;
        player.DownLevelTo = downleveled ? (byte)10 : (byte)0;
        return player;
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void StaleGroupReference_DoesNotGrantEligibilityOrBonus()
    {
        GamePlayer outsider = CreatePlayer(true);
        GamePlayer member = CreatePlayer(false);
        SetGroup(member, CreatePlayer(false));
        outsider.Group = member.Group;

        Assert.False(VeilDustLootGen.CanEarnVeilDust(outsider));
        Assert.Equal(0, VeilDustLootGen.GetDropChancePercent(10, false, outsider));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NpcCompanion_DoesNotCountAsAnotherPlayer()
    {
        GamePlayer player = CreatePlayer(true);
        SetGroup(player);
        var members = (List<GameLiving>)typeof(Group).GetField("_groupMembers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player.Group)!;
        members.Add((GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC)));

        Assert.False(VeilDustLootGen.CanEarnVeilDust(player));
        Assert.Equal(0, VeilDustLootGen.GetDropChancePercent(10, false, player));
    }

    private static void SetGroup(GamePlayer player, params GamePlayer[] companions)
    {
        var group = new Group(player);
        var members = (List<GameLiving>)typeof(Group).GetField("_groupMembers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(group)!;
        members.Add(player);
        player.Group = group;
        foreach (GamePlayer companion in companions)
        {
            members.Add(companion);
            companion.Group = group;
        }
    }

    private sealed class TestPlayer : GamePlayer
    {
        public TestPlayer() : base(null!, null!) { }
        public override byte Level { get; set; }
    }
}
