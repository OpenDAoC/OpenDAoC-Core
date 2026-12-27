using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Movement;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    [TestFixture]
    public class UT_NpcMovementComponent
    {
        private NpcMovementComponent _component;

        [SetUp]
        public void SetUp()
        {
            GameNPC npc = (GameNPC) RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            _component = new(npc);
        }

        [Test]
        public void ResetPath_WithPathId_ShouldKeepPathIdAndClearPathPoint()
        {
            _component.PathId = "patrol";
            _component.CurrentPathPoint = new PathPoint(1, 2, 3, 100, EPathType.Loop);

            _component.ResetPath();

            Assert.Multiple(() =>
            {
                Assert.That(_component.PathId, Is.EqualTo("patrol"));
                Assert.That(_component.CurrentPathPoint, Is.Null);
                Assert.That(_component.CanMoveOnPath, Is.True);
            });
        }

        [Test]
        public void ResetPath_WithoutPathId_ShouldClearPath()
        {
            _component.CurrentPathPoint = new PathPoint(1, 2, 3, 100, EPathType.Loop);

            _component.ResetPath();

            Assert.Multiple(() =>
            {
                Assert.That(_component.CurrentPathPoint, Is.Null);
                Assert.That(_component.CanMoveOnPath, Is.False);
            });
        }

        [Test]
        public void ProcessDeath_WithPathId_ShouldKeepPathId()
        {
            ServiceObjectStore.Register<ECSGameTimer>();
            ServiceObjectStore.Register<SubZoneObject>();
            PatrollingNpc npc = new();
            npc.PathID = "patrol";
            npc.CurrentPathPoint = new PathPoint(1, 2, 3, 100, EPathType.Loop);

            npc.ProcessDeath(null);

            Assert.Multiple(() =>
            {
                Assert.That(npc.PathID, Is.EqualTo("patrol"));
                Assert.That(npc.CurrentPathPoint, Is.Null);
            });
        }

        private class PatrollingNpc : GameNPC
        {
            public PatrollingNpc() : base(new StandardMobBrain()) { }

            public override int GetModified(eProperty property)
            {
                return 100;
            }

            public override void Delete() { }

            public override void StartRespawn() { }
        }
    }
}
