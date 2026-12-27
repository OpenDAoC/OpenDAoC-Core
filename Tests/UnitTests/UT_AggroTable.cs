using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    [TestFixture]
    public class UT_AggroTable
    {
        private const int ENTRY_COUNT = 5;

        private AggroTable _aggroTable;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            TestGameServer.InitializeGameObject();
        }

        [SetUp]
        public void SetUp()
        {
            _aggroTable = new(new TestThreatStrategy());

            for (int i = 0; i < ENTRY_COUNT; i++)
                _aggroTable.AddOrUpdate((GameNPC) RuntimeHelpers.GetUninitializedObject(typeof(GameNPC)), 100);
        }

        [TestCase(0, int.MaxValue, ENTRY_COUNT)]
        [TestCase(2, int.MaxValue, ENTRY_COUNT - 2)]
        [TestCase(1, 2, 2)]
        [TestCase(ENTRY_COUNT, int.MaxValue, 0)]
        [TestCase(ENTRY_COUNT + 1, int.MaxValue, 0)]
        public void GetOrdered_ShouldReturnExpectedCount(int skip, int take, int expectedCount)
        {
            List<GameLiving> result = _aggroTable.GetOrdered(skip, take);

            Assert.That(result, Has.Count.EqualTo(expectedCount));
            Assert.That(result, Is.Unique);
        }

        private class TestThreatStrategy : IThreatStrategy
        {
            public long CalculateEffectiveAggro(long baseAggro, GameLiving target, out double distance) => throw new NotSupportedException();
            public bool IsHigherThreat(long incumbentEffectiveAggro, long challengerEffectiveAggro) => throw new NotSupportedException();
            public GameLiving SelectTarget(ReadOnlySpan<AggroTable.TargetCandidate> candidates) => throw new NotSupportedException();
            public bool ShouldBeRemoved(GameLiving target) => throw new NotSupportedException();
            public bool ShouldBeIgnored(GameLiving target) => throw new NotSupportedException();
        }
    }
}
