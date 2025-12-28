using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS
{
    internal class StartupTest : TestBase
    {
        [TestCase]
        public void InstanceIsCreated()
        {
            ClassicAssert.IsNotNull(BTFakeServer.Instance);
            return;
        }
    }
}
