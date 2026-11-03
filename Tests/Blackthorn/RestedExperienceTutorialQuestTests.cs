using NUnit.Framework;
using NUnit.Framework.Legacy;
using Blackthorn.GS;

namespace DOL.GS
{
    internal class RestedExperienceTutorialQuestTests
    {
        [TestCase(0, 0)]
        [TestCase(1, 5)]
        [TestCase(10, 25600)]
        [TestCase(49, 5033739176)]
        [TestCase(50, 0)]
        public void CalculateOneBubbleRewardForLevel_ReturnsTenPercentOfLevelSpan(int level, long expectedReward)
        {
            long actualReward = RestedExperienceTutorialQuest.CalculateOneBubbleRewardForLevel(level);

            ClassicAssert.AreEqual(expectedReward, actualReward);
        }
    }
}
