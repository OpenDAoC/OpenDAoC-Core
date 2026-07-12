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

        [Test]
        [TestCase(1, "loyalist-alb")]
        [TestCase(2, "loyalist-mid")]
        [TestCase(3, "loyalist-hib")]
        public async Task Connect_AddsLoyalistGroupsForLoyalistIIMembers(int realm, string realmGroup)
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();
            string oldSecret = Properties.DISCOURSE_CONNECT_SECRET;
            string oldForumUrl = Properties.DISCOURSE_FORUM_URL;
            bool oldRealmLoyaltyEnabled = Properties.ENABLE_REALM_LOYALTY;

            try
            {
                Properties.DISCOURSE_CONNECT_SECRET = Secret;
                Properties.DISCOURSE_FORUM_URL = ForumUrl;
                Properties.ENABLE_REALM_LOYALTY = true;

                string accountName = $"loyalistaccount{realm}";
                host.Database.AddObject(CreateVerifiedAccount(accountName, "Loyal Forum Hero"));
                host.Database.AddObject(new DbAccountRealmLoyalty
                {
                    AccountName = accountName,
                    Realm = realm,
                    Status = RealmLoyaltyService.StatusActive,
                    DeclaredAt = DateTime.UtcNow
                });
                for (int day = 0; day < 17; day++)
                {
                    host.Database.AddObject(new DbAccountRealmLoyaltyDailyPoint
                    {
                        AccountName = accountName,
                        Realm = realm,
                        EarnedDate = DateTime.UtcNow.Date.AddDays(-day),
                        Played = true,
                        Grouped = true,
                        NewContact = true,
                        UpdatedAt = DateTime.UtcNow
                    });
                }

                ClassicAssert.IsTrue(RealmLoyaltyService.TryGetActiveLoyaltyRealmAtOrAboveTier(accountName, 2, out eRealm loyaltyRealm));
                ClassicAssert.AreEqual((eRealm)realm, loyaltyRealm);

                string token = host.SignInAccount(accountName);
                using HttpRequestMessage request = CreateSsoRequest(token);
                HttpResponseMessage response = await host.Client.SendAsync(request);

                ClassicAssert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
                Dictionary<string, string> redirectQuery = ParseQueryString(response.Headers.Location.Query);
                Dictionary<string, string> payload = ParseQueryString(Encoding.UTF8.GetString(Convert.FromBase64String(redirectQuery["sso"])));
                ClassicAssert.AreEqual($"loyalist,{realmGroup}", payload["add_groups"]);
            }
            finally
            {
                Properties.DISCOURSE_CONNECT_SECRET = oldSecret;
                Properties.DISCOURSE_FORUM_URL = oldForumUrl;
                Properties.ENABLE_REALM_LOYALTY = oldRealmLoyaltyEnabled;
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

        private static HttpRequestMessage CreateSsoRequest(string token)
        {
            string payload = "nonce=test-nonce&return_sso_url=https%3A%2F%2Fforum.blackthorn-daoc.com%2Fsession%2Fsso_login";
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
