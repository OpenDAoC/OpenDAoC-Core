using DOL.Config;
using DOL.GS;
using DOL.Logging;
using NUnit.Framework;
using System.IO;
using Tests.Blackthorn.Mocks;

namespace Tests.Blackthorn
{
    public class TestBase
    {
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            var logConfig = new FileInfo("./config/logconfig.xml");

            if (!logConfig.Exists)
                ResourceUtil.ExtractResource("logconfig.xml", logConfig.FullName);

            LoggerManager.Initialize(logConfig.FullName);


            BTFakeServer.CreateInstance();
            GameServer.Instance.Start();
        }
    }
}
