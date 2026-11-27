using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.ServerProperties;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS.Blackthorn.API
{
    internal sealed class DiscourseConnectRouteHandlerTests
    {
        private const string Secret = "test-discourse-secret";
        private const string ForumUrl = "https://forum.blackthorn-daoc.com";
        private const string PhpBbCallbackUrl = "https://forumm.blackthorn-daoc.com/game-callback.php";

        [Test]
        public async Task Connect_UsesDisplayNameForDiscourseUsernameAndName()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();
            string oldSecret = Properties.DISCOURSE_CONNECT_SECRET;
            string oldForumUrl = Properties.DISCOURSE_FORUM_URL;

            try
            {
                Properties.DISCOURSE_CONNECT_SECRET = Secret;
                Properties.DISCOURSE_FORUM_URL = ForumUrl;

                const string accountName = "accountlogin";
                host.Database.AddObject(CreateVerifiedAccount(accountName, "Forum Hero"));
                string token = host.SignInAccount(accountName);

                using HttpRequestMessage request = CreateSsoRequest(token);
                HttpResponseMessage response = await host.Client.SendAsync(request);
                string responseBody = await response.Content.ReadAsStringAsync();

                ClassicAssert.AreEqual(HttpStatusCode.Redirect, response.StatusCode, responseBody);

                Dictionary<string, string> redirectQuery = ParseQueryString(response.Headers.Location.Query);
                ClassicAssert.IsTrue(redirectQuery.TryGetValue("sso", out string responseSso), response.Headers.Location.ToString());
                ClassicAssert.IsTrue(redirectQuery.TryGetValue("sig", out string responseSig), response.Headers.Location.ToString());
                ClassicAssert.AreEqual(ComputeHmacHex(responseSso, Secret), responseSig);

                Dictionary<string, string> payload = ParseQueryString(Encoding.UTF8.GetString(Convert.FromBase64String(responseSso)));
                ClassicAssert.AreEqual("test-nonce", payload["nonce"]);
                ClassicAssert.AreEqual(accountName, payload["external_id"]);
                ClassicAssert.AreEqual("accountlogin@example.com", payload["email"]);
                ClassicAssert.AreEqual("Forum_Hero", payload["username"]);
                ClassicAssert.AreEqual("Forum Hero", payload["name"]);
                ClassicAssert.AreEqual("false", payload["blackthorn_staff"]);
                ClassicAssert.AreEqual("false", payload["require_activation"]);
            }
            finally
            {
                Properties.DISCOURSE_CONNECT_SECRET = oldSecret;
                Properties.DISCOURSE_FORUM_URL = oldForumUrl;
            }
        }

        [Test]
        public async Task Connect_RejectsAccountWithoutDisplayName()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();
            string oldSecret = Properties.DISCOURSE_CONNECT_SECRET;
            string oldForumUrl = Properties.DISCOURSE_FORUM_URL;

            try
            {
                Properties.DISCOURSE_CONNECT_SECRET = Secret;
                Properties.DISCOURSE_FORUM_URL = ForumUrl;

                const string accountName = "namelessaccount";
                host.Database.AddObject(CreateVerifiedAccount(accountName, null));
                string token = host.SignInAccount(accountName);

                using HttpRequestMessage request = CreateSsoRequest(token);
                HttpResponseMessage response = await host.Client.SendAsync(request);
                string responseBody = await response.Content.ReadAsStringAsync();

                ClassicAssert.AreEqual(HttpStatusCode.OK, response.StatusCode, responseBody);
                ClassicAssert.IsTrue(responseBody.Contains("Set your Blackthorn display name before logging into the forum.", StringComparison.Ordinal), responseBody);
                ClassicAssert.IsNull(response.Headers.Location);
            }
            finally
            {
                Properties.DISCOURSE_CONNECT_SECRET = oldSecret;
                Properties.DISCOURSE_FORUM_URL = oldForumUrl;
            }
        }

        [TestCase(5, "false")]
        [TestCase(6, "true")]
        public async Task Connect_DerivesStaffClaimFromServerSidePrivilegeLevel(int privilegeLevel, string expectedStaff)
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();
            string oldSecret = Properties.DISCOURSE_CONNECT_SECRET;
            string oldForumUrl = Properties.DISCOURSE_FORUM_URL;

            try
            {
                Properties.DISCOURSE_CONNECT_SECRET = Secret;
                Properties.DISCOURSE_FORUM_URL = ForumUrl;

                string accountName = $"stafflevel{privilegeLevel}";
                DbAccount account = CreateVerifiedAccount(accountName, $"Staff Level {privilegeLevel}");
                account.PrivLevel = (uint) privilegeLevel;
                host.Database.AddObject(account);
                string token = host.SignInAccount(accountName);

                using HttpRequestMessage request = CreateSsoRequest(token);
                HttpResponseMessage response = await host.Client.SendAsync(request);
                string responseBody = await response.Content.ReadAsStringAsync();

                ClassicAssert.AreEqual(HttpStatusCode.Redirect, response.StatusCode, responseBody);
                Dictionary<string, string> redirectQuery = ParseQueryString(response.Headers.Location.Query);
                Dictionary<string, string> payload = ParseQueryString(Encoding.UTF8.GetString(
                    Convert.FromBase64String(redirectQuery["sso"])));
                ClassicAssert.AreEqual(expectedStaff, payload["blackthorn_staff"]);
            }
            finally
            {
                Properties.DISCOURSE_CONNECT_SECRET = oldSecret;
                Properties.DISCOURSE_FORUM_URL = oldForumUrl;
            }
        }

        [TestCase(PhpBbCallbackUrl, HttpStatusCode.Redirect)]
        [TestCase("https://forumm.blackthorn-daoc.com/GAME-CALLBACK.php", HttpStatusCode.BadRequest)]
        [TestCase("https://forumm.blackthorn-daoc.com/game-callback.php/extra", HttpStatusCode.BadRequest)]
        [TestCase("https://forumm.blackthorn-daoc.com/game-callback.php?next=https://evil.example", HttpStatusCode.BadRequest)]
        [TestCase("https://forumm.blackthorn-daoc.com/other-callback.php", HttpStatusCode.BadRequest)]
        public async Task Connect_RequiresExactConfiguredPhpBbCallback(string returnUrl, HttpStatusCode expectedStatus)
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();
            string oldSecret = Properties.DISCOURSE_CONNECT_SECRET;
            string oldForumUrl = Properties.DISCOURSE_FORUM_URL;
            string oldReturnUrls = Properties.FORUM_SSO_RETURN_URLS;

            try
            {
                Properties.DISCOURSE_CONNECT_SECRET = Secret;
                Properties.DISCOURSE_FORUM_URL = ForumUrl;
                Properties.FORUM_SSO_RETURN_URLS = PhpBbCallbackUrl;

                const string accountName = "phpbbaccount";
                host.Database.AddObject(CreateVerifiedAccount(accountName, "phpBB Hero"));
                string token = host.SignInAccount(accountName);

                using HttpRequestMessage request = CreateSsoRequest(token, returnUrl);
                HttpResponseMessage response = await host.Client.SendAsync(request);
                string responseBody = await response.Content.ReadAsStringAsync();

                ClassicAssert.AreEqual(expectedStatus, response.StatusCode, responseBody);
                if (expectedStatus == HttpStatusCode.Redirect)
                {
                    ClassicAssert.AreEqual(PhpBbCallbackUrl, response.Headers.Location.GetLeftPart(UriPartial.Path));
                }
                else
                {
                    ClassicAssert.AreEqual("Invalid forum return URL.", responseBody);
                }
            }
            finally
            {
                Properties.DISCOURSE_CONNECT_SECRET = oldSecret;
                Properties.DISCOURSE_FORUM_URL = oldForumUrl;
                Properties.FORUM_SSO_RETURN_URLS = oldReturnUrls;
            }
        }

        [Test]
        [TestCase(1, "loyalist-alb", true)]
        [TestCase(1, "loyalist-alb", false)]
        [TestCase(2, "loyalist-mid", true)]
        [TestCase(2, "loyalist-mid", false)]
        [TestCase(3, "loyalist-hib", true)]
        [TestCase(3, "loyalist-hib", false)]
        public async Task Connect_ForumGroupsFollowOathInsteadOfRank(int realm, string realmGroup, bool sworn)
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();
            string oldSecret = Properties.DISCOURSE_CONNECT_SECRET;
            string oldForumUrl = Properties.DISCOURSE_FORUM_URL;
            bool oldRealmStandingEnabled = Properties.REALM_STANDING_ENABLED;
            bool oldRealmStandingStaffOnly = Properties.REALM_STANDING_STAFF_ONLY;

            try
            {
                Properties.DISCOURSE_CONNECT_SECRET = Secret;
                Properties.DISCOURSE_FORUM_URL = ForumUrl;
                Properties.REALM_STANDING_ENABLED = true;

                // This account is a plain player, and the case under test is the forum group rather
                // than who is allowed to hold standing at all.
                Properties.REALM_STANDING_STAFF_ONLY = false;

                string accountName = $"standingaccount{realm}{(sworn ? "sworn" : "neutral")}";
                host.Database.AddObject(CreateVerifiedAccount(accountName, "Standing Forum Hero"));

                // The oath grants membership immediately; no rank-six requirement remains.
                host.Database.AddObject(new DBRealmStandingAccount
                {
                    AccountName = accountName,
                    SwornRealm = sworn ? (byte)realm : (byte)0,
                    SwornAt = DateTime.UtcNow
                });
                host.Database.AddObject(new DBRealmStanding
                {
                    AccountName = accountName,
                    Realm = (byte)realm,
                    Rank = sworn ? 1 : 8,
                    StandingPoints = RealmStandingCatalog.GetThreshold(sworn ? 1 : 8),
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                });

                ClassicAssert.AreEqual(sworn, RealmStandingBonusMgr.TryGetBonusRealm(accountName, EStandingBonus.StandingChannel, out eRealm standingRealm, out _));
                ClassicAssert.AreEqual(sworn ? (eRealm)realm : eRealm.None, standingRealm);

                string token = host.SignInAccount(accountName);
                using HttpRequestMessage request = CreateSsoRequest(token);
                HttpResponseMessage response = await host.Client.SendAsync(request);

                ClassicAssert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
                Dictionary<string, string> redirectQuery = ParseQueryString(response.Headers.Location.Query);
                Dictionary<string, string> payload = ParseQueryString(Encoding.UTF8.GetString(Convert.FromBase64String(redirectQuery["sso"])));
                if (sworn)
                    ClassicAssert.AreEqual($"loyalist,{realmGroup}", payload["add_groups"]);
                else
                    ClassicAssert.IsFalse(payload.ContainsKey("add_groups"));
            }
            finally
            {
                Properties.DISCOURSE_CONNECT_SECRET = oldSecret;
                Properties.DISCOURSE_FORUM_URL = oldForumUrl;
                Properties.REALM_STANDING_ENABLED = oldRealmStandingEnabled;
                Properties.REALM_STANDING_STAFF_ONLY = oldRealmStandingStaffOnly;
            }
        }

        private static DbAccount CreateVerifiedAccount(string accountName, string displayName)
        {
            return new DbAccount
            {
                Name = accountName,
                Mail = $"{accountName}@example.com",
                Password = "test",
                PrivLevel = 1,
                DisplayName = displayName,
                CustomParams =
                [
                    new DbAccountXCustomParam(accountName, "bt_email_verified_utc", DateTime.UtcNow.ToString("o"))
                ]
            };
        }

        private static HttpRequestMessage CreateSsoRequest(string token, string returnUrl = "https://forum.blackthorn-daoc.com/session/sso_login")
        {
            string payload = $"nonce=test-nonce&return_sso_url={Uri.EscapeDataString(returnUrl)}";
            string sso = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
            string sig = ComputeHmacHex(sso, Secret);

            var request = new HttpRequestMessage(HttpMethod.Get, $"/discourse/connect?sso={Uri.EscapeDataString(sso)}&sig={sig}");
            request.Headers.Add("BT", token);
            return request;
        }

        private static Dictionary<string, string> ParseQueryString(string query)
        {
            return query.TrimStart('?')
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=', 2))
                .ToDictionary(
                    pieces => Uri.UnescapeDataString(pieces[0].Replace("+", " ")),
                    pieces => pieces.Length > 1 ? Uri.UnescapeDataString(pieces[1].Replace("+", " ")) : string.Empty,
                    StringComparer.OrdinalIgnoreCase);
        }

        private static string ComputeHmacHex(string value, string secret)
        {
            using HMACSHA256 hmac = new(Encoding.UTF8.GetBytes(secret));
            return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
        }
    }
}
