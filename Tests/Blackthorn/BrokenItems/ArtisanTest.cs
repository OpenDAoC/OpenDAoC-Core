using DOL.Database;
using DOL.GS.Keeps;
using NLog;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;

namespace DOL.GS
{
    internal class ArtisanTest : TestBase
    {
        private static readonly Logger log = LogManager.GetCurrentClassLogger();

        [OneTimeSetUp]
        public void CreateTestJobs()
        {
            DbCoreCharacter dbCharacter = new DbCoreCharacter()
            {
                ObjectId = "12345",
                AccountName = "",
                GuildID = "",
                LastName = "LastName",
                Name = "FirstName"
            };
            bool success = GameServer.Instance.IDatabase.AddObject(dbCharacter);

            log.Info($"Character: {success}");

            DbBrokenItemRecipe dbRecipe = new DbBrokenItemRecipe("abcde", "", "", 24)
            {
                AllowAdd = true
            };

            success = GameServer.Instance.IDatabase.AddObject(dbRecipe);

            log.Info($"Recipe: {success}");

            DbBrokenItemCraft dbCraft = new DbBrokenItemCraft("abcde", "12345", "Bledmeer Faste", DateTime.Now.AddDays(1));

            success = GameServer.Instance.IDatabase.AddObject(dbCraft);

            log.Info($"Craft: {success}");
        }

        [TestCase]
        public void CanQueryListOfJobsAtKeep()
        {
            DbCoreCharacter lookupChar = GameServer.Instance.IDatabase.SelectAllObjects<DbCoreCharacter>().First();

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
            simulatedPlayer.ObjectId = "12345";

            artisanNpc.Interact(simulatedPlayer);
        }
    }
}
