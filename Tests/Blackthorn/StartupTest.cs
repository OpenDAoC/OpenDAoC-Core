using NUnit.Framework;
using NUnit.Framework.Legacy;
using Tests.Blackthorn.Mocks;

namespace Tests.Blackthorn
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
