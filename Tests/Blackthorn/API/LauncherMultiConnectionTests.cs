using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Moq;
using NUnit.Framework;

namespace DOL.GS.API.Realtime
{
    [TestFixture]
    [NonParallelizable]
    public class LauncherMultiConnectionTests
    {
        private string _account;
        private string _token;
        private readonly List<string> _connections = new();
        private readonly Dictionary<string, Mock<ILauncherHubClient>> _clients = new();

        [OneTimeSetUp]
        public void InitializeLogging()
        {
            var config = new System.IO.FileInfo("./config/logconfig.xml");
            if (!config.Exists)
                DOL.Config.ResourceUtil.ExtractResource("logconfig.xml", config.FullName);
            DOL.Logging.LoggerManager.Initialize(config.FullName);
        }

        [SetUp]
        public void SetUp()
        {
            _account = "multi-" + Guid.NewGuid().ToString("N");
            _token = "token-" + _account;
            var hubClients = new Mock<IHubClients<ILauncherHubClient>>();
            hubClients.Setup(clients => clients.Client(It.IsAny<string>()))
                .Returns((string connectionId) => _clients[connectionId].Object);
            var context = new Mock<IHubContext<LauncherHub, ILauncherHubClient>>();
            context.SetupGet(hub => hub.Clients).Returns(hubClients.Object);
            LauncherSignalRNotifier.Configure(context.Object);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (string connection in _connections)
                LauncherHubConnectionStore.RemoveConnection(connection);
            _connections.Clear();
            _clients.Clear();
            LauncherSignalRNotifier.Configure(null);
        }

