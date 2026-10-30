using System;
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
    [InlineData(eRealm.Midgard, eCharacterClass.Skald, true)]
    [InlineData(eRealm.Hibernia, eCharacterClass.Enchanter, true)]
    [InlineData(eRealm.Hibernia, eCharacterClass.Enchanter, false)]
    public void BotsStartSpeedBeforeTravelAndKeepItRunning(eRealm realm, eCharacterClass characterClass, bool pulsing)
    {
        EnsureWorld();
        // Enemy-player scans include bots, so keep each realm scenario away from other test parties.
        Region region = TestWorld.CreateRegion((ushort) (1000 + (int) characterClass * 2 + (pulsing ? 1 : 0)));
        long previousTime = TestWorld.GameLoopTime;
        string key = $"bot-travel-speed-{characterClass}-{pulsing}";
        SpellLine line = new(key, key, key, true);
        var specLines = (Dictionary<string, List<Tuple<SpellLine, int>>>) typeof(SkillBase)
            .GetField("m_specsSpellLines", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        BotParty party = null;
        GamePlayer gm = null;
        SkillBase.RegisterSpellLine(line);
        specLines.Add(key, new() { Tuple.Create(line, 0) });
        try
        {
            TestWorld.SetGameLoopTime(10000);
            gm = TestWorld.CreatePlayer(region, 30000, 30000, privLevel: 2, realm: realm);
            Assert.True(AutoBotManager.TrySpawn(gm, 1, realm, 20, characterClass,
                out party, out string error), error);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            Assert.Equal(realm, gm.Realm);
            Assert.Equal(realm, bot.Realm);
            bot.AddSpecialization(new Specialization(key, key, 0));
            Spell speed = new(new DbSpell
            {
                SpellID = 990480, Name = key, Type = "SpeedEnhancement", Target = "Group",
                Value = 180, Range = 2000, Duration = pulsing ? 10 : 0,
                Pulse = pulsing ? 5 : 0, Frequency = pulsing ? 50 : 0,
                Concentration = pulsing ? 0 : 1
            }, 1);
            SkillBase.AddScriptedSpell(key, speed);
            bot.Brain.ForgetSpells();
            InvokeBrain(bot, "CacheSpells");
            Assert.Single(BrainSpells(bot, "_travelSpeeds"));
            int normalSpeed = bot.MaxSpeed;

            // An existing travel request must not prevent the brain from starting speed.
            bot.Brain.WalkTo(new(bot.X + 4000, bot.Y, bot.Z), 100, 250);
            TestWorld.Tick(1000);
            bot.Brain.Tick();
            Assert.True(bot.Brain.LastTactic.Contains("for travel speed"),
                $"{bot.Brain.LastTactic}; target {bot.TargetObject?.Name} ({bot.TargetObject?.GetType().Name}) realm {bot.TargetObject?.Realm}; bot realm {bot.Realm}; observer realm {gm.Realm}; {party.Describe()}");
            Assert.False(bot.Brain.IsWalking);
            TestWorld.Advance(500);
            Assert.True(bot.MaxSpeed > normalSpeed, $"speed {bot.MaxSpeed}, normal {normalSpeed}; {bot.Brain.LastTactic}");
            if (pulsing)
                Assert.True(bot.ActivePulseSpells.ContainsKey(eSpellType.SpeedEnhancement));

            TestWorld.Tick(3000);
            Assert.False((bool) InvokeBrain(bot, "TryTravelSpeed", TestWorld.GameLoopTime));
            TestWorld.Advance(500);
            Assert.True(bot.MaxSpeed > normalSpeed);
            if (pulsing)
            {
                Assert.True(bot.ActivePulseSpells.ContainsKey(eSpellType.SpeedEnhancement));
                EffectListService.GetPulseEffectOnTarget(bot, speed)!.End();
                TestWorld.Advance(1000);
                TestWorld.Tick(3000);
                Assert.True((bool) InvokeBrain(bot, "TryTravelSpeed", TestWorld.GameLoopTime));
                TestWorld.Advance(500);
                Assert.True(bot.ActivePulseSpells.ContainsKey(eSpellType.SpeedEnhancement));
            }
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            if (gm != null) TestWorld.RemovePlayer(gm);
            specLines.Remove(key);
            SkillBase.UnRegisterSpellLine(key);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }
}
