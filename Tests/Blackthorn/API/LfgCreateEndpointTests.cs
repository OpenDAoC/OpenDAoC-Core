using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using DOL.Database;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS.Blackthorn.API
{
    internal sealed class LfgCreateEndpointTests
    {
        [Test]
        public async Task CreatePosting_ReturnsPosting_WhenAccountOwnsCharacter()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();

            const string accountName = "lfgtester";
            const string characterId = "character-lfgtester-001";

            host.Database.AddObject(new DbAccount
            {
                Name = accountName,
                Password = "test",
                PrivLevel = 1
            });
            host.Database.AddObject(new DbCoreCharacter
            {
                ObjectId = characterId,
                AccountName = accountName,
                Name = "Lfgtester",
                Level = 24,
                Realm = (int)eRealm.Albion,
                Class = 1
            });

            string token = host.SignInAccount(accountName);
            using HttpRequestMessage request = host.CreateJsonRequest(
                HttpMethod.Post,
                "/lfg/create-posting",
                token,
                """
                {
                  "characterId": "character-lfgtester-001",
                  "activityType": 2,
                  "timeType": 0,
                  "objective": "Fast API endpoint test",
                  "minLevel": 20,
                  "maxLevel": 30,
                  "autosplitCoins": true,
                  "autosplitLoot": true,
                  "groupingMode": "open",
                  "maxGroupSize": 8
                }
                """);

            HttpResponseMessage response = await host.Client.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();
            JObject json = JObject.Parse(responseBody);

            ClassicAssert.AreEqual(HttpStatusCode.OK, response.StatusCode, responseBody);
            ClassicAssert.AreEqual(true, (bool)json["success"], responseBody);
            ClassicAssert.AreEqual("Lfgtester", (string)json["posting"]?["creatorName"], responseBody);
            ClassicAssert.AreEqual("PvELeveling", (string)json["posting"]?["activityType"], responseBody);
            ClassicAssert.AreEqual("open", (string)json["posting"]?["groupingMode"], responseBody);
            ClassicAssert.AreEqual(1, host.Database.GetObjectCount<DbLfgPosting>());
            ClassicAssert.AreEqual(1, host.Database.GetObjectCount<DbLfgPostingRole>());

            DbLfgPosting posting = host.Database.SelectAllObjects<DbLfgPosting>()[0];
            ClassicAssert.AreEqual("open", posting.GroupingMode);

            var activePosting = new LFGPosting { DBPosting = posting };
            ClassicAssert.LessOrEqual(activePosting.AgeInMinutes, 5);
        }
    }
}
