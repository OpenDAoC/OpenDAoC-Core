using System.Runtime.CompilerServices;
using DOL.Events;
using DOL.GS.RealmAbilities.Statics;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    [TestFixture]
    public class UT_RealmAbilityStaticItemBase
    {
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            ServiceObjectStore.Register<SubZoneObject>();
            ServiceObjectStore.Register<ECSGameTimer>();
        }

        [Test]
        public void RemoveFromWorld_ShouldRemoveHandlerFromCaster()
        {
            GamePlayer caster = (GamePlayer) RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            TestStaticItem item = new(caster) { CurrentRegion = CreateRegion(), X = 1000, Y = 1000 };
            int handlerCount = GameEventMgr.NumObjectHandlers;

            Assert.That(item.AddToWorld(), Is.True);
            Assert.That(GameEventMgr.NumObjectHandlers, Is.EqualTo(handlerCount + 1));

            Assert.That(item.RemoveFromWorld(), Is.True);
            Assert.That(GameEventMgr.NumObjectHandlers, Is.EqualTo(handlerCount));
        }

        private static Region CreateRegion()
        {
            Region region = new(new RegionData());
            region.Zones.Add(new(region, 1, "Test", 0, 0, 65536, 65536, 1, false, 0, false, 0, 0, 0, 0, 0));
            return region;
        }

        private class TestStaticItem : RealmAbilityStaticItemBase
        {
            public TestStaticItem(GamePlayer caster)
            {
                _caster = caster;
            }

            protected override string GetStaticName() => string.Empty;
            protected override ushort GetStaticModel() => 0;
            protected override ushort GetStaticEffect() => 0;
            protected override void CastSpell(GameLiving target) { }
        }
    }
}