        [Test]
        public async Task GameplayUpdates_ReachLauncherAndBrowser_WithoutReachingOtherAccounts()
        {
            string launcher = Connect();
            string browser = Connect();
            string other = Connect("other-" + _account, "other-token-" + _token);

            Assert.That(await LauncherSignalRNotifier.NotifyActiveWeaponSlotAsync(_token, 2), Is.True);

            _clients[launcher].Verify(client => client.ActiveWeaponSlotUpdated(It.IsAny<ActiveWeaponSlotUpdateMessage>()), Times.Once);
            _clients[browser].Verify(client => client.ActiveWeaponSlotUpdated(It.IsAny<ActiveWeaponSlotUpdateMessage>()), Times.Once);
            _clients[other].VerifyNoOtherCalls();
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task DisconnectingEitherClient_LeavesTheOtherReceivingUpdates(bool disconnectBrowser)
        {
            string launcher = Connect();
            string browser = Connect();
            string removed = disconnectBrowser ? browser : launcher;
            string remaining = disconnectBrowser ? launcher : browser;
            LauncherHubConnectionStore.RemoveConnection(removed);
            LauncherHubConnectionStore.RemoveConnection(removed);

            Assert.That(LauncherSignalRNotifier.HasConnectionsForToken(_token), Is.True);
            Assert.That(await LauncherSignalRNotifier.SendTokenMessageAsync(_token, "update"), Is.True);
            _clients[remaining].Verify(client => client.ServerMessage("update"), Times.Once);
            _clients[removed].VerifyNoOtherCalls();

            LauncherHubConnectionStore.RemoveConnection(remaining);
            Assert.That(LauncherSignalRNotifier.HasConnectionsForToken(_token), Is.False);
            Assert.That(LauncherHubConnectionStore.GetConnectedTokens(), Does.Not.Contain(_token));
            Assert.That(await LauncherSignalRNotifier.SendTokenMessageAsync(_token, "update"), Is.False);
        }

        [TestCase(0, 2)]
        [TestCase(1, 1)]
        [TestCase(10, 2)]
        public async Task ServerMessages_RespectTheExplicitConnectionLimit(int limit, int expected)
        {
            int received = 0;
            for (int i = 0; i < 2; i++)
            {
                string connection = Connect();
                _clients[connection].Setup(client => client.ServerMessage("update"))
                    .Callback(() => received++).Returns(Task.CompletedTask);
            }

            Assert.That(await LauncherSignalRNotifier.SendTokenMessageAsync(_token, "update", limit), Is.True);
            Assert.That(received, Is.EqualTo(expected));
        }

        [Test]
        public void WindowSubscriptions_AreIndependentForConnectionsSharingAToken()
        {
            string launcher = Connect();
            string browser = Connect();
            LauncherHubConnectionStore.SetWindowOpen(launcher, "Chat", true);
            Assert.That(LauncherHubConnectionStore.HasOpenWindowForToken(_token, "chat"), Is.True);
            Assert.That(LauncherHubConnectionStore.GetConnectionsForTokenWithOpenWindow(_token, "Chat"), Is.EquivalentTo(new[] { launcher }));

            LauncherHubConnectionStore.SetWindowOpen(browser, "Chat", true);
            Assert.That(LauncherHubConnectionStore.GetConnectionsForTokenWithOpenWindow(_token, "Chat"), Is.EquivalentTo(new[] { launcher, browser }));
            LauncherHubConnectionStore.SetWindowOpen(browser, "Chat", false);
            Assert.That(LauncherHubConnectionStore.HasOpenWindowForToken(_token, "Chat"), Is.True);
            LauncherHubConnectionStore.RemoveConnection(launcher);
            Assert.That(LauncherHubConnectionStore.HasOpenWindowForToken(_token, "Chat"), Is.False);
        }

        [Test]
        public async Task QueueUpdates_ReachBothConnections()
        {
            string launcher = Connect();
            string browser = Connect();
            var message = new QueueStateUpdateMessage();

            Assert.That(await LauncherSignalRNotifier.NotifyQueueStateUpdatedAsync(_token, _account, message), Is.True);
            _clients[launcher].Verify(client => client.QueueStateUpdated(message), Times.Once);
            _clients[browser].Verify(client => client.QueueStateUpdated(message), Times.Once);
        }

        [Test]
        public async Task Chat_OnlyReachesConnectionsWithChatOpen()
        {
            bool wasEnabled = ServerProperties.Properties.ENABLE_BTCHAT;
            ServerProperties.Properties.ENABLE_BTCHAT = true;
            try
            {
                string launcher = Connect();
                string browser = Connect();
                var message = new LauncherChatMessage { Message = "Hello" };
                LauncherHubConnectionStore.SetWindowOpen(launcher, "Chat", true);
                Assert.That(await LauncherSignalRNotifier.NotifyChatMessageAsync(_token, message), Is.True);
                _clients[launcher].Verify(client => client.ChatMessageReceived(message), Times.Once);
                _clients[browser].VerifyNoOtherCalls();

                LauncherHubConnectionStore.SetWindowOpen(browser, "Chat", true);
                await LauncherSignalRNotifier.NotifyChatMessageAsync(_token, message);
                _clients[launcher].Verify(client => client.ChatMessageReceived(message), Times.Exactly(2));
                _clients[browser].Verify(client => client.ChatMessageReceived(message), Times.Once);
            }
            finally
            {
                ServerProperties.Properties.ENABLE_BTCHAT = wasEnabled;
            }
        }

        [Test]
        public void ConcurrentDisconnectAndConnect_DoNotLoseTheSurvivingConnection()
        {
            string previous = Connect();
            for (int i = 0; i < 100; i++)
            {
                string next = Guid.NewGuid().ToString("N");
                _connections.Add(next);
                Parallel.Invoke(
                    () => LauncherHubConnectionStore.RemoveConnection(previous),
                    () => LauncherHubConnectionStore.AddConnection(_account, _token, next));
                Assert.That(LauncherHubConnectionStore.GetConnectionsForToken(_token), Is.EquivalentTo(new[] { next }));
                Assert.That(LauncherHubConnectionStore.GetConnections(_account), Is.EquivalentTo(new[] { next }));
                previous = next;
            }
        }

        [Test]
        public void FailedDelivery_DoesNotPreventSendingToTheOtherConnection()
        {
            string launcher = Connect();
            string browser = Connect();
            _clients[launcher].Setup(client => client.ServerMessage("update"))
                .Throws(new InvalidOperationException("Disconnected transport"));

            Assert.ThrowsAsync<InvalidOperationException>(() => LauncherSignalRNotifier.SendTokenMessageAsync(_token, "update"));
            _clients[browser].Verify(client => client.ServerMessage("update"), Times.Once);
        }

        [Test]
        public void RepeatedRegistration_DoesNotDuplicateConnectionsOrTokenEntries()
        {
            int initial = LauncherHubConnectionStore.CountConnections();
            string launcher = Connect();
            string browser = Connect();
            LauncherHubConnectionStore.AddConnection(_account, _token, launcher);

            Assert.That(LauncherHubConnectionStore.CountConnections(), Is.EqualTo(initial + 2));
            Assert.That(LauncherHubConnectionStore.GetConnectionsForToken(_token), Is.EquivalentTo(new[] { launcher, browser }));
            Assert.That(LauncherHubConnectionStore.GetConnections(_account.ToUpperInvariant()), Is.EquivalentTo(new[] { launcher, browser }));
        }

        private string Connect(string account = null, string token = null)
        {
            string connectionId = Guid.NewGuid().ToString("N");
            LauncherHubConnectionStore.AddConnection(account ?? _account, token ?? _token, connectionId);
            _connections.Add(connectionId);
            _clients[connectionId] = new Mock<ILauncherHubClient>();
            return connectionId;
        }
    }
}
