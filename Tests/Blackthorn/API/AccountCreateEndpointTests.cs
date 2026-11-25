using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using DOL.Database;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS.Blackthorn.API
{
    internal sealed class AccountCreateEndpointTests
    {
        [TestCase("bad-name")]
        [TestCase("bad_name")]
        [TestCase("bad.name")]
        [TestCase("bad name")]
        public async Task CreateAccount_RejectsNonAlphanumericAccountName(string username)
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();

            using var request = new HttpRequestMessage(HttpMethod.Post, "/account/create")
            {
                Content = new StringContent(
                    $$"""
                    {
                      "username": "{{username}}",
                      "password": "validpass",
                      "version": "9.9.9"
                    }
                    """,
                    Encoding.UTF8,
                    "application/json")
            };

            HttpResponseMessage response = await host.Client.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();
            JObject json = JObject.Parse(responseBody);

            ClassicAssert.AreEqual(HttpStatusCode.OK, response.StatusCode, responseBody);
            ClassicAssert.AreEqual(false, (bool)json["success"], responseBody);
            ClassicAssert.AreEqual("Account names can only contain letters and numbers.", (string)json["error"], responseBody);
            ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbAccount>());
        }

        [Test]
        public async Task CreateAccount_RejectsPasswordsShorterThanFourCharacters()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();

            using var request = new HttpRequestMessage(HttpMethod.Post, "/account/create")
            {
                Content = new StringContent(
                    """
                    {
                      "username": "shortpass",
                      "password": "abc",
                      "version": "9.9.9"
                    }
                    """,
                    Encoding.UTF8,
                    "application/json")
            };

            HttpResponseMessage response = await host.Client.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();
            JObject json = JObject.Parse(responseBody);

            ClassicAssert.AreEqual(HttpStatusCode.OK, response.StatusCode, responseBody);
            ClassicAssert.AreEqual(false, (bool)json["success"], responseBody);
            ClassicAssert.AreEqual("Your password must be at least 4 characters long!", (string)json["error"], responseBody);
            ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbAccount>());
        }

        [Test]
        public async Task CreateAccount_StillRejectsPasswordsOverGameLimit()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();

            using var request = new HttpRequestMessage(HttpMethod.Post, "/account/create")
            {
                Content = new StringContent(
                    $$"""
                    {
                      "username": "toolongpass",
                      "password": "{{new string('a', 21)}}",
                      "version": "9.9.9"
                    }
                    """,
                    Encoding.UTF8,
                    "application/json")
            };

            HttpResponseMessage response = await host.Client.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();
            JObject json = JObject.Parse(responseBody);

            ClassicAssert.AreEqual(HttpStatusCode.OK, response.StatusCode, responseBody);
            ClassicAssert.AreEqual(false, (bool)json["success"], responseBody);
            ClassicAssert.AreEqual("Your password is too long for the game to handle!", (string)json["error"], responseBody);
            ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbAccount>());
        }
    }
}
