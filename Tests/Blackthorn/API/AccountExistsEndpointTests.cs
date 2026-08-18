using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using DOL.Database;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS.Blackthorn.API
{
    [NonParallelizable]
    internal sealed class AccountExistsEndpointTests
    {
        [TestCase("existingaccount", true)]
        [TestCase("  EXISTINGACCOUNT  ", true)]
        [TestCase("availableaccount", false)]
        public async Task AccountExists_ReturnsWhetherNormalizedAccountNameExists(string username, bool expectedExists)
        {
            const string apiKey = "account-exists-test-key";
            string originalApiKey = ServerProperties.Properties.BTAPI_KEY;
            ServerProperties.Properties.BTAPI_KEY = apiKey;

            try
            {
                await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();
                host.Database.AddObject(new DbAccount { Name = "existingaccount" });

                using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/account-exists")
                {
                    Content = new StringContent(
                        $$"""{"username":"{{username}}"}""",
                        Encoding.UTF8,
                        "application/json")
                };
                request.Headers.Add("BTAPI_KEY", apiKey);

                HttpResponseMessage response = await host.Client.SendAsync(request);
                JObject json = JObject.Parse(await response.Content.ReadAsStringAsync());

                ClassicAssert.AreEqual(true, (bool)json["success"]);
                ClassicAssert.AreEqual(expectedExists, (bool)json["exists"]);
            }
            finally
            {
                ServerProperties.Properties.BTAPI_KEY = originalApiKey;
            }
        }
    }
}
