using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PlayerClass;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using DOL.Language;
using log4net.Core;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using System;
using System.Numerics;
using System.Threading;
using Tests.UnitTests;

namespace DOL.Tests.Unit.Gameserver
{
    [TestFixture]
    class UT_BolsterDamageNukeTest
    {
        [OneTimeSetUp]
        public void SetUpFakeServer()
        {
            FakeServer.Load();
            LanguageMgr.LoadTestDouble(new FakeLanguageMgr());
            GameLiving.LoadCalculators();
            Properties.PVP_SPELL_DAMAGE = 1;
        }

        [Test]
        public void TestDirectDamages()
        {

            var level10Wizard = CreatePlayerWithLevel(23);
            var level35Wizard = CreatePlayerWithLevel(35);
            level35Wizard.Realm = eRealm.Hibernia;

            var level10Dd = NewDirectDamageWithDamage(108);
            var level30Dd = NewDirectDamageWithDamage(137);

            var mob = CreateNPCWithLevel(35);

            var spellLine = NewFireDDSpellLine();

            FakePlayer caster = level35Wizard;
            FakeNPC target = mob;
            int DURATION = 5000000;

            ECSGameEffectFactory.Create(new(caster, DURATION, 1), static (in ECSGameEffectInitParams i) => new Blackthorn_BGBolsterECSEffect(i));

           // System.Threading.Thread.Sleep(5000);
            int startHealth = target.Health;

            var ddHandler = new DirectDamageSpellHandler(caster, level30Dd, spellLine);

            Console.WriteLine($"Target has {target.Health}/{target.MaxHealth} health");
            //ddHandler.ApplyEffectOnTarget(target);
            AttackData ad = ddHandler.CalculateDamageToTarget(target);



            int endHealth = target.Health;
            int difference = ad.Damage;

            Console.WriteLine($"diff is {ad.Damage}");


            int highLevelDiff = difference;
            caster = level10Wizard;
            startHealth = target.Health;
            ECSGameEffectFactory.Create(new(caster, DURATION, 1), static (in ECSGameEffectInitParams i) => new Blackthorn_BGBolsterECSEffect(i));

            ddHandler = new DirectDamageSpellHandler(caster, level10Dd, spellLine);

            Console.WriteLine($"Target has {target.Health}/{target.MaxHealth} health");
           // ddHandler.ApplyEffectOnTarget(target);

            ad = ddHandler.CalculateDamageToTarget(target);

            Console.WriteLine($"Target has {target.Health} health and is level {target.Level}");

            endHealth = target.Health;
            difference = ad.Damage;

            int lowLevelDiff = difference;
            Console.WriteLine($"Low Level DD: {lowLevelDiff}");
            Console.WriteLine($"High Level DD: {highLevelDiff}");


            ClassicAssert.GreaterOrEqual(lowLevelDiff, highLevelDiff * 0.8);
        }
        FakeNPC CreateNPCWithLevel(byte level)
        {
            var caster = new FakeNPC();
            caster.Level = level;
            caster.CurrentRegionID = 238;
            caster.SetStats();
            return caster;
        }
        FakePlayer CreatePlayerWithLevel(byte level)
        {
            var caster = new FakePlayer();
            caster.modifiedSpecLevel = level;
            caster.Realm = eRealm.Albion;
            caster.Level = level;
            caster.bolstered = true;
            caster.CurrentRegionID = 238;
            caster.fakeCharacterClass = new ClassWizard();


            foreach (eProperty property in Enum.GetValues(typeof(eProperty)))
            {
                if (property >= eProperty.Stat_First && property <= eProperty.Stat_Last)
                {
                    caster.ItemBonus[property] = 200;
                }
                if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last)
                {
                    caster.ItemBonus[property] = 30;
                }

            }
            foreach (eStat stat in Enum.GetValues(typeof(eStat)))
            {
                if (caster.baseStats.ContainsKey(stat)) continue;
                caster.baseStats.Add(stat, 75);

            }
            if (level > 5) 
            {
                bool statsChanged = false;
                for (int i = level; i > Math.Max(1, 5); i--)
                {
                    if (caster.CharacterClass.PrimaryStat != eStat.UNDEFINED)
                    {
                        caster.ChangeBaseStat(caster.CharacterClass.PrimaryStat, 1);
                        statsChanged = true;
                    }
                    if (caster.CharacterClass.SecondaryStat != eStat.UNDEFINED && ((i - 6) % 2 == 0))
                    { // base level to start adding stats is 6
                        caster.ChangeBaseStat(caster.CharacterClass.SecondaryStat, 1);
                        statsChanged = true;
                    }
                    if (caster.CharacterClass.TertiaryStat != eStat.UNDEFINED && ((i - 6) % 3 == 0))
                    { // base level to start adding stats is 6
                        caster.ChangeBaseStat(caster.CharacterClass.TertiaryStat, 1);
                        statsChanged = true;
                    }
                }
            }
            return caster;
        }
        private Spell NewDirectDamageWithDamage(int dmg)
        {
            var dbSpell = new DbSpell();
            dbSpell.Target = "Enemy";
            dbSpell.CastTime = 0;
            dbSpell.Damage = dmg;
            dbSpell.Type = "DirectDamage";
            var spell = new Spell(dbSpell, 0);
            return spell;
        }

        private SpellLine NewBasecSpellLine() => new SpellLine("", "", "", true);
        private SpellLine NewFireDDSpellLine() => new SpellLine("Pyromancy", "Pyromancy", "Fire Magic", true);
        private SpellLine NewSpellLine(bool baseLine) => new SpellLine("Pyromancy", "Pyromancy", "Fire Magic", baseLine);
    }
}
