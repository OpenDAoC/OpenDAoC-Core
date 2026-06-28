using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using DOL.Database;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS.Blackthorn.API
{
    internal sealed class GroupLfgFlagEndpointTests
    {
        [Test]
        public async Task ReplaceGroupLfgFlags_InsertsFlagWithCharacterSnapshot()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();

            const string accountName = "groupflagger";
            const string characterId = "character-groupflagger-001";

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
                Name = "Flaggalot",
                Level = 32,
                Realm = (int)eRealm.Midgard,
                Class = 42,
                LastPlayed = DateTime.UtcNow
            });

            string token = host.SignInAccount(accountName);
            using HttpRequestMessage request = host.CreateJsonRequest(
                HttpMethod.Post,
                "/group/lfg-flags",
                token,
                """
                {
                  "characterIds": ["character-groupflagger-001"],
                  "note": "ready for a dungeon"
                }
                """);

            HttpResponseMessage response = await host.Client.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();
            JObject json = JObject.Parse(responseBody);

            ClassicAssert.AreEqual(HttpStatusCode.OK, response.StatusCode, responseBody);
            ClassicAssert.AreEqual(true, (bool)json["success"], responseBody);

            List<DbLfgFlag> flags = host.Database.SelectAllObjects<DbLfgFlag>();
            ClassicAssert.AreEqual(1, flags.Count);
            ClassicAssert.AreEqual(characterId, flags[0].CharacterId);
            ClassicAssert.AreEqual(accountName, flags[0].AccountName);
            ClassicAssert.AreEqual("Flaggalot", flags[0].CharacterName);
            ClassicAssert.AreEqual(32, flags[0].Level);
            ClassicAssert.AreEqual(42, flags[0].ClassId);
            ClassicAssert.AreEqual((int)eRealm.Midgard, flags[0].Realm);
            ClassicAssert.AreEqual("ready for a dungeon", flags[0].Note);
        }
    }
}
