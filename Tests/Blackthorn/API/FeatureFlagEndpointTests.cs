using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.Services;
using DOL.GS.ServerRules;
using DOL.GS.API;
using DOL.GS.PacketHandler.Client.v168;
using JWT.Algorithms;
using JWT.Builder;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS.Blackthorn.API
{
    internal sealed class FeatureFlagEndpointTests
    {
        [Test]
        public async Task ListFlags_ReturnsSeededFlagsAsInactive()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);

            (HttpStatusCode status, JObject body) = await SendAsync(host, HttpMethod.Get, "/admin/feature-flags", adminToken);

            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.AreEqual(true, (bool)body["success"]);
            ClassicAssert.AreEqual(FeatureFlagService.SupportedFlags.Count, (int)body["total"]);

            JArray items = (JArray)body["items"];
            ClassicAssert.AreEqual(FeatureFlagService.SupportedFlags.Count, items.Count);
            foreach (JObject item in items)
            {
                ClassicAssert.AreEqual(false, (bool)item["isActive"]);
                ClassicAssert.AreEqual(1, (int)item["revision"]);
                ClassicAssert.AreEqual(0, (int)item["characterGrantCount"]);
                ClassicAssert.AreEqual(0, (int)item["accountGrantCount"]);
            }
        }

        [Test]
        public async Task AdminRoutes_RequireAuthenticationAndAdministratorAuthorization()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();

            (HttpStatusCode noTokenStatus, _) = await SendAsync(host, HttpMethod.Get, "/admin/feature-flags", null);
            ClassicAssert.AreEqual(HttpStatusCode.Unauthorized, noTokenStatus);

            string playerToken = host.SignInAccount("player", privLevel: 1);
            (HttpStatusCode playerStatus, JObject playerBody) = await SendAsync(host, HttpMethod.Get, "/admin/feature-flags", playerToken);
            ClassicAssert.AreEqual(HttpStatusCode.Forbidden, playerStatus);
            StringAssert.Contains("Administrator", (string)playerBody["error"]);
        }

        [Test]
        public async Task UnsupportedKey_IsRejectedByAdministrativeApis()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);

            (HttpStatusCode getStatus, _) = await SendAsync(host, HttpMethod.Get, "/admin/feature-flags/unknown-key", adminToken);
            ClassicAssert.AreEqual(HttpStatusCode.NotFound, getStatus);

            (HttpStatusCode grantStatus, _) = await SendAsync(
                host,
                HttpMethod.Put,
                "/admin/feature-flags/unknown-key/characters/char-1",
                adminToken,
                json: "{}",
                ifMatch: "\"1\"");
            ClassicAssert.AreEqual(HttpStatusCode.NotFound, grantStatus);
        }

        [Test]
        public async Task GetConfig_ReturnsSingleConfiguration()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);

            (HttpStatusCode status, JObject body) = await SendAsync(host, HttpMethod.Get, "/admin/feature-flags/new-crafting-ui", adminToken);

            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.AreEqual("new-crafting-ui", (string)body["key"]);
            ClassicAssert.AreEqual("NewCraftingUi", (string)body["enumName"]);
            ClassicAssert.AreEqual(false, (bool)body["isActive"]);
            ClassicAssert.AreEqual(1, (int)body["revision"]);
        }

        [Test]
        public async Task PatchConfig_UpdatesFieldsAndIncrementsRevision()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);

            (HttpStatusCode status, JObject body) = await SendAsync(
                host,
                HttpMethod.Patch,
                "/admin/feature-flags/new-crafting-ui",
                adminToken,
                json: """{ "isActive": true, "minPrivLevel": 2 }""",
                ifMatch: "\"1\"");

            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.AreEqual(true, (bool)body["config"]["isActive"]);
            ClassicAssert.AreEqual(2, (int)body["config"]["minPrivLevel"]);
            ClassicAssert.AreEqual(2, (int)body["config"]["revision"]);

            DbFeatureFlag row = host.Database.FindObjectByKey<DbFeatureFlag>("new-crafting-ui");
            ClassicAssert.AreEqual(true, row.IsActive);
            ClassicAssert.AreEqual(2, row.MinPrivLevel);
            ClassicAssert.AreEqual(2, row.Revision);
        }

        [Test]
        public async Task PatchConfig_ExplicitNullClearsPrivilegeRule()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);

            await SendAsync(
                host,
                HttpMethod.Patch,
                "/admin/feature-flags/new-crafting-ui",
                adminToken,
                json: """{ "minPrivLevel": 2 }""",
                ifMatch: "\"1\"");

            (HttpStatusCode status, JObject body) = await SendAsync(
                host,
                HttpMethod.Patch,
                "/admin/feature-flags/new-crafting-ui",
                adminToken,
                json: """{ "minPrivLevel": null }""",
                ifMatch: "\"2\"");

            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.AreEqual(JTokenType.Null, body["config"]["minPrivLevel"].Type);
            ClassicAssert.AreEqual(3, (int)body["config"]["revision"]);

            // The DB column is non-nullable; 0 is the internal sentinel for "no rule".
            DbFeatureFlag row = host.Database.FindObjectByKey<DbFeatureFlag>("new-crafting-ui");
            ClassicAssert.AreEqual(0, row.MinPrivLevel);
            ClassicAssert.IsNull(FeatureFlagService.GetConfiguration("new-crafting-ui").MinPrivLevel);
        }

        [Test]
        public async Task PatchConfig_StaleRevision_Returns412AndLeavesConfigurationUnchanged()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);

            (HttpStatusCode status, JObject body) = await SendAsync(
                host,
                HttpMethod.Patch,
                "/admin/feature-flags/new-crafting-ui",
                adminToken,
                json: """{ "isActive": true }""",
                ifMatch: "\"99\"");

            ClassicAssert.AreEqual(HttpStatusCode.PreconditionFailed, status);
            ClassicAssert.AreEqual(1, (int)body["currentRevision"]);

            DbFeatureFlag row = host.Database.FindObjectByKey<DbFeatureFlag>("new-crafting-ui");
            ClassicAssert.AreEqual(false, row.IsActive);
            ClassicAssert.AreEqual(1, row.Revision);
        }

        [Test]
        public async Task PatchConfig_MissingIfMatch_Returns400()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);

            (HttpStatusCode status, _) = await SendAsync(
                host,
                HttpMethod.Patch,
                "/admin/feature-flags/new-crafting-ui",
                adminToken,
                json: """{ "isActive": true }""");

            ClassicAssert.AreEqual(HttpStatusCode.BadRequest, status);
        }

        [Test]
        public async Task CharacterGrant_PutDelete_IsIdempotentAndIncrementsRevisionOnChange()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);
            SeedPlayer(host, "character-owner", "char-1");
            const string uri = "/admin/feature-flags/new-crafting-ui/characters/char-1";

            (HttpStatusCode put1, JObject put1Body) = await SendAsync(host, HttpMethod.Put, uri, adminToken, json: "{}", ifMatch: "\"1\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, put1);
            ClassicAssert.AreEqual(1, (int)put1Body["config"]["characterGrantCount"]);
            ClassicAssert.AreEqual(2, (int)put1Body["config"]["revision"]);

            (HttpStatusCode put2, JObject put2Body) = await SendAsync(host, HttpMethod.Put, uri, adminToken, json: "{}", ifMatch: "\"2\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, put2);
            ClassicAssert.AreEqual(1, (int)put2Body["config"]["characterGrantCount"]);
            ClassicAssert.AreEqual(2, (int)put2Body["config"]["revision"]);

            (HttpStatusCode listStatus, JObject listBody) = await SendAsync(host, HttpMethod.Get, "/admin/feature-flags/new-crafting-ui/characters", adminToken);
            ClassicAssert.AreEqual(HttpStatusCode.OK, listStatus);
            ClassicAssert.AreEqual(1, ((JArray)listBody["items"]).Count);
            ClassicAssert.AreEqual("char-1", (string)((JArray)listBody["items"])[0]);

            (HttpStatusCode delete1, JObject delete1Body) = await SendAsync(host, HttpMethod.Delete, uri, adminToken, json: "{}", ifMatch: "\"2\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, delete1);
            ClassicAssert.AreEqual(0, (int)delete1Body["config"]["characterGrantCount"]);
            ClassicAssert.AreEqual(3, (int)delete1Body["config"]["revision"]);

            (HttpStatusCode delete2, _) = await SendAsync(host, HttpMethod.Delete, uri, adminToken, json: "{}", ifMatch: "\"3\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, delete2);
        }

        [Test]
        public async Task AccountGrant_PutDelete_IsIdempotent()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);
            SeedPlayer(host, "vip-account", "vip-character");
            const string uri = "/admin/feature-flags/improved-quest-tracker/accounts/vip-account";

            (HttpStatusCode put1, JObject put1Body) = await SendAsync(host, HttpMethod.Put, uri, adminToken, json: "{}", ifMatch: "\"1\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, put1);
            ClassicAssert.AreEqual(1, (int)put1Body["config"]["accountGrantCount"]);

            (HttpStatusCode put2, JObject put2Body) = await SendAsync(host, HttpMethod.Put, uri, adminToken, json: "{}", ifMatch: "\"2\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, put2);
            ClassicAssert.AreEqual(2, (int)put2Body["config"]["revision"]);

            (HttpStatusCode listStatus, JObject listBody) = await SendAsync(host, HttpMethod.Get, "/admin/feature-flags/improved-quest-tracker/accounts", adminToken);
            ClassicAssert.AreEqual(HttpStatusCode.OK, listStatus);
            ClassicAssert.AreEqual(1, ((JArray)listBody["items"]).Count);

            (HttpStatusCode delete1, JObject delete1Body) = await SendAsync(host, HttpMethod.Delete, uri, adminToken, json: "{}", ifMatch: "\"2\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, delete1);
            ClassicAssert.AreEqual(0, (int)delete1Body["config"]["accountGrantCount"]);
        }

        [Test]
        public async Task PlayerApi_ReturnsEffectiveFlagsForOwnedCharacter()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            SeedPlayer(host, "testplayer", "char-owner");

            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);
            string playerToken = host.SignInAccount("testplayer");

            await SendAsync(
                host,
                HttpMethod.Patch,
                "/admin/feature-flags/new-crafting-ui",
                adminToken,
                json: """{ "isActive": true }""",
                ifMatch: "\"1\"");

            (HttpStatusCode grantStatus, _) = await SendAsync(
                host,
                HttpMethod.Put,
                "/admin/feature-flags/new-crafting-ui/characters/char-owner",
                adminToken,
                json: "{}",
                ifMatch: "\"2\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, grantStatus);

            (HttpStatusCode status, JObject body) = await SendAsync(host, HttpMethod.Get, "/feature-flags?characterId=char-owner", playerToken);

            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.AreEqual(true, (bool)body["success"]);
            JArray flags = (JArray)body["flags"];
            ClassicAssert.AreEqual(FeatureFlagService.SupportedFlags.Count, flags.Count);

            JObject crafting = FindFlag(flags, "new-crafting-ui");
            ClassicAssert.AreEqual("NewCraftingUi", (string)crafting["enumName"]);
            ClassicAssert.AreEqual(true, (bool)crafting["enabled"]);

            JObject tracker = FindFlag(flags, "improved-quest-tracker");
            ClassicAssert.AreEqual(false, (bool)tracker["enabled"]);
        }

        [Test]
        public async Task PlayerApi_RejectsCharacterOwnedByAnotherAccount()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();

            host.Database.AddObject(new DbAccount { Name = "testplayer", Password = "test", PrivLevel = 1 });
            host.Database.AddObject(new DbCoreCharacter
            {
                ObjectId = "char-other",
                AccountName = "someoneelse",
                Name = "Other",
                Level = 10,
                Realm = (int)eRealm.Albion,
                Class = 1
            });

            string playerToken = host.SignInAccount("testplayer");
            (HttpStatusCode status, JObject body) = await SendAsync(host, HttpMethod.Get, "/feature-flags?characterId=char-other", playerToken);

            ClassicAssert.AreEqual(HttpStatusCode.Forbidden, status);
            StringAssert.Contains("does not belong", (string)body["error"]);
        }

        [Test]
        public async Task PlayerApi_AccountOnlyEvaluation_IgnoresCharacterGrants()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            SeedPlayer(host, "testplayer", "char-owner");

            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);
            string playerToken = host.SignInAccount("testplayer");

            await SendAsync(
                host,
                HttpMethod.Patch,
                "/admin/feature-flags/new-crafting-ui",
                adminToken,
                json: """{ "isActive": true }""",
                ifMatch: "\"1\"");

            await SendAsync(
                host,
                HttpMethod.Put,
                "/admin/feature-flags/new-crafting-ui/characters/char-owner",
                adminToken,
                json: "{}",
                ifMatch: "\"2\"");

            (HttpStatusCode status, JObject body) = await SendAsync(host, HttpMethod.Get, "/feature-flags", playerToken);

            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            JObject crafting = FindFlag((JArray)body["flags"], "new-crafting-ui");
            ClassicAssert.AreEqual(false, (bool)crafting["enabled"]);
        }

        [Test]
        public async Task PlayerApi_ResolvesPrivilegeLevelFromTheServer()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            SeedPlayer(host, "testplayer", "char-owner", privLevel: 5);

            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);
            string playerToken = host.SignInAccount("testplayer");

            await SendAsync(
                host,
                HttpMethod.Patch,
                "/admin/feature-flags/new-crafting-ui",
                adminToken,
                json: """{ "isActive": true, "minPrivLevel": 4 }""",
                ifMatch: "\"1\"");

            (HttpStatusCode status, JObject body) = await SendAsync(host, HttpMethod.Get, "/feature-flags?characterId=char-owner", playerToken);

            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            JObject crafting = FindFlag((JArray)body["flags"], "new-crafting-ui");
            ClassicAssert.AreEqual(true, (bool)crafting["enabled"]);
        }

        [Test]
        public async Task AdminEvaluate_ExplainsMatchingRulesForCharacter()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            SeedPlayer(host, "testplayer", "char-owner", privLevel: 3);

            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);

            await SendAsync(
                host,
                HttpMethod.Patch,
                "/admin/feature-flags/improved-quest-tracker",
                adminToken,
                json: """{ "isActive": true }""",
                ifMatch: "\"1\"");

            await SendAsync(
                host,
                HttpMethod.Put,
                "/admin/feature-flags/improved-quest-tracker/accounts/testplayer",
                adminToken,
                json: "{}",
                ifMatch: "\"2\"");

            (HttpStatusCode status, JObject body) = await SendAsync(host, HttpMethod.Get, "/admin/feature-flags/evaluate?characterId=char-owner", adminToken);

            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.AreEqual("char-owner", (string)body["characterId"]);
            ClassicAssert.AreEqual("testplayer", (string)body["accountName"]);
            ClassicAssert.AreEqual(3, (int)body["privLevel"]);

            JArray flags = (JArray)body["flags"];
            JObject tracker = FindFlag(flags, "improved-quest-tracker");
            ClassicAssert.AreEqual(true, (bool)tracker["enabled"]);
            ClassicAssert.AreEqual(true, (bool)tracker["isActive"]);
            CollectionAssert.AreEqual(new[] { "account" }, ((JArray)tracker["matchedRules"]).ToObject<string[]>());
        }

        [Test]
        public async Task GrantRemoval_DoesNotRemoveAccessSuppliedByAnotherRule()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            SeedPlayer(host, "testplayer", "char-owner");

            string adminToken = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);

            await SendAsync(host, HttpMethod.Patch, "/admin/feature-flags/new-crafting-ui", adminToken, json: """{ "isActive": true }""", ifMatch: "\"1\"");
            await SendAsync(host, HttpMethod.Put, "/admin/feature-flags/new-crafting-ui/accounts/testplayer", adminToken, json: "{}", ifMatch: "\"2\"");
            await SendAsync(host, HttpMethod.Put, "/admin/feature-flags/new-crafting-ui/characters/char-owner", adminToken, json: "{}", ifMatch: "\"3\"");
            await SendAsync(host, HttpMethod.Delete, "/admin/feature-flags/new-crafting-ui/characters/char-owner", adminToken, json: "{}", ifMatch: "\"4\"");

            (HttpStatusCode status, JObject body) = await SendAsync(host, HttpMethod.Get, "/admin/feature-flags/evaluate?characterId=char-owner", adminToken);

            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            JObject crafting = FindFlag((JArray)body["flags"], "new-crafting-ui");
            ClassicAssert.AreEqual(true, (bool)crafting["enabled"]);
            CollectionAssert.AreEqual(new[] { "account" }, ((JArray)crafting["matchedRules"]).ToObject<string[]>());
        }

        [Test]
        public async Task Seeding_PreservesExistingConfigurationAndCreatesMissingFlagsInactive()
        {
            await using ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();

            host.Database.AddObject(new DbFeatureFlag
            {
                Key = "new-crafting-ui",
                IsActive = true,
                Description = "custom description",
                MinPrivLevel = 4,
                Revision = 9
            });

            FeatureFlagService.Init(new InMemoryFeatureFlagPersistence(host.Database));

            DbFeatureFlag preserved = host.Database.FindObjectByKey<DbFeatureFlag>("new-crafting-ui");
            ClassicAssert.AreEqual(true, preserved.IsActive);
            ClassicAssert.AreEqual("custom description", preserved.Description);
            ClassicAssert.AreEqual(4, preserved.MinPrivLevel);
            ClassicAssert.AreEqual(9, preserved.Revision);

            DbFeatureFlag created = host.Database.FindObjectByKey<DbFeatureFlag>("improved-quest-tracker");
            ClassicAssert.NotNull(created);
            ClassicAssert.AreEqual(false, created.IsActive);
            ClassicAssert.AreEqual(1, created.Revision);

            ClassicAssert.AreEqual(FeatureFlagService.SupportedFlags.Count, FeatureFlagService.ListConfigurations().Count);
        }

        [TestCase("accounts")]
        [TestCase("characters")]
        public async Task GrantsRejectMissingTargetsButAllowOrphanRemoval(string scope)
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            string token = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);
            string uri = $"/admin/feature-flags/new-crafting-ui/{scope}/missing";
            (HttpStatusCode status, _) = await SendAsync(host, HttpMethod.Put, uri, token, ifMatch: "\"1\"");
            ClassicAssert.AreEqual(HttpStatusCode.BadRequest, status);
            ClassicAssert.AreEqual(1, FeatureFlagService.GetConfiguration("new-crafting-ui").Revision);
            DataObject orphan = scope == "accounts"
                ? new DbFeatureFlagAccount { FlagKey = "new-crafting-ui", AccountName = "missing" }
                : new DbFeatureFlagCharacter { FlagKey = "new-crafting-ui", CharacterId = "missing" };
            host.Database.AddObject(orphan);
            FeatureFlagService.Refresh();
            (status, _) = await SendAsync(host, HttpMethod.Delete, uri, token, ifMatch: "\"1\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.AreEqual(0, FeatureFlagService.GetConfiguration("new-crafting-ui").AccountGrantCount);
            ClassicAssert.AreEqual(0, FeatureFlagService.GetConfiguration("new-crafting-ui").CharacterGrantCount);
        }

        [TestCase("accounts", "owner")]
        [TestCase("characters", "character")]
        public async Task FailedGrantWritePreservesSnapshotAndRevisionAndCanBeRetried(string scope, string target)
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            SeedPlayer(host, "owner", "character");
            string token = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);
            string uri = $"/admin/feature-flags/new-crafting-ui/{scope}/{target}";
            var persistence = new InMemoryFeatureFlagPersistence(host.Database) { FailWrite = true };
            FeatureFlagService.Init(persistence);
            (HttpStatusCode status, _) = await SendAsync(host, HttpMethod.Put, uri, token, ifMatch: "\"1\"");
            ClassicAssert.AreEqual(HttpStatusCode.InternalServerError, status);
            ClassicAssert.AreEqual(1, host.Database.FindObjectByKey<DbFeatureFlag>("new-crafting-ui").Revision);
            ClassicAssert.AreEqual(1, FeatureFlagService.GetConfiguration("new-crafting-ui").Revision);
            ClassicAssert.AreEqual(0, FeatureFlagService.GetConfiguration("new-crafting-ui").AccountGrantCount);
            ClassicAssert.AreEqual(0, FeatureFlagService.GetConfiguration("new-crafting-ui").CharacterGrantCount);
            persistence.FailWrite = false;
            (status, _) = await SendAsync(host, HttpMethod.Put, uri, token, ifMatch: "\"1\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.AreEqual(2, FeatureFlagService.GetConfiguration("new-crafting-ui").Revision);
        }

        [Test]
        public async Task StaffLoginBypass_AccountGrantActivationRevocationAndMasterSwitch()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            SeedPlayer(host, "owner", "character");
            SeedPlayer(host, "other", "other-character");
            DbAccount owner = host.Database.FindObjectByKey<DbAccount>("owner");
            DbAccount other = host.Database.FindObjectByKey<DbAccount>("other");
            string admin = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);
            string token = host.SignInAccount("owner");
            const string uri = "/admin/feature-flags/bypass-staff-login";

            ClassicAssert.IsFalse(AbstractServerRules.IsStaffLoginAllowed(owner));
            (HttpStatusCode status, _) = await SendAsync(host, HttpMethod.Put, uri + "/accounts/owner", admin, ifMatch: "\"1\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.IsFalse(AbstractServerRules.IsStaffLoginAllowed(owner));

            (status, _) = await SendAsync(host, HttpMethod.Patch, uri, admin, json: """{ "isActive": true }""", ifMatch: "\"2\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.IsTrue(AbstractServerRules.IsStaffLoginAllowed(owner));
            ClassicAssert.IsFalse(AbstractServerRules.IsStaffLoginAllowed(other));
            ClassicAssert.IsTrue(FeatureFlagService.IsEnabledForAccount(FeatureFlagKey.BypassStaffLogin, owner));
            (status, JObject body) = await SendAsync(host, HttpMethod.Get, "/feature-flags", token);
            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.IsTrue((bool)FindFlag((JArray)body["flags"], "bypass-staff-login")["enabled"]);

            (status, _) = await SendAsync(host, HttpMethod.Patch, uri, admin, json: """{ "isActive": false }""", ifMatch: "\"3\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.IsFalse(AbstractServerRules.IsStaffLoginAllowed(owner));

            (status, _) = await SendAsync(host, HttpMethod.Patch, uri, admin, json: """{ "isActive": true }""", ifMatch: "\"4\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.IsTrue(AbstractServerRules.IsStaffLoginAllowed(owner));

            (status, _) = await SendAsync(host, HttpMethod.Delete, uri + "/accounts/owner", admin, ifMatch: "\"5\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            ClassicAssert.IsFalse(AbstractServerRules.IsStaffLoginAllowed(owner));
            ClassicAssert.IsFalse(FeatureFlagService.IsEnabledForAccount(FeatureFlagKey.BypassStaffLogin, owner));
        }

        [Test]
        public async Task StaffLoginBypass_CharacterGrantDoesNotPermitAccountLogin()
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            SeedPlayer(host, "owner", "character");
            DbAccount owner = host.Database.FindObjectByKey<DbAccount>("owner");
            string admin = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);
            const string uri = "/admin/feature-flags/bypass-staff-login";

            (HttpStatusCode status, _) = await SendAsync(host, HttpMethod.Patch, uri, admin, json: """{ "isActive": true }""", ifMatch: "\"1\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, status);
            (status, _) = await SendAsync(host, HttpMethod.Put, uri + "/characters/character", admin, ifMatch: "\"2\"");
            ClassicAssert.AreEqual(HttpStatusCode.OK, status);

            ClassicAssert.IsTrue(FeatureFlagService.IsEnabled(FeatureFlagKey.BypassStaffLogin, "owner", 1, "character"));
            ClassicAssert.IsFalse(FeatureFlagService.IsEnabledForAccount(FeatureFlagKey.BypassStaffLogin, owner));
            ClassicAssert.IsFalse(AbstractServerRules.IsStaffLoginAllowed(owner));
        }

        [TestCase("password")]
        [TestCase("token")]
        [TestCase("session")]
        public async Task StaffLoginBypass_LoginResponsesReflectCurrentFlag(string mode)
        {
            await using ApiEndpointTestHost host = await CreateHostAsync();
            SeedPlayer(host, "loginowner", "login-character");
            DbAccount owner = host.Database.FindObjectByKey<DbAccount>("loginowner");
            owner.Password = LoginRequestHandler.CryptPassword("test-password");
            string admin = host.SignInAccount("admin", privLevel: (int)ePrivLevel.Admin);
            RS256Algorithm previousAlgorithm = ApiHost.algorithm;
            string previousApiKey = ServerProperties.Properties.BTAPI_KEY;
            string previousLauncherError = ServerProperties.Properties.LAUNCHER_ERROR;
            using RSA privateKey = RSA.Create(2048);
            using RSA publicKey = RSA.Create();
            publicKey.ImportParameters(privateKey.ExportParameters(false));
            ApiHost.algorithm = new RS256Algorithm(publicKey, privateKey);
            ServerProperties.Properties.BTAPI_KEY = "feature-flag-test-key";
            ServerProperties.Properties.LAUNCHER_ERROR = string.Empty;

            try
            {
                // Account-home SQL is outside this in-memory fixture's scope.
                BTCache.Set("account_home_loginowner", () => new AccountHomeDto { accountName = owner.Name }, 60);
                string token = JwtBuilder.Create().WithAlgorithm(ApiHost.algorithm)
                    .AddClaim("account", owner.Name).AddClaim("privLevel", 1)
                    .AddClaim("version", "99.0.0").Encode();
                owner.AccessToken = token;
                host.Database.SaveObject(owner);
                const string uri = "/admin/feature-flags/bypass-staff-login";
                (HttpStatusCode status, _) = await SendAsync(host, HttpMethod.Patch, uri, admin,
                    json: """{ "isActive": true }""", ifMatch: "\"1\"");
                ClassicAssert.AreEqual(HttpStatusCode.OK, status);
                (status, _) = await SendAsync(host, HttpMethod.Put, uri + "/accounts/loginowner", admin, ifMatch: "\"2\"");
                ClassicAssert.AreEqual(HttpStatusCode.OK, status);

                foreach (bool expected in new[] { true, false })
                {
                    string path = mode == "session" ? "/internal/session/validate" : "/login";
                    string json = mode == "password"
                        ? """{ "username": "loginowner", "password": "test-password", "version": "99.0.0" }"""
                        : new JObject { ["accessToken"] = token, ["version"] = "99.0.0" }.ToString();
                    using var request = new HttpRequestMessage(HttpMethod.Post, path);
                    request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                    request.Headers.Add("BTAPI_KEY", ServerProperties.Properties.BTAPI_KEY);
                    using HttpResponseMessage response = await host.Client.SendAsync(request);
                    JObject body = JObject.Parse(await response.Content.ReadAsStringAsync());
                    ClassicAssert.AreEqual(HttpStatusCode.OK, response.StatusCode, body.ToString());
                    ClassicAssert.AreEqual(true, (bool)body["success"], body.ToString());
                    ClassicAssert.AreEqual(expected, (bool)body["bypassStaffLogin"]);

                    if (expected)
                    {
                        (status, _) = await SendAsync(host, HttpMethod.Delete, uri + "/accounts/loginowner", admin, ifMatch: "\"3\"");
                        ClassicAssert.AreEqual(HttpStatusCode.OK, status);
                    }
                }
            }
            finally
            {
                BTCache.Remove("account_home_loginowner");
                ApiHost.algorithm = previousAlgorithm;
                ServerProperties.Properties.BTAPI_KEY = previousApiKey;
                ServerProperties.Properties.LAUNCHER_ERROR = previousLauncherError;
            }
        }

        private static async Task<ApiEndpointTestHost> CreateHostAsync()
        {
            ApiEndpointTestHost host = await ApiEndpointTestHost.StartAsync();
            FeatureFlagService.Init(new InMemoryFeatureFlagPersistence(host.Database));
            return host;
        }

        private static void SeedPlayer(ApiEndpointTestHost host, string accountName, string characterId, uint privLevel = 1)
        {
            host.Database.AddObject(new DbAccount { Name = accountName, Password = "test", PrivLevel = privLevel });
            host.Database.AddObject(new DbCoreCharacter
            {
                ObjectId = characterId,
                AccountName = accountName,
                Name = characterId,
                Level = 10,
                Realm = (int)eRealm.Albion,
                Class = 1
            });
        }

        private static JObject FindFlag(JArray flags, string key)
        {
            foreach (JToken flag in flags)
            {
                if ((string)flag["key"] == key)
                    return (JObject)flag;
            }

            throw new AssertionException($"Flag '{key}' not found in response");
        }

        private static async Task<(HttpStatusCode Status, JObject Body)> SendAsync(
            ApiEndpointTestHost host,
            HttpMethod method,
            string uri,
            string token,
            string json = null,
            string ifMatch = null)
        {
            using var request = new HttpRequestMessage(method, uri);
            if (json != null)
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            request.Headers.Add("BT", token);
            if (ifMatch != null)
                request.Headers.Add("If-Match", ifMatch);

            HttpResponseMessage response = await host.Client.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();
            JObject parsed = string.IsNullOrWhiteSpace(responseBody) ? new JObject() : JObject.Parse(responseBody);
            return (response.StatusCode, parsed);
        }
    }
}
