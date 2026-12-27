using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    [TestFixture]
    public class UT_AttackSpeedPercentCalculator
    {
        private AttackSpeedPercentCalculator _calculator;
        private GamePlayer _owner;
        private NecromancerPet _servant;

        [SetUp]
        public void SetUp()
        {
            _calculator = new();
            _owner = CreateLiving<GamePlayer>();
            _servant = CreateLiving<NecromancerPet>();
            SetField(typeof(GameNPC), _servant, "m_brains", new ArrayList());
            SetField(typeof(GameNPC), _servant, "m_ownBrain", new NecromancerPetBrain(_owner));
        }

        [TestCase(eProperty.MeleeSpeed)]
        [TestCase(eProperty.CastingSpeed)]
        public void CalcValue_DebuffOnServant_ShouldSlowServant(eProperty property)
        {
            _servant.DebuffCategory[property] = 20;

            Assert.That(_calculator.CalcValue(_servant, property), Is.EqualTo(1200));
        }

        [TestCase(eProperty.MeleeSpeed)]
        [TestCase(eProperty.CastingSpeed)]
        public void CalcValue_DebuffOnOwner_ShouldNotSlowServant(eProperty property)
        {
            _owner.DebuffCategory[property] = 20;

            Assert.That(_calculator.CalcValue(_servant, property), Is.EqualTo(1000));
            Assert.That(_calculator.CalcValue(_owner, property), Is.EqualTo(1200));
        }

        [Test]
        public void CalcValue_ItemBonusOnOwner_ShouldHastenServant()
        {
            _owner.ItemBonus[eProperty.MeleeSpeed] = 10;

            Assert.That(_calculator.CalcValue(_servant, eProperty.MeleeSpeed), Is.EqualTo(900));
        }

        private static T CreateLiving<T>() where T : GameLiving
        {
            T living = (T) RuntimeHelpers.GetUninitializedObject(typeof(T));

            foreach (string property in new[] { nameof(GameLiving.BaseBuffBonusCategory), nameof(GameLiving.SpecBuffBonusCategory), nameof(GameLiving.ItemBonus), nameof(GameLiving.AbilityBonus), nameof(GameLiving.DebuffCategory) })
                SetField(typeof(GameLiving), living, $"<{property}>k__BackingField", new PropertyIndexer());

            return living;
        }

        private static void SetField(Type type, object target, string name, object value)
        {
            type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        }
    }
}
