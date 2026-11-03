using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData(eRealm.Albion, 500, true)]
    [InlineData(eRealm.Midgard, 500, false)]
    [InlineData(eRealm.Albion, 2000, false)]
    public void NearbyPlayerThreatRespectsFriendshipAndDistance(eRealm realm, int distance, bool helps)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        GamePlayer gm = TestWorld.CreatePlayer(region, 30000, 30000, privLevel: 2);
        BotParty party = null;
        GamePlayer ally = null;
        GameNPC mob = null;
        try
        {
            TestWorld.SetGameLoopTime(10000);
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 20, eCharacterClass.Armsman,
                out party, out string error), error);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            ally = TestWorld.CreatePlayer(region, bot.X + distance, bot.Y, realm: realm);
            mob = AddMob(region, "nearby player attacker", 15, bot.X + 300, bot.Y);
            mob.TargetObject = ally;
            mob.attackComponent.RequestStartAttack(ally);
            GameLiving target = (GameLiving) InvokeBrain(bot, "FindNearbyPlayerThreat", bot);
            Assert.Equal(helps ? mob : null, target);
        }
        finally
        {
            mob?.Delete();
            if (ally != null) TestWorld.RemovePlayer(ally);
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    [Theory]
    [InlineData("Realm", false, true)]
    [InlineData("Self", false, false)]
    [InlineData("Realm", true, false)]
    public void IdleBotsOfferOnlyUsableFriendlyHeals(string target, bool enemy, bool heals)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        GamePlayer gm = TestWorld.CreatePlayer(region, 30000, 30000, privLevel: 2);
        BotParty party = null;
        GamePlayer ally = null;
        try
        {
            TestWorld.SetGameLoopTime(10000);
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 20, eCharacterClass.Paladin,
                out party, out string error), error);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            ally = TestWorld.CreatePlayer(region, bot.X + 300, bot.Y, realm: enemy ? eRealm.Midgard : eRealm.Albion);
            ally.Health = ally.MaxHealth / 2;
            BrainSpells(bot, "_heals").Clear();
            BrainSpells(bot, "_heals").Add((new Spell(new DbSpell
            {
                SpellID = 990461, Name = "friendly test heal", Type = "Heal", Target = target,
                Value = 100, Range = 1500, CastTime = 2
            }, 1), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells) ?? new SpellLine(GlobalSpellsLines.Mob_Spells, "Mob Spells", "", true)));
            Assert.Equal(heals, (bool) InvokeBrain(bot, "TryHealNearbyPlayer"));
            if (heals) Assert.Same(ally, bot.TargetObject);
        }
        finally
        {
            if (ally != null) TestWorld.RemovePlayer(ally);
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    [Theory]
    [InlineData(1000, false)]
    [InlineData(2000, false)]
    [InlineData(1000, true)]
    public void CasterUsesLongRangeNukeInsteadOfApproachingForStrongerShortSpell(int distance, bool outOfMana)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        GamePlayer gm = TestWorld.CreatePlayer(region, 30000, 30000, privLevel: 2);
        BotParty party = null;
        GameNPC mob = null;
        try
        {
            TestWorld.SetGameLoopTime(10000);
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 20, eCharacterClass.Wizard,
                out party, out string error), error);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            mob = AddMob(region, "ranged spell target", 15, bot.X + distance, bot.Y);
            var nukes = BrainSpells(bot, "_nukes");
            nukes.Clear();
            foreach (int range in new[] { 350, 1500 })
                nukes.Add((new Spell(new DbSpell
                {
                    SpellID = 990462 + range, Name = $"test nuke {range}", Type = "DirectDamage", Target = "Enemy",
                    Damage = range == 350 ? 500 : 100, Range = range, CastTime = 2, Power = 5
                }, 1), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells) ?? new SpellLine(GlobalSpellsLines.Mob_Spells, "Mob Spells", "", true)));
            if (outOfMana)
            {
                bot.Mana = 0;
                InvokeBrain(bot, "Engage", mob, 250L);
            }
            else
                Assert.True((bool) InvokeBrain(bot, "TryDamageSpell", mob, 250L));
            Assert.False(bot.attackComponent.AttackState);
            Assert.Equal(!outOfMana && distance > 1500, bot.Brain.IsWalking);
            if (distance > 1500)
                Assert.Equal(1300, typeof(BotBrain).GetField("_moveStop", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bot.Brain));
        }
        finally
        {
            mob?.Delete();
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    private static object InvokeBrain(BotPlayer bot, string method, params object[] args) =>
        typeof(BotBrain).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(bot.Brain, args);

    private static List<(Spell Spell, SpellLine Line)> BrainSpells(BotPlayer bot, string field) =>
        (List<(Spell Spell, SpellLine Line)>) typeof(BotBrain).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bot.Brain)!;
}
