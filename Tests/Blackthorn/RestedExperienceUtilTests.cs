using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS
{
    internal class RestedExperienceUtilTests
    {
        [TestCase(-1, 0f)]
        [TestCase(0, 0f)]
        [TestCase(42, 125f)]
        [TestCase(84, 250f)]
        [TestCase(126, 375f)]
        [TestCase(168, 500f)]
        [TestCase(336, 500f)]
        public void CalculateBonus_ScalesLinearlyByOfflineHours(double hoursOffline, float expectedBonus)
        {
            float actualBonus = RestedExperienceUtil.CalculateBonus(hoursOffline);

            ClassicAssert.AreEqual(expectedBonus, actualBonus, 0.001f);
        }
    }
}
