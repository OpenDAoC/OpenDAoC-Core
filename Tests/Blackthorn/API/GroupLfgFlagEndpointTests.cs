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

        [Test]
        public async Task ClearFlagsForAccount_RemovesAllAccountFlags()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();

            const string accountName = "offlineflagger";

            host.Database.AddObject(CreateFlag("active-flag", accountName, "character-offlineflagger-001", DateTime.UtcNow.AddHours(1)));
            host.Database.AddObject(CreateFlag("expired-flag", accountName, "character-offlineflagger-002", DateTime.UtcNow.AddHours(-1)));
            host.Database.AddObject(CreateFlag("other-flag", "otheraccount", "character-other-001", DateTime.UtcNow.AddHours(1)));

            LiveGroupFinderService.Instance.ClearFlagsForAccount(accountName);

            List<DbLfgFlag> flags = host.Database.SelectAllObjects<DbLfgFlag>();
            ClassicAssert.AreEqual(1, flags.Count);
            ClassicAssert.AreEqual("otheraccount", flags[0].AccountName);
        }

        [Test]
        public async Task ReplaceGroupLfgFlags_RejectsCharactersFromOtherRealms()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();

            const string accountName = "mixedrealmflagger";

            host.Database.AddObject(new DbAccount
            {
                Name = accountName,
                Password = "test",
                PrivLevel = 1
            });
            host.Database.AddObject(new DbCoreCharacter
            {
                ObjectId = "character-mixedrealm-mid",
                AccountName = accountName,
                Name = "Midactive",
                Level = 30,
                Realm = (int)eRealm.Midgard,
                Class = 42,
                LastPlayed = DateTime.UtcNow
            });
            host.Database.AddObject(new DbCoreCharacter
            {
                ObjectId = "character-mixedrealm-alb",
                AccountName = accountName,
                Name = "Albinvalid",
                Level = 30,
                Realm = (int)eRealm.Albion,
                Class = 1,
                LastPlayed = DateTime.UtcNow.AddDays(-1)
            });

            string token = host.SignInAccount(accountName);
            using HttpRequestMessage request = host.CreateJsonRequest(
                HttpMethod.Post,
                "/group/lfg-flags",
                token,
                """
                {
                  "characterIds": ["character-mixedrealm-alb"]
                }
                """);

            HttpResponseMessage response = await host.Client.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();
            JObject json = JObject.Parse(responseBody);

            ClassicAssert.AreEqual(HttpStatusCode.OK, response.StatusCode, responseBody);
            ClassicAssert.AreEqual(false, (bool)json["success"], responseBody);
            StringAssert.Contains("Only Midgard characters", (string)json["error"]);
            ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbLfgFlag>());
        }

        [Test]
        public async Task ReplaceGroupLfgFlags_RejectsPermanentDeathLockedCharacters()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();

            const string accountName = "deadflagger";

            host.Database.AddObject(new DbAccount
            {
                Name = accountName,
                Password = "test",
                PrivLevel = 1
            });
            host.Database.AddObject(new DbCoreCharacter
            {
                ObjectId = "character-deadflagger-001",
                AccountName = accountName,
                Name = "Deadcore",
                Level = 30,
                Realm = (int)eRealm.Midgard,
                Class = 42,
                HCFlag = true,
                DeathCount = 1,
                LastPlayed = DateTime.UtcNow
            });

            string token = host.SignInAccount(accountName);
            using HttpRequestMessage request = host.CreateJsonRequest(
                HttpMethod.Post,
                "/group/lfg-flags",
                token,
                """
                {
                  "characterIds": ["character-deadflagger-001"]
                }
                """);

            HttpResponseMessage response = await host.Client.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();
            JObject json = JObject.Parse(responseBody);

            ClassicAssert.AreEqual(HttpStatusCode.OK, response.StatusCode, responseBody);
            ClassicAssert.AreEqual(false, (bool)json["success"], responseBody);
            StringAssert.Contains("Died in Hardcore", (string)json["error"]);
            ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbLfgFlag>());
        }

        [Test]
        public async Task OnPlayerLeave_ClearsFlagsWhenAccountHasNoInGameCharacters()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();

            const string accountName = "leavingflagger";
            var account = new DbAccount
            {
                Name = accountName,
                Password = "test",
                PrivLevel = 1,
                Characters = []
            };
            var character = new DbCoreCharacter
            {
                ObjectId = "character-leavingflagger-001",
                AccountName = accountName,
                Name = "Leaver",
                Level = 28,
                Realm = (int)eRealm.Albion,
                Class = 11
            };
            var client = new GameClient(null)
            {
                Account = account
            };
            var player = new GamePlayer(client, character);

            host.Database.AddObject(CreateFlag("leaving-flag", accountName, character.ObjectId, DateTime.UtcNow.AddHours(1)));

            ClientService.Instance.OnPlayerLeave(player);

            List<DbLfgFlag> flags = host.Database.SelectAllObjects<DbLfgFlag>();
            ClassicAssert.AreEqual(0, flags.Count);
        }

        private static DbLfgFlag CreateFlag(string objectId, string accountName, string characterId, DateTime expiresAt)
        {
            return new DbLfgFlag
            {
                ObjectId = objectId,
                CharacterId = characterId,
                AccountName = accountName,
                CharacterName = characterId,
                Level = 30,
                ClassId = 1,
                Realm = (int)eRealm.Albion,
                FlaggedAt = DateTime.UtcNow,
                ExpiresAt = expiresAt,
                Note = "test"
            };
        }
    }
}
