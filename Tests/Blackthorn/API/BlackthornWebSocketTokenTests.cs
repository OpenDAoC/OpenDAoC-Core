using System;
using BlackthornLauncher;
using DOL.Database;
using NUnit.Framework;

namespace DOL.GS
{
    [TestFixture]
    public class BlackthornWebSocketTokenTests
    {
        [Test]
        public void GetClientToken_ReturnsTheClientsOwnAccountToken()
        {
            string account = "token-test-" + Guid.NewGuid().ToString("N");
            var client = new GameClient(null) { Account = new DbAccount { Name = account, AccessToken = "client-token" } };

            Assert.That(BlackthornWebSocket.GetClientToken(client), Is.EqualTo("client-token"));
            Assert.That(BlackthornWebSocket.GetClientToken(null), Is.Empty);
        }

        [Test]
        public void GetClientToken_KeepsTheOfflineCacheCurrent()
        {
            string account = "token-test-" + Guid.NewGuid().ToString("N");
            var client = new GameClient(null) { Account = new DbAccount { Name = account, AccessToken = "first-token" } };
            BlackthornWebSocket.GetClientToken(client);

            // The account is not in the connected client list, so this answer comes from the cache.
            Assert.That(BlackthornWebSocket.GetAccountToken(account), Is.EqualTo("first-token"));

            // A repeated push must not stop a rotated token from replacing the cached one.
            client.Account.AccessToken = "second-token";
            BlackthornWebSocket.GetClientToken(client);
            BlackthornWebSocket.GetClientToken(client);
            Assert.That(BlackthornWebSocket.GetAccountToken(account), Is.EqualTo("second-token"));

            BlackthornWebSocket.CacheAccountToken(account, "third-token");
            Assert.That(BlackthornWebSocket.GetAccountToken(" " + account.ToUpperInvariant() + " "), Is.EqualTo("third-token"));
        }
    }
}
