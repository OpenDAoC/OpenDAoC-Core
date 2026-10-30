using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Keeps;
using DOL.GS.Spells;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void TravellingGroupHelpsAnAttackedFollowerFarOutsideTheLeadersScan()
    {
        using var world = new RetaliationWorld(8);
        world.Enemy.OnPositionUpdateFromPacket(new Vector3(60_000, 60_000, 0));
        BotPlayer victim = world.Party.Members[7];
        victim.OnPositionUpdateFromPacket(new Vector3(36_000, 30_000, 0));
        GameNPC mob = AddMob(world.Region, "remote follower attacker", 50, 36_100, 30_000);
        try
        {
            world.Party.SetActivity(BotActivity.TravellingToSpot, "regression: on the way to camp");
            mob.TargetObject = victim;
            victim.OnAttackedByEnemy(RetaliationWorld.Attack(mob, victim));
            foreach (BotPlayer bot in world.Party.Members)
                Assert.Same(mob, bot.Brain.PickTarget(world.Party.Leader));
            Assert.False(world.Party.IsBeingBroughtBack(mob));
            Assert.False(world.Party.ShouldBringBack(world.Party.Leader, mob, out _));
            // Actual attack history still identifies the threat if a ranged mob clears its target.
            mob.TargetObject = null;
            world.Party.InvalidateThreats();
            Assert.Same(mob, world.Party.Leader.Brain.PickTarget(world.Party.Leader));
        }
        finally { mob.Delete(); }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void HurtBotsFightOverpoweringAttackersInsteadOfFleeingOrReturningToCamp(int size)
    {
        using var world = new RetaliationWorld(size);
        world.Enemy.OnPositionUpdateFromPacket(new Vector3(60_000, 60_000, 0));
        foreach (BotPlayer bot in world.Party.Members) bot.Role = BotRole.Melee;
        BotPlayer victim = world.Party.Members[0];
        victim.Health = Math.Max(1, victim.MaxHealth / 5);
        GameNPC mob = AddMob(world.Region, "overpowering attacker", 50, 30_100, 30_000);
        try
        {
            mob.TargetObject = victim;
            world.Party.Retreat(mob, TestWorld.GameLoopTime, 8000); // Existing retreat state must not block the defence.
            victim.OnAttackedByEnemy(RetaliationWorld.Attack(mob, victim));
            int attacked = 0;
            int all = (1 << size) - 1;
            for (int step = 0; step < 100 && attacked != all; step++)
            {
                TestWorld.Tick(50);
                BotService.Instance.Tick();
                for (int index = 0; index < size; index++)
                {
                    BotPlayer bot = world.Party.Members[index];
                    if (bot.TargetObject == mob && bot.attackComponent.AttackState) attacked |= 1 << index;
                }
            }
            Assert.Equal(all, attacked);
            foreach (BotPlayer bot in world.Party.Members) Assert.DoesNotContain("running from", bot.Brain.LastTactic ?? "");
        }
        finally { mob.Delete(); }
    }

    private sealed class GuardAggroProbe : GuardBrain
    {
        internal void Scan() => CheckPlayerAggro();
    }

    [Fact]
    public void GuardsAggroEnemyBotsWhenNoRealClientCanAnswerTheirLosCheck()
    {
        using var world = new RetaliationWorld(1);
        world.Observer.OnPositionUpdateFromPacket(new Vector3(60_000, 60_000, 0));
        world.Enemy.OnPositionUpdateFromPacket(new Vector3(60_000, 60_000, 0));
        var brain = new GuardAggroProbe();
        GameNPC guard = new() { Name = "test relic guard", Realm = eRealm.Midgard, Level = 90 };
        guard.SetOwnBrain(brain);
        TestWorld.AddNpc(guard, world.Region, 30_100, 30_000);
        try
        {
            Assert.True(brain.CanAggroTarget(world.Party.Leader));
            brain.Scan();
            Assert.True(brain.GetBaseAggroAmount(world.Party.Leader) > 0);
            Assert.Equal(0, brain.PendingAggroLosCheckCount);
        }
        finally { guard.Delete(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastersChooseAnotherSpellWhileAnEquivalentDotIsActiveAndReuseItAfterExpiry(bool pointBlank)
    {
        using var world = new RetaliationWorld(1);
        BotPlayer bot = world.Party.Leader;
        world.Enemy.OnPositionUpdateFromPacket(new Vector3(bot.X + 100, bot.Y, bot.Z));
        var line = new SpellLine("bot-dot-test", "bot-dot-test", "bot-dot-test", true);
        Spell CreateDot(int id) => new(new DbSpell { SpellID = id, Name = "test dot", Type = "DamageOverTime", Target = "Enemy",
            Damage = 10, DamageType = (int)eDamageType.Body, Duration = 60, Frequency = 30, CastTime = 2,
            Range = pointBlank ? 0 : 1500, Radius = pointBlank ? 350 : 0 }, 1);
        Spell applied = CreateDot(70001);
        Spell candidate = CreateDot(70002); // Different rank/ID, same native DoT stacking family.
        Spell direct = new(new DbSpell { SpellID = 70003, Name = "test nuke", Type = "DirectDamage", Target = "Enemy",
            Damage = 1, DamageType = (int)eDamageType.Body, CastTime = 2, Range = 1500 }, 1);
        var nukes = (List<(Spell, SpellLine)>)typeof(BotBrain).GetField("_nukes", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(bot.Brain)!;
        var pbaes = (List<(Spell, SpellLine)>)typeof(BotBrain).GetField("_pbaes", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(bot.Brain)!;
        nukes.Clear(); pbaes.Clear();
        (pointBlank ? pbaes : nukes).Add((candidate, line));
        nukes.Add((direct, line));
        TestWorld.Tick(50);
        world.Party.RecordPlayerAttack(bot, RetaliationWorld.Attack(world.Enemy, bot));
        world.Enemy.LastAttackTickPvP = TestWorld.GameLoopTime;
        var initial = bot.Brain.BestDamageSpell(world.Enemy, false);
        Assert.True(initial?.Spell == candidate, $"pbae={pointBlank}; enemy count={world.Party.CountPlayerAggressorsNear(bot, bot, 245, false)}; combat={world.Enemy.InCombat}; distance={bot.GetDistanceTo(world.Enemy)}; dot power={candidate.Power}; mana={bot.Mana}; dot damage={candidate.Damage}; duration={candidate.Duration}; frequency={candidate.Frequency}; selected={initial?.Spell.Name}");
        var handler = new DoTSpellHandler(bot, applied, line);
        ECSGameSpellEffect effect = handler.CreateECSEffect(new(world.Enemy, 60_000, 1, handler));
        TestWorld.Tick(0);
        Assert.True(effect.IsActive);
        Assert.True(BotBrain.HasDamageOverTimeEffect(world.Enemy, candidate));
        Assert.Same(direct, bot.Brain.BestDamageSpell(world.Enemy, false)!.Value.Spell);
        effect.End();
        TestWorld.Tick(0);
        Assert.False(BotBrain.HasDamageOverTimeEffect(world.Enemy, candidate));
        Assert.Same(candidate, bot.Brain.BestDamageSpell(world.Enemy, false)!.Value.Spell);
    }

    [Fact]
    public void FrontierRespawnChoosesNearestFriendlyUnsiegedKeepThenBorderKeep()
    {
        Region region = EnsureWorld();
        var origin = new WorldPoint(region.ID, new Vector3(30_000, 30_000, 0));
        GameKeep Keep(int id, eRealm realm, int x) => new() { CurrentRegion = region,
            DBKeep = new DbKeep { KeepID = id, Name = "test keep " + id, Realm = (byte)realm, Region = region.ID, X = x, Y = 30_000, Z = 0, BaseLevel = 50 } };
        GameKeep enemy = Keep(1, eRealm.Midgard, 30_100);
        GameKeep besieged = Keep(2, eRealm.Albion, 30_200);
        typeof(AbstractGameKeep).GetField("m_lastAttackedByEnemyTick", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(besieged, TestWorld.GameLoopTime + 1);
        Assert.True(besieged.IsUnderSiege);
        GameKeep friendly = Keep(3, eRealm.Albion, 32_000);
        GameKeep farther = Keep(4, eRealm.Albion, 35_000);
        var borders = new[] {
            new DbTeleport { Realm = (int)eRealm.Albion, RegionID = region.ID, TeleportID = "near border", X = 40_000, Y = 30_000 },
            new DbTeleport { Realm = (int)eRealm.Albion, RegionID = region.ID, TeleportID = "far border", X = 50_000, Y = 30_000 }
        };
        WorldPoint? keep = BotFrontierRespawn.Select(origin, eRealm.Albion, new[] { enemy, besieged, farther, friendly }, borders);
        Assert.Equal(32_000, keep!.Value.Position.X);
        WorldPoint? border = BotFrontierRespawn.Select(origin, eRealm.Albion, new[] { enemy, besieged }, borders);
        Assert.Equal(40_000, border!.Value.Position.X);
        Assert.Null(BotFrontierRespawn.Select(origin, eRealm.Hibernia, new[] { enemy, besieged }, borders));
    }
    [Fact]
    public void FrontierSpawnsStayAtTheCommandPositionWhileDeathDestinationsUseKeeps()
    {
        EnsureWorld();
        Region region = TestWorld.CreateRegion(11); // Native OF zone classification.
        GamePlayer observer = CreateQuestObserver(region);
        FieldInfo managerField = typeof(GameServer).GetField("m_keepManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
        FieldInfo teleportsField = typeof(WorldMgr).GetField("m_teleportLocations", BindingFlags.Static | BindingFlags.NonPublic)!;
        object oldManager = managerField.GetValue(GameServer.Instance);
        object oldTeleports = teleportsField.GetValue(null);
        var manager = new DefaultKeepManager();
        GameKeep keep = new() { CurrentRegion = region, DBKeep = new DbKeep { KeepID = 850, Name = "safe test keep",
            Realm = (byte)eRealm.Albion, Region = region.ID, X = 32_000, Y = 30_000, Z = 0, BaseLevel = 50 } };
        manager.Keeps.Add(850, keep);
        teleportsField.SetValue(null, new Dictionary<eRealm, Dictionary<string, DbTeleport>> {
            [eRealm.Albion] = new() { [":Castle Sauvage"] = new DbTeleport { Type = "", TeleportID = "Castle Sauvage",
                Realm = (int)eRealm.Albion, RegionID = region.ID, X = 40_000, Y = 30_000, Z = 0 } }
        });
        managerField.SetValue(GameServer.Instance, manager);
        BotParty spawned = null;
        try
        {
            Assert.True(BotFrontierRespawn.TryResolve(new WorldPoint(region.ID, new(30_000, 30_000, 0)), eRealm.Albion, out WorldPoint initial));
            Assert.Equal(32_000, initial.Position.X);
            Assert.True(AutoBotManager.TrySpawn(observer, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out spawned, out string message), message);
            Assert.Equal(30_000, spawned.Row.TownX);
            Assert.InRange(spawned.Leader.X, 29_800, 30_200);
            manager.Keeps.Clear();
            Assert.Equal(40_000, spawned.SafeSpotFor(spawned.Leader).Position.X);
            EnterWorld(spawned.Leader);
            spawned.Leader.OnPositionUpdateFromPacket(new Vector3(31_000, 30_000, 0));
            string name = spawned.Leader.Name;
            AutoBotManager.Despawn(spawned, deactivate: true);
            Assert.True(AutoBotManager.TryRestore(name, out message), message);
            spawned = AutoBotManager.Find(name);
            Assert.NotNull(spawned);
            Assert.InRange(spawned.Leader.X, 30_800, 31_200);
        }
        finally
        {
            if (spawned != null) AutoBotManager.Delete(spawned);
            managerField.SetValue(GameServer.Instance, oldManager);
            teleportsField.SetValue(null, oldTeleports);
            RetaliationWorld.RemoveObserver(observer);
        }
    }

    [Fact]
    public void FrontierRegionFlagDoesNotRelocateBotsFromPveStarterZones()
    {
        Region region = EnsureWorld();
        bool previous = region.IsFrontier;
        try
        {
            region.IsFrontier = true;
            Assert.False(BotFrontierRespawn.IsFrontier(region.GetZone(30_000, 30_000)));
            Assert.True(BotFrontierRespawn.IsFrontier(TestWorld.CreateRegion(11).GetZone(30_000, 30_000)));
            Assert.False(BotFrontierRespawn.IsFrontier(TestWorld.CreateRegion(250).GetZone(30_000, 30_000)));
        }
        finally { region.IsFrontier = previous; }
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(50, true)]
    public void TravelAvoidsOnlyUnengagedOverpoweringMobsInsteadOfOrdinaryNearbyMobs(int level, bool avoid)
    {
        using var world = new RetaliationWorld(8);
        PlaceNearbyEnemyWorld(world, 60_000);
        GameNPC mob = AddMob(world.Region, "travel danger test", (byte)level, 31_000, 30_000);
        ((StandardMobBrain)mob.Brain).AggroLevel = 100;
        ((StandardMobBrain)mob.Brain).AggroRange = 500;
        MethodInfo danger = typeof(BotParty).GetMethod("DangerOnRoute", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object[] args = { world.Party.Leader, new Vector3(40_000, 30_000, 0) };
        try
        {
            Assert.Equal(avoid, danger.Invoke(world.Party, args) == mob);
            mob.TargetObject = world.Party.Members[7];
            Assert.Null(danger.Invoke(world.Party, args)); // An engaged mob is fought, not routed around.
        }
        finally { mob.Delete(); }
    }

    [Fact]
    public void TravelFinishesItsExistingDetourInsteadOfRechoosingTheSideEveryScan()
    {
        using var world = new RetaliationWorld(8);
        PlaceNearbyEnemyWorld(world, 60_000);
        GameNPC mob = AddMob(world.Region, "stable detour test", 50, 31_000, 30_000);
        ((StandardMobBrain)mob.Brain).AggroLevel = 100;
        ((StandardMobBrain)mob.Brain).AggroRange = 500;
        MethodInfo detour = typeof(BotParty).GetMethod("TryDetour", BindingFlags.Instance | BindingFlags.NonPublic)!;
        FieldInfo destination = typeof(BotParty).GetField("_detour", BindingFlags.Instance | BindingFlags.NonPublic)!;
        BotPlayer leader = world.Party.Leader;
        Vector3 goal = new(40_000, 30_000, 0);
        try
        {
            Assert.True((bool)detour.Invoke(world.Party, new object[] { leader.Brain, leader, goal, 250L, TestWorld.GameLoopTime })!);
            Vector3 first = (Vector3)destination.GetValue(world.Party)!;
            leader.OnPositionUpdateFromPacket(new Vector3(30_000, 30_100, 0));
            TestWorld.Tick(500);
            Assert.True((bool)detour.Invoke(world.Party, new object[] { leader.Brain, leader, goal, 250L, TestWorld.GameLoopTime })!);
            Assert.Equal(first, (Vector3)destination.GetValue(world.Party)!);
        }
        finally { mob.Delete(); }
    }

}
