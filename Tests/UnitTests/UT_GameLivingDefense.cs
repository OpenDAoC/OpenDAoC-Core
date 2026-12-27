using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS.ServerProperties;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    [TestFixture]
    public class UT_GameLivingDefense
    {
        private const double UNCAPPED_CHANCE = 0.9;
        private const double CAP = 0.5;

        private double _evadeCap;
        private double _parryCap;
        private double _blockCap;
        private TestPlayer _defender;

        [SetUp]
        public void SetUp()
        {
            _evadeCap = Properties.EVADE_CAP;
            _parryCap = Properties.PARRY_CAP;
            _blockCap = Properties.BLOCK_CAP;
            Properties.EVADE_CAP = CAP;
            Properties.PARRY_CAP = CAP;
            Properties.BLOCK_CAP = CAP;
            _defender = CreateUninitialized<TestPlayer>();
        }

        [TearDown]
        public void TearDown()
        {
            Properties.EVADE_CAP = _evadeCap;
            Properties.PARRY_CAP = _parryCap;
            Properties.BLOCK_CAP = _blockCap;
        }

        [Test]
        public void DefenseChances_AgainstNpc_ShouldNotBeCapped()
        {
            AssertDefenseChances(CreateUninitialized<GameNPC>(), UNCAPPED_CHANCE);
        }

        [Test]
        public void DefenseChances_AgainstPlayer_ShouldBeCapped()
        {
            AssertDefenseChances(CreateUninitialized<TestPlayer>(), CAP);
        }

        private void AssertDefenseChances(GameLiving attacker, double expected)
        {
            AttackData ad = new()
            {
                Attacker = attacker,
                Target = _defender,
                AttackType = AttackData.eAttackType.MeleeOneHand
            };

            Assert.Multiple(() =>
            {
                Assert.That(_defender.TryEvade(ad, null, 1), Is.EqualTo(expected).Within(0.001), "Evade");
                Assert.That(_defender.TryParry(ad, null, 1), Is.EqualTo(expected).Within(0.001), "Parry");
                Assert.That(_defender.TryBlock(ad, false, out _), Is.EqualTo(expected).Within(0.001), "Block");
            });
        }

        private static T CreateUninitialized<T>() where T : GameLiving
        {
            return (T) RuntimeHelpers.GetUninitializedObject(typeof(T));
        }

        private class TestPlayer : GamePlayer
        {
            private static readonly DbInventoryItem _weapon = new GameInventoryItem(new DbItemTemplate()
            {
                Object_Type = (int) eObjectType.SlashingWeapon,
                Item_Type = Slot.RIGHTHAND
            });

            private static readonly DbInventoryItem _shield = new GameInventoryItem(new DbItemTemplate()
            {
                Object_Type = (int) eObjectType.Shield,
                Item_Type = Slot.LEFTHAND,
                Quality = 100,
                MaxCondition = 100
            });

            public TestPlayer() : base(null, null) { }

            public override DbInventoryItem ActiveWeapon => _weapon;
            public override DbInventoryItem ActiveLeftWeapon => _shield;
            public override bool IsCrowdControlled => false;
            public override bool IsSitting => false;
            public override bool IsCasting => false;
            public override bool HasAbility(string keyName) => true;
            public override bool HasSpecialization(string keyName) => true;
            public override bool IsObjectInFront(GameObject target, double heading, int alwaysTrueRange) => true;
            public override int GetModified(eProperty property) => (int) (UNCAPPED_CHANCE * 1000);
        }
    }
}
