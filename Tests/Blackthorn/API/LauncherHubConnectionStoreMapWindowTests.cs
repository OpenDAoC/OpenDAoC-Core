using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace DOL.GS.API.Realtime
{
    // HasOpenMapWindowForAccount reads a per-account count that SetWindowOpen and RemoveConnection maintain,
    // so these pin it to what the open window lists say.
    [TestFixture]
    public class LauncherHubConnectionStoreMapWindowTests
    {
        private readonly List<string> _connections = new List<string>();
        private string _account;

        [SetUp]
        public void SetUp()
        {
            _account = "map-test-" + Guid.NewGuid().ToString("N");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (string connectionId in _connections)
                LauncherHubConnectionStore.RemoveConnection(connectionId);

            _connections.Clear();
        }

        [Test]
        public void MapWindow_IsReportedWhileOpen()
        {
            string connection = Connect(_account);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.False);

            LauncherHubConnectionStore.SetWindowOpen(connection, "inventory", true);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.False);

            LauncherHubConnectionStore.SetWindowOpen(connection, " Map ", true);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.True);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account.ToUpperInvariant()), Is.True);

            LauncherHubConnectionStore.SetWindowOpen(connection, "map", false);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.False);
        }

        [Test]
        public void MapWindow_StaysOpenUntilBothMapWindowsClose()
        {
            string connection = Connect(_account);

            LauncherHubConnectionStore.SetWindowOpen(connection, "map", true);
            LauncherHubConnectionStore.SetWindowOpen(connection, "realmwarmap", true);
            LauncherHubConnectionStore.SetWindowOpen(connection, "map", true);
            LauncherHubConnectionStore.SetWindowOpen(connection, "map", false);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.True);

            LauncherHubConnectionStore.SetWindowOpen(connection, "realmwarmap", false);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.False);
        }

        [Test]
        public void MapWindow_IsCountedPerConnectionOfTheAccount()
        {
            string first = Connect(_account);
            string second = Connect(_account);

            LauncherHubConnectionStore.SetWindowOpen(first, "map", true);
            LauncherHubConnectionStore.SetWindowOpen(second, "map", true);
            LauncherHubConnectionStore.SetWindowOpen(first, "map", false);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.True);

            LauncherHubConnectionStore.RemoveConnection(second);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.False);
        }

        [Test]
        public void MapWindow_IsForgottenWhenTheConnectionGoes()
        {
            string connection = Connect(_account);
            LauncherHubConnectionStore.SetWindowOpen(connection, "map", true);

            LauncherHubConnectionStore.RemoveConnection(connection);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.False);

            // A later connection for the same account starts with its map closed.
            Connect(_account);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.False);
        }

        [Test]
        public void MapWindow_OfAnotherAccountIsNotReported()
        {
            string other = "map-test-other-" + Guid.NewGuid().ToString("N");
            Connect(_account);
            string otherConnection = Connect(other);

            LauncherHubConnectionStore.SetWindowOpen(otherConnection, "map", true);

            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(_account), Is.False);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(other), Is.True);
            Assert.That(LauncherHubConnectionStore.HasOpenMapWindowForAccount(null), Is.False);
        }

        private string Connect(string account)
        {
            string connectionId = "conn-" + Guid.NewGuid().ToString("N");
            LauncherHubConnectionStore.AddConnection(account, "token-" + connectionId, connectionId);
            _connections.Add(connectionId);
            return connectionId;
        }
    }
}
