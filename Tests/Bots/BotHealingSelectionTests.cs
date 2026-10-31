using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Commands;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    // Normal player construction, without registration, loading or adding to the world.
    sealed class HealFixture : BotPlayer, IDisposable
    {
        public HealFixture(Region region, byte percent = 100) : base(
            new FakeClient { Account = new DbAccount { Name = "Healfixture", Realm = 1,
                Language = "EN", CustomParams = Array.Empty<DbAccountXCustomParam>() } },
            new DbCoreCharacter { Name = "Healfixture", Realm = 1, Class = (int)eCharacterClass.Armsman, Level = 1 },
            new DBBotProfile { Role = "Tank", ClassId = (int)eCharacterClass.Armsman }, null)
        {
            CurrentRegion = region;
            X = Y = 40_000;
            Percent = percent;
        }
        public byte Percent { get; set; }
        public bool Alive { get; set; } = true;
        public override byte HealthPercent => Percent;
        public override bool IsAlive => Alive;
        public void Dispose() => QuestClient.Dispose();
    }

    [Fact]
    public void ResurrectionSelectsFirstDeadHumanInRegionAndWithinRadius()
    {
        Region region = EnsureWorld();
        using var bot = new HealFixture(region);
        using var deadBot = new HealFixture(region) { Alive = false };
        var first = new ResurrectionFixture(region) { X = bot.X + 1500 };
        var second = new ResurrectionFixture(region);
        var members = new List<GameLiving> { null, new GameNPC(), deadBot, first, second };
        Assert.Same(first, BotBrain.SelectResurrectionTarget(bot, members));
        first.X++;
        Assert.Same(second, BotBrain.SelectResurrectionTarget(bot, members));
        first.X = bot.X;
        members.Reverse();
        Assert.Same(second, BotBrain.SelectResurrectionTarget(bot, members));
        second.Alive = true;
        Assert.Same(first, BotBrain.SelectResurrectionTarget(bot, members));
        first.CurrentRegion = null;
        Assert.Null(BotBrain.SelectResurrectionTarget(bot, members));
        first.CurrentRegion = region;
        first.Z = 1501;
        Assert.Null(BotBrain.SelectResurrectionTarget(bot, members));
    }

    sealed class ResurrectionFixture : GamePlayer
    {
        public ResurrectionFixture(Region region) : base(
            new FakeClient { Account = new DbAccount { Name = "Resfixture", Realm = 1,
                Language = "EN", CustomParams = Array.Empty<DbAccountXCustomParam>() } },
            new DbCoreCharacter { Name = "Resfixture", Realm = 1, Class = (int)eCharacterClass.Armsman, Level = 1 })
        {
            CurrentRegion = region;
            X = Y = 40_000;
        }
        public bool Alive { get; set; }
        public override bool IsAlive => Alive;
    }

    [Fact]
    public void HealingKeepsFirstEqualHealthPatientAndReadsCurrentHealthAndOrder()
    {
        Region region = EnsureWorld();
        using var bot = new HealFixture(region);
        using var first = new HealFixture(region, 20);
        using var second = new HealFixture(region, 20);
        var members = new List<GameLiving> { bot, first, second };
        Assert.Same(first, BotBrain.SelectHealPatient(bot, members, 75, out int hurt, out _));
        Assert.Equal(2, hurt);
        members.Reverse();
        Assert.Same(second, BotBrain.SelectHealPatient(bot, members, 75, out hurt, out _));
        first.Percent = 19;
        Assert.Same(first, BotBrain.SelectHealPatient(bot, members, 75, out _, out _));
        first.Percent = second.Percent = 100;
        Assert.Null(BotBrain.SelectHealPatient(bot, members, 75, out hurt, out _));
        Assert.Equal(0, hurt);
    }

    [Fact]
    public void HealingCountsOnlyLivingInRegionMembersInsideRadiusAndBelowThreshold()
    {
        Region region = EnsureWorld();
        using var bot = new HealFixture(region, 74);
        using var edge = new HealFixture(region, 74) { X = 43_500 };
        using var outside = new HealFixture(region, 1) { X = 43_501 };
        using var atThreshold = new HealFixture(region, 75);
        using var dead = new HealFixture(region, 1) { Alive = false };
        using var otherRegion = new HealFixture(null, 1);
        var members = new List<GameLiving> { outside, dead, otherRegion, atThreshold, edge, bot };
        Assert.Same(edge, BotBrain.SelectHealPatient(bot, members, 75, out int hurt, out _));
        Assert.Equal(2, hurt);
        Assert.Same(edge, BotBrain.SelectHealPatient(bot, members, 90, out hurt, out _));
        Assert.Equal(3, hurt); // Preserve the three-patient group-heal trigger.
        edge.Percent = 100;
        bot.Percent = 100;
        Assert.Null(BotBrain.SelectHealPatient(bot, members, 75, out hurt, out _));
        Assert.Equal(0, hurt);
    }

    [Fact]
    public void HybridHealerPresenceIncludesRemoteLivingHealersButExcludesSelfAndDead()
    {
        Region region = EnsureWorld();
        using var bot = new HealFixture(region, 50) { Role = BotRole.Healer };
        using var healer = new HealFixture(null) { Role = BotRole.Healer };
        var members = new List<GameLiving> { bot, healer };
        Assert.Same(bot, BotBrain.SelectHealPatient(bot, members, 75, out _, out bool hasHealer));
        Assert.True(hasHealer);
        healer.CurrentRegion = region;
        healer.X = 90_000;
        BotBrain.SelectHealPatient(bot, members, 75, out _, out hasHealer);
        Assert.True(hasHealer);
        healer.Alive = false;
        BotBrain.SelectHealPatient(bot, members, 75, out _, out hasHealer);
        Assert.False(hasHealer);
        healer.Alive = true;
        healer.Role = BotRole.Caster;
        BotBrain.SelectHealPatient(bot, members, 75, out _, out hasHealer);
        Assert.False(hasHealer);
    }

    [Fact]
    public void HealingSelectionMatchesStableSortAcrossChangingGroupsAndThresholds()
    {
        Region region = EnsureWorld();
        using var bot = new HealFixture(region);
        var fixtures = new HealFixture[8];
        var random = new Random(948);
        try
        {
            for (int i = 0; i < fixtures.Length; i++) fixtures[i] = new HealFixture(region);
            for (int iteration = 0; iteration < 500; iteration++)
            {
                var members = new List<GameLiving> { bot };
                bot.Percent = (byte)random.Next(101);
                int count = random.Next(9);
                for (int i = 0; i < count; i++)
                {
                    var member = fixtures[i];
                    member.Percent = (byte)random.Next(101);
                    member.Alive = random.Next(4) != 0;
                    member.CurrentRegion = random.Next(5) == 0 ? null : region;
                    member.X = 40_000 + random.Next(-4000, 4001);
                    member.Role = random.Next(3) == 0 ? BotRole.Healer : BotRole.Melee;
                    members.Insert(random.Next(members.Count + 1), member);
                }
                int threshold = iteration % 2 == 0 ? 75 : 90;
                var expected = members.Where(m => m.IsAlive && m.CurrentRegion == bot.CurrentRegion
                    && m.IsWithinRadius(bot, 3500) && m.HealthPercent < threshold).OrderBy(m => m.HealthPercent).ToList();
                Assert.Same(expected.FirstOrDefault(), BotBrain.SelectHealPatient(bot, members, threshold, out int hurt, out bool hasHealer));
                Assert.Equal(expected.Count, hurt);
                Assert.Equal(members.Any(m => m != bot && m.IsAlive && m is BotPlayer { Role: BotRole.Healer }), hasHealer);
            }
        }
        finally { foreach (var fixture in fixtures) fixture?.Dispose(); }
    }

    [Fact]
    public void HealingSelectionDoesNotAllocateAfterWarmup()
    {
        Region region = EnsureWorld();
        using var bot = new HealFixture(region, 50);
        using var healer = new HealFixture(region, 20) { Role = BotRole.Healer };
        var members = new List<GameLiving> { bot, healer };
        for (int i = 0; i < 2000; i++) BotBrain.SelectHealPatient(bot, members, 75, out _, out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        int total = 0;
        for (int i = 0; i < 10_000; i++)
        {
            var patient = BotBrain.SelectHealPatient(bot, members, 75, out int hurt, out bool hasHealer);
            if (patient == healer && hasHealer) total += hurt;
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.Equal(20_000, total);
        Assert.Equal(0, allocated);
    }
}
