using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;

namespace DOL.UnitTests.Blackthorn;

public sealed class DarknessFallsGroupDropTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void GroupDrop_CanSuitEitherClassRegardlessOfKillingPlayer(bool shamanKills, int selectedIndex)
    {
        TestPlayer caster = Player(false);
        TestPlayer shaman = Player(true);
        SetGroup(caster, shaman);
        GameNPC mob = Npc();
        BTPlayer selected = DarknessFallsMerchantDropService.SelectLootPlayer(
            mob, shamanKills ? shaman : caster, max =>
            {
                Assert.Equal(1, max);
                return selectedIndex;
            });
        Assert.Same(selectedIndex == 0 ? caster : shaman, selected);

        DbItemTemplate cloth = new() { Id_nb = "cloth", Object_Type = (int)eObjectType.Cloth };
        DbItemTemplate chain = new() { Id_nb = "chain", Object_Type = (int)eObjectType.Chain };
        Dictionary<string, List<DbItemTemplate>> catalog = new() { ["EmeraldSeal"] = [cloth, chain] };
        DbItemTemplate item = DarknessFallsMerchantDropService.SelectDrop(
            ["EmeraldSeal"], selected, catalog, _ => 0);
        Assert.Same(selectedIndex == 0 ? cloth : chain, item);
    }

    [Fact]
    public void GroupDrop_ExcludesDistantInactiveAndForeignRealmMembers()
    {
        TestPlayer caster = Player(false);
        TestPlayer distant = Player(true);
        distant.X = WorldMgr.MAX_EXPFORKILL_DISTANCE + 1;
        TestPlayer inactive = Player(true);
        inactive.ObjectState = GameObject.eObjectState.Inactive;
        TestPlayer foreign = Player(true);
        foreign.Realm = eRealm.Albion;
        TestPlayer otherRegion = Player(true);
        otherRegion.CurrentRegion = new Region(new RegionData { Id = 1, Name = "test", Mobs = [] });
        SetGroup(caster, distant, inactive, foreign, otherRegion);

        Assert.Same(caster, DarknessFallsMerchantDropService.SelectLootPlayer(Npc(), caster, max =>
        {
            Assert.Equal(0, max);
            return 0;
        }));
    }

    [Fact]
    public void GroupDrop_WithNoNearbyMembersDoesNotSelectARemotePlayer()
    {
        TestPlayer caster = Player(false);
        caster.X = WorldMgr.MAX_EXPFORKILL_DISTANCE + 1;
        SetGroup(caster);
        Assert.Null(DarknessFallsMerchantDropService.SelectLootPlayer(Npc(), caster,
            _ => throw new InvalidOperationException("No eligible players")));
    }

    [Fact]
    public void PetKill_CanSelectOwnersNonDamagingGroupMember()
    {
        TestPlayer caster = Player(false);
        TestPlayer shaman = Player(true);
        SetGroup(caster, shaman);
        GameNPC pet = Npc(caster);

        Assert.Same(shaman, DarknessFallsMerchantDropService.SelectLootPlayer(Npc(), pet, _ => 1));
    }

    [Fact]
    public void SoloKill_KeepsTheKillingPlayer()
    {
        TestPlayer player = Player(true);
        Assert.Same(player, DarknessFallsMerchantDropService.SelectLootPlayer(Npc(), player,
            _ => throw new InvalidOperationException("Solo kills do not need a party roll")));
        Assert.Null(DarknessFallsMerchantDropService.SelectLootPlayer(Npc(), Npc(), _ => 0));
    }

    private static GameNPC Npc(GamePlayer? owner = null)
    {
        // Avoid starting NPC brains and stat calculators outside a running game server.
        var npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
        typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(npc, new System.Collections.ArrayList());
        if (owner != null)
            typeof(GameNPC).GetField("m_ownBrain", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(npc, new ControlledMobBrain(owner));
        return npc;
    }

    private static TestPlayer Player(bool shaman)
    {
        var player = (TestPlayer)RuntimeHelpers.GetUninitializedObject(typeof(TestPlayer));
        typeof(GameLiving).GetField("<TempProperties>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(player, new PropertyCollection());
        player.Realm = eRealm.Midgard;
        player.Level = 30;
        player.ArmorLevel = shaman ? ArmorLevel.Chain : ArmorLevel.Cloth;
        player.Class = shaman ? new ClassShaman() : new ClassSpiritmaster();
        player.ObjectState = GameObject.eObjectState.Active;
        return player;
    }

    private static void SetGroup(params TestPlayer[] players)
    {
        Group group = new(players[0]);
        var members = (List<GameLiving>)typeof(Group)
            .GetField("_groupMembers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(group)!;
        foreach (TestPlayer player in players)
        {
            members.Add(player);
            player.Group = group;
        }
    }

    private sealed class TestPlayer : BTPlayer
    {
        public TestPlayer() : base(null!, null!) { }
        public override eRealm Realm { get; set; }
        public override byte Level { get; set; }
        public int ArmorLevel { get; set; }
        public ICharacterClass Class { get; set; } = null!;
        public override int BestArmorLevel => ArmorLevel;
        public override ICharacterClass CharacterClass => Class;
    }
}
