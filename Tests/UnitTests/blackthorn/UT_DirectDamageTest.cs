using DOL.Database;
using DOL.GS;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;
using DOL.Language;
using NUnit.Framework;
using NUnit.Framework.Legacy;
using System;
using Tests.UnitTests;

namespace DOL.Tests.Unit.Gameserver
{
    [TestFixture]
    class UT_DirectDamageTest
    {
        [OneTimeSetUp]
        public void SetUpFakeServer()
        {
            FakeServer.Load();
            LanguageMgr.LoadTestDouble(new FakeLanguageMgr());
        }

        [Test]
        public void CastDirectDamageSpell()
        {
            Properties.PVP_SPELL_DAMAGE = 1;

            var caster = new FakePlayer();
            caster.Realm = eRealm.Albion;
            var target = new FakePlayer();
            target.Realm = eRealm.Midgard;

            var spell = NewSpellWithValue(5);
            var spellLine = NewBasecSpellLine();

            int startHealth = target.Health;

            var ddHandler = new DirectDamageSpellHandler(caster, spell, spellLine);

            Console.WriteLine($"Target has {target.Health}/{target.MaxHealth} health");
            ddHandler.ApplyEffectOnTarget(target);

            Console.WriteLine($"Target has {target.Health} health and is level {target.Level}");

            int endHealth = target.Health;
            int difference = startHealth - endHealth;


            ClassicAssert.GreaterOrEqual(difference, 30);
        }

        private Spell NewSpellWithValue(int value)
        {
            var dbSpell = new DbSpell();
            dbSpell.Target = "Enemy";
            dbSpell.CastTime = 0;
            dbSpell.Damage = 100;
            dbSpell.Type = "DirectDamage";
            var spell = new Spell(dbSpell, 0);
            return spell;
        }

        private SpellLine NewBasecSpellLine() => new SpellLine("", "", "", true);
    }
}
