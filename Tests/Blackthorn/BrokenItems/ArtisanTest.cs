using DOL.Database;
using DOL.GS.Keeps;
using NLog;
using NUnit.Framework;
using System.Net.Sockets;
using System.Reflection;

namespace DOL.GS
{
    internal class ArtisanTest : TestBase
    {
        private static readonly Logger log = LogManager.GetCurrentClassLogger();

        [TestCase]
        public void CanQueryListOfJobsAtKeep()
        {
            Artisan artisanNpc = new Artisan();

            GameKeepComponent component = new GameKeepComponent();
            GameKeep keep = new GameKeep();
            DbKeep dbKeep = new DbKeep();
            keep.DBKeep = dbKeep;
            keep.Name = "Bledmeer Faste";
            component.Keep = keep;
            
            artisanNpc.Component = component;
            artisanNpc.Realm = eRealm.Midgard;

            GamePlayer simulatedPlayer = GamePlayer.CreateTestableGamePlayer();

            GameClient client = new GameClient(new System.Net.Sockets.Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp));
            DbAccount account = new DbAccount();
            account.PrivLevel = 1;
            client.Account = account;
            typeof(GamePlayer).GetField("m_client", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(simulatedPlayer, client);
            simulatedPlayer.Realm = eRealm.Midgard;

            artisanNpc.Interact(simulatedPlayer);
        }
    }
}
