using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData("Self", false)]
    [InlineData("Group", false)]
    [InlineData("Realm", false)]
    [InlineData("Pet", false)]
    [InlineData("Enemy", true)]
    public void IdleSupportCastsDoNotCountAsHostileCombat(string target, bool combat)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        GamePlayer player = TestWorld.CreatePlayer(region, 30_000, 30_000);
        try
        {
            TestWorld.SetGameLoopTime(100_000);
            Spell spell = new(new DbSpell { Name = "combat classification", Type = "DirectDamage", Target = target }, 1);
            typeof(CastingComponent).GetProperty(nameof(CastingComponent.SpellHandler))!.SetValue(player.castingComponent,
                new SpellHandler(player, spell, new SpellLine("test", "test", "test", false)));
            Assert.True(player.IsCasting);
            Assert.Equal(combat, BotParty.IsFighting(player));
            // Incoming damage still counts even while casting a helpful spell.
            player.LastAttackedByEnemyTickPvE = TestWorld.GameLoopTime;
            Assert.True(BotParty.IsFighting(player));
        }
        finally
        {
            player.castingComponent.ClearSpellHandlers();
            TestWorld.RemovePlayer(player);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuestStallRecoveryIgnoresRepeatedBuffsButPausesForHostileCasts(bool hostile)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        bool previousQuests = Properties.AUTOBOT_QUESTS_ENABLED;
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint)ePrivLevel.GM);
        BotParty party = null;
        try
        {
            Properties.AUTOBOT_QUESTS_ENABLED = true;
            TestWorld.SetGameLoopTime(100_000);
            Assert.True(AutoBotManager.TrySpawn(gm, 3, eRealm.Albion, 36, null, out party, out string error), error);
            foreach (BotPlayer bot in party.Members)
            {
                EnterWorld(bot);
                bot.QuestClient.Dispose(); // Keep this regression independent of HTTP availability.
            }
            party.EconomyEnabled = false;
            party.SetActivity(BotActivity.Questing, "test stalled quest");
            FieldInfo questId = typeof(BotParty).GetField("_questId", BindingFlags.Instance | BindingFlags.NonPublic)!;
            questId.SetValue(party, 12345678);
            BotPlayer caster = party.Members[1];
            Spell spell = new(new DbSpell { Name = "repeated cast", Type = "DirectDamage", Target = hostile ? "Enemy" : "Group" }, 1);
            typeof(CastingComponent).GetProperty(nameof(CastingComponent.SpellHandler))!.SetValue(caster.castingComponent,
                new SpellHandler(caster, spell, new SpellLine("test", "test", "test", false)));
            MethodInfo update = typeof(BotParty).GetMethod("UpdateQuests", BindingFlags.Instance | BindingFlags.NonPublic)!;
            // EnterWorld runs one planner tick, so the first update may be throttled for a second.
            for (long now = 100_000; now <= 283_000; now += 1000)
            {
                TestWorld.SetGameLoopTime(now);
                update.Invoke(party, [now]);
            }
            Assert.Equal(hostile ? 12345678 : 0, (int)questId.GetValue(party)!);
            if (!hostile)
            {
                Assert.Contains("no quest progress for three minutes", party.QuestInfo);
                party.ThinkLeader(party.Leader.Brain, 500);
                Assert.NotEqual(BotActivity.Questing, party.Planner.Activity);
                Assert.DoesNotContain("too far", party.PullInfo);
                List<string> lines = new();
                party.AppendDiagnostics(lines, TestWorld.GameLoopTime);
                Assert.DoesNotContain(lines, line => line.Contains("waiting: "));
            }
        }
        finally
        {
            if (party != null)
            {
                foreach (BotPlayer bot in party.Members) bot.castingComponent.ClearSpellHandlers();
                AutoBotManager.Delete(party);
            }
            Properties.AUTOBOT_QUESTS_ENABLED = previousQuests;
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }
}
