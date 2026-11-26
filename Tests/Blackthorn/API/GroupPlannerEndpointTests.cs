using System;
using System.Net;
using System.Net.Http;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DOL.GS.Blackthorn.API;

[NonParallelizable]
public sealed class GroupPlannerEndpointTests
{
    private static string AddPlayer(ApiEndpointTestHost host, string name, int realm = 1, int level = 30)
    {
        host.Database.AddObject(new DbAccount { Name = name, Password = "test", PrivLevel = 1 });
        host.Database.AddObject(new DbCoreCharacter { ObjectId = name + "-char", AccountName = name, Name = name, Level = level, Realm = realm, Class = 1 });
        return host.SignInAccount(name);
    }

    private static async Task<JObject> Send(ApiEndpointTestHost host, string token, object body, string path = "/lfg/planner")
    {
        using var request = host.CreateJsonRequest(HttpMethod.Post, path, token, JsonConvert.SerializeObject(body));
        using var response = await host.Client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        ClassicAssert.AreEqual(HttpStatusCode.OK, response.StatusCode, text);
        return JObject.Parse(text);
    }

    private static object Plan(string character = "leader-char", int capacity = 1, DateTimeOffset? start = null, int role = 1) => new
    {
        action = "create", characterId = character, objective = "Friday dungeon group", activityType = 2,
        minLevel = 20, maxLevel = 40, startTime = start ?? DateTimeOffset.UtcNow.AddDays(3),
        roles = new[] { new { role, countNeeded = capacity } }
    };

    private static async Task<JObject> GetPlan(ApiEndpointTestHost host, string token)
    {
        var board = await Send(host, token, new { action = "list" });
        ClassicAssert.IsTrue((bool)board["success"], board.ToString());
        return (JObject)board["postings"][0];
    }

    [Test]
    public async Task DiscordGuestBrowse_ShowsGroupsWithoutAccounts_AndHidesPrivateData()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader");
        string applicant = AddPlayer(host, "applicant");
        string midLeader = AddPlayer(host, "midleader", realm: 2);
        var created = await Send(host, leader, Plan(capacity: 2, role: 0));
        await Send(host, midLeader, Plan(character: "midleader-char", role: 0));
        var posting = await GetPlan(host, leader);
        await Send(host, applicant, new { action = "apply", postingId = (string)posting["id"],
            roleId = (string)posting["roles"][0]["id"], characterId = "applicant-char" });
        posting = await GetPlan(host, leader);
        await Send(host, leader, new { action = "accept", postingId = (string)posting["id"],
            requestId = (string)posting["requests"][0]["id"] });
        await Available(host, applicant, DateTimeOffset.UtcNow.AddDays(1), "applicant-char");

        var board = GroupPlannerService.BrowseForDiscord();
        Assert.That(board.success, Is.True);
        Assert.That(board.postings.Count, Is.EqualTo(2), "Guests can browse without owned characters in either realm");
        Assert.That(board.characters, Is.Empty);
        Assert.That(board.availability, Is.Empty);
        Assert.That(board.invitations, Is.Empty);
        foreach (var plan in board.postings)
        {
            Assert.That(plan.isOwner, Is.False);
            Assert.That(plan.requests, Is.Empty, "Guest views must not reveal applications or roster details");
        }
        var albion = board.postings.Find(plan => plan.realm == 1);
        Assert.That(albion.roles[0].accepted, Is.EqualTo(1), "Public capacity remains accurate");
        Assert.That(GroupPlannerService.ExecuteForDiscord(123, null,
            new PlannerCommand { action = "apply", postingId = albion.id }).success, Is.False);

        await Send(host, leader, new { action = "cancel", postingId = (string)created["postingId"] });
        Assert.That(GroupPlannerService.BrowseForDiscord().postings.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task DiscordParticipants_ApplyReserveAndWithdrawWithoutGameAccounts()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader");
        await Send(host, leader, Plan(capacity: 1, role: 0));
        var posting = await GetPlan(host, leader);
        string id = (string)posting["id"], roleId = (string)posting["roles"][0]["id"];
        var apply = new PlannerCommand { action = "apply", postingId = id, roleId = roleId, characterId = "leader-char" };
        Assert.That(GroupPlannerService.ExecuteForDiscord(123, null, apply, "Discord Alice").success, Is.True);
        Assert.That(GroupPlannerService.ExecuteForDiscord(123, null, apply, "Discord Alice").success, Is.False);
        var mine = GroupPlannerService.BrowseForDiscord(123).postings[0].requests[0];
        Assert.That(mine.isMine, Is.True);
        Assert.That(mine.discordOnly, Is.True);
        Assert.That(mine.accepted, Is.False);
        Assert.That(mine.characterName, Is.EqualTo("Discord Alice"));
        Assert.That(GroupPlannerService.BrowseForDiscord(456).postings[0].requests, Is.Empty);
        var stored = host.Database.FindObjectByKey<DbLfgJoinRequest>(mine.id);
        Assert.That(stored.DiscordUserId, Is.EqualTo("123"));
        Assert.That(stored.AccountName, Is.Empty);
        Assert.That(stored.CharacterId, Is.Empty, "A submitted character ID must never impersonate a game character");
        var withdraw = new PlannerCommand { action = "withdraw", postingId = id, requestId = mine.id };
        Assert.That(GroupPlannerService.ExecuteForDiscord(456, null, withdraw).success, Is.False);
        Assert.That(GroupPlannerService.ExecuteForDiscord(123, null,
            new PlannerCommand { action = "accept", postingId = id, requestId = mine.id }).success, Is.False);
        var approved = await Send(host, leader, new { action = "accept", postingId = id, requestId = mine.id });
        Assert.That((bool)approved["success"], Is.True, approved.ToString());
        Assert.That(GroupPlannerService.BrowseForDiscord(123).postings[0].roles[0].accepted, Is.EqualTo(1));
        Assert.That(GroupPlannerService.ExecuteForDiscord(456, null, apply, "Bob").success, Is.False, "Discord participants share capacity");
        Assert.That(GroupPlannerService.ExecuteForDiscord(123, null, withdraw).success, Is.True);
        Assert.That(GroupPlannerService.BrowseForDiscord(123).postings[0].roles[0].accepted, Is.Zero);
        Assert.That(GroupPlannerService.ExecuteForDiscord(456, null, apply, "Bob").success, Is.True);
        Assert.That(GroupPlannerService.ExecuteForDiscord(0, null, apply).success, Is.False);
    }

    [Test]
    public async Task OpenPlaces_ShowCurrentClassAndLevel_AndAllowDifferentClassesToShareCapacity()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), paladin = AddPlayer(host, "paladin"), cleric = AddPlayer(host, "cleric", level: 35);
        var healer = host.Database.FindObjectByKey<DbCoreCharacter>("cleric-char");
        healer.Class = 6;
        host.Database.SaveObject(healer);
        await Send(host, leader, Plan(capacity: 2, role: 0));
        var posting = await GetPlan(host, leader);
        ClassicAssert.AreEqual("Any", (string)posting["roles"][0]["name"]);
        foreach (var applicant in new[] { (paladin, "paladin-char"), (cleric, "cleric-char") })
        {
            var result = await Send(host, applicant.Item1, new { action = "apply", postingId = (string)posting["id"], roleId = (string)posting["roles"][0]["id"], characterId = applicant.Item2 });
            ClassicAssert.IsTrue((bool)result["success"], result.ToString());
        }
        posting = await GetPlan(host, leader);
        var application = posting["requests"].Single(r => (string)r["characterName"] == "cleric");
        ClassicAssert.AreEqual("Cleric", (string)application["className"]);
        ClassicAssert.AreEqual(6, (int)application["classId"]);
        ClassicAssert.AreEqual(35, (int)application["level"]);
        ClassicAssert.AreEqual("Paladin", (string)posting["requests"].Single(r => (string)r["characterName"] == "paladin")["className"]);
        foreach (var request in posting["requests"])
            ClassicAssert.IsTrue((bool)(await Send(host, leader, new { action = "accept", postingId = (string)posting["id"], requestId = (string)request["id"] }))["success"]);
        ClassicAssert.AreEqual(2, (int)(await GetPlan(host, leader))["roles"][0]["accepted"]);
        var board = await Send(host, cleric, new { action = "list" });
        ClassicAssert.AreEqual("Cleric", (string)board["characters"][0]["className"]);
        await Available(host, cleric, DateTimeOffset.UtcNow.AddDays(1), "cleric-char");
        board = await Send(host, leader, new { action = "list" });
        ClassicAssert.AreEqual("Cleric", (string)board["availability"][0]["characters"][0]["className"]);
    }

    [Test]
    public async Task OptionalDetailsAndEndTime_AreStoredAndReturnedOnPlannerListings()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader");
        var start = DateTimeOffset.UtcNow.AddDays(2);
        var end = start.AddHours(3);
        var created = await Send(host, leader, new
        {
            action = "create", characterId = "leader-char", objective = "Friday dungeon group", activityType = 2,
            minLevel = 20, maxLevel = 40, startTime = start, endTime = end,
            notes = "Bring speed and resistance potions.", discordName = "@leader_name",
            roles = new[] { new { role = 0, countNeeded = 2 } }
        });
        ClassicAssert.IsTrue((bool)created["success"], created.ToString());

        var stored = host.Database.FindObjectByKey<DbLfgPosting>((string)created["postingId"]);
        ClassicAssert.AreEqual("Bring speed and resistance potions.", stored.Notes);
        ClassicAssert.AreEqual("leader_name", stored.DiscordName);
        Assert.That(stored.EndTime, Is.EqualTo(end.UtcDateTime).Within(TimeSpan.FromSeconds(1)));

        var posting = await GetPlan(host, leader);
        ClassicAssert.AreEqual("Bring speed and resistance potions.", (string)posting["notes"]);
        ClassicAssert.AreEqual("leader_name", (string)posting["discordName"]);
        var returnedEnd = DateTimeOffset.Parse((string)posting["endTime"]);
        Assert.That(returnedEnd.UtcDateTime, Is.EqualTo(end.UtcDateTime).Within(TimeSpan.FromSeconds(1)));
    }

    [Test]
    public async Task OfflineWorkflow_SharesLegacyLfgTables_AndProtectsOwnershipAndCapacity()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), applicant = AddPlayer(host, "applicant"), other = AddPlayer(host, "other");
        var created = await Send(host, leader, Plan());
        ClassicAssert.IsTrue((bool)created["success"], created.ToString());
        string id = (string)created["postingId"];
        var posting = await GetPlan(host, applicant);
        string roleId = (string)posting["roles"][0]["id"];
        var applied = await Send(host, applicant, new { PostingId = id, RoleId = roleId, CharacterId = "applicant-char" }, "/lfg/request-to-join-role");
        ClassicAssert.IsTrue((bool)applied["success"], applied.ToString());
        var duplicate = await Send(host, applicant, new { action = "apply", postingId = id, roleId, characterId = "applicant-char" });
        ClassicAssert.IsFalse((bool)duplicate["success"]);
        var otherView = await GetPlan(host, other);
        ClassicAssert.AreEqual(0, otherView["requests"].Count(), "Pending applicants must be private");
        posting = await GetPlan(host, leader);
        string requestId = (string)posting["requests"][0]["id"];
        var forged = await Send(host, other, new { action = "accept", postingId = id, requestId });
        ClassicAssert.IsFalse((bool)forged["success"]);
        var accepted = await Send(host, leader, new { PostingId = id, requestId, Action = "accept" }, "/lfg/manage-request");
        ClassicAssert.IsTrue((bool)accepted["success"], accepted.ToString());
        var row = host.Database.SelectAllObjects<DbLfgJoinRequest>()[0];
        ClassicAssert.IsTrue(row.IsAccepted);
        posting = await GetPlan(host, applicant);
        ClassicAssert.AreEqual(true, (bool)posting["requests"][0]["accepted"]);
        ClassicAssert.AreEqual(1, (int)posting["roles"][0]["accepted"]);
        var full = await Send(host, other, new { action = "apply", postingId = id, roleId, characterId = "other-char" });
        ClassicAssert.IsFalse((bool)full["success"]);
        var invite = await Send(host, leader, new { action = "invite", postingId = id, requestId });
        ClassicAssert.IsFalse((bool)invite["success"], "Offline reservations must not fabricate a live group");
        var withdrawn = await Send(host, applicant, new { PostingId = id, requestId }, "/lfg/withdraw-request");
        ClassicAssert.IsTrue((bool)withdrawn["success"]);
        ClassicAssert.IsFalse(row.IsAccepted);
        ClassicAssert.IsTrue(row.IsRejected);
        var reopened = await Send(host, other, new { action = "apply", postingId = id, roleId, characterId = "other-char" });
        ClassicAssert.IsTrue((bool)reopened["success"], reopened.ToString());
    }

    [Test]
    public async Task AcceptedPlayersCanBeKicked_AndApplicantsCanLeaveBeforeOrAfterAcceptance()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), applicant = AddPlayer(host, "applicant"), other = AddPlayer(host, "other");
        var created = await Send(host, leader, Plan(capacity: 2, role: 0));
        string id = (string)created["postingId"];
        var posting = await GetPlan(host, leader);
        string roleId = (string)posting["roles"][0]["id"];

        await Send(host, applicant, new { action = "apply", postingId = id, roleId, characterId = "applicant-char" });
        posting = await GetPlan(host, leader);
        string applicantRequestId = (string)posting["requests"].Single(request => (string)request["characterName"] == "applicant")["id"];
        ClassicAssert.IsTrue((bool)(await Send(host, leader, new { action = "accept", postingId = id, requestId = applicantRequestId }))["success"]);

        var kicked = await Send(host, leader, new { action = "reject", postingId = id, requestId = applicantRequestId });
        ClassicAssert.IsTrue((bool)kicked["success"], kicked.ToString());
        var applicantRow = host.Database.SelectAllObjects<DbLfgJoinRequest>().Single(row => row.ObjectId == applicantRequestId);
        ClassicAssert.IsFalse(applicantRow.IsAccepted);
        ClassicAssert.IsTrue(applicantRow.IsRejected);
        ClassicAssert.AreEqual(0, (int)(await GetPlan(host, leader))["roles"][0]["accepted"]);

        await Send(host, other, new { action = "apply", postingId = id, roleId, characterId = "other-char" });
        posting = await GetPlan(host, leader);
        string pendingRequestId = (string)posting["requests"].Single(request => (string)request["characterName"] == "other")["id"];
        var leftPending = await Send(host, other, new { action = "withdraw", postingId = id, requestId = pendingRequestId });
        ClassicAssert.IsTrue((bool)leftPending["success"], leftPending.ToString());
        var otherRow = host.Database.SelectAllObjects<DbLfgJoinRequest>().Single(row => row.ObjectId == pendingRequestId);
        ClassicAssert.IsTrue(otherRow.IsRejected);

        await Send(host, other, new { action = "apply", postingId = id, roleId, characterId = "other-char" });
        posting = await GetPlan(host, leader);
        string acceptedRequestId = (string)posting["requests"].Single(request => (string)request["characterName"] == "other")["id"];
        ClassicAssert.IsTrue((bool)(await Send(host, leader, new { action = "accept", postingId = id, requestId = acceptedRequestId }))["success"]);
        var leftAccepted = await Send(host, other, new { action = "withdraw", postingId = id, requestId = acceptedRequestId });
        ClassicAssert.IsTrue((bool)leftAccepted["success"], leftAccepted.ToString());
        ClassicAssert.AreEqual(0, (int)(await GetPlan(host, leader))["roles"][0]["accepted"]);
    }

    [Test]
    public async Task LeaderCanUpdatePlanDetailsAndKeepAcceptedReservations()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), applicant = AddPlayer(host, "applicant");
        var start = DateTimeOffset.UtcNow.AddDays(3);
        var created = await Send(host, leader, new
        {
            action = "create", characterId = "leader-char", objective = "Old objective", activityType = 2,
            minLevel = 20, maxLevel = 40, startTime = start, endTime = start.AddHours(2),
            notes = "Old notes", discordName = "old_name", roles = new[] { new { role = 0, countNeeded = 2 } }
        });
        string id = (string)created["postingId"];
        var posting = await GetPlan(host, leader);
        string roleId = (string)posting["roles"][0]["id"];
        await Send(host, applicant, new { action = "apply", postingId = id, roleId, characterId = "applicant-char" });
        posting = await GetPlan(host, leader);
        string requestId = (string)posting["requests"][0]["id"];
        ClassicAssert.IsTrue((bool)(await Send(host, leader, new { action = "accept", postingId = id, requestId }))["success"]);

        var updatedStart = start.AddHours(3);
        var updatedEnd = updatedStart.AddHours(5);
        var updated = await Send(host, leader, new
        {
            action = "update", postingId = id, objective = "New objective", activityType = 3,
            minLevel = 25, maxLevel = 45, startTime = updatedStart, endTime = updatedEnd,
            notes = "New notes", discordName = "new_name", visibility = 0,
            roles = new[] { new { id = roleId, role = 1, countNeeded = 2 } }
        });
        ClassicAssert.IsTrue((bool)updated["success"], updated.ToString());

        var stored = host.Database.FindObjectByKey<DbLfgPosting>(id);
        ClassicAssert.AreEqual("New objective", stored.Objective);
        ClassicAssert.AreEqual(3, stored.ActivityType);
        ClassicAssert.AreEqual(25, stored.MinLevel);
        ClassicAssert.AreEqual(45, stored.MaxLevel);
        ClassicAssert.AreEqual("New notes", stored.Notes);
        ClassicAssert.AreEqual("new_name", stored.DiscordName);
        Assert.That(stored.StartTime, Is.EqualTo(updatedStart.UtcDateTime).Within(TimeSpan.FromSeconds(1)));
        Assert.That(stored.EndTime, Is.EqualTo(updatedEnd.UtcDateTime).Within(TimeSpan.FromSeconds(1)));

        var acceptedRow = host.Database.FindObjectByKey<DbLfgJoinRequest>(requestId);
        ClassicAssert.IsTrue(acceptedRow.IsAccepted);
        var updatedRole = host.Database.FindObjectByKey<DbLfgPostingRole>(roleId);
        ClassicAssert.AreEqual("Heals", updatedRole.Role);
        ClassicAssert.AreEqual(2, updatedRole.CountNeeded);
        var returned = await GetPlan(host, leader);
        ClassicAssert.AreEqual("New objective", (string)returned["objective"]);
        ClassicAssert.AreEqual("DragonRaid", (string)returned["activity"]);
        ClassicAssert.AreEqual("New notes", (string)returned["notes"]);
        ClassicAssert.AreEqual("new_name", (string)returned["discordName"]);
        ClassicAssert.AreEqual(true, (bool)returned["requests"][0]["accepted"]);
    }

    [Test]
    public async Task ConcurrentAccepts_CannotOverbookTheLastRole()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), first = AddPlayer(host, "first"), second = AddPlayer(host, "second");
        await Send(host, leader, Plan());
        var posting = await GetPlan(host, leader);
        string id = (string)posting["id"], roleId = (string)posting["roles"][0]["id"];
        await Send(host, first, new { action = "apply", postingId = id, roleId, characterId = "first-char" });
        await Send(host, second, new { action = "apply", postingId = id, roleId, characterId = "second-char" });
        posting = await GetPlan(host, leader);
        string firstId = (string)posting["requests"][0]["id"], secondId = (string)posting["requests"][1]["id"];
        var results = await Task.WhenAll(
            Task.Run(() => GroupPlannerService.Execute("leader", new PlannerCommand { action = "accept", postingId = id, requestId = firstId })),
            Task.Run(() => GroupPlannerService.Execute("leader", new PlannerCommand { action = "accept", postingId = id, requestId = secondId })));
        ClassicAssert.AreEqual(1, (results[0].success ? 1 : 0) + (results[1].success ? 1 : 0));
    }

    [Test]
    public async Task ScheduledPlan_SurvivesUntilAfterStart_AndCancellationClosesAllEntryPoints()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), other = AddPlayer(host, "other");
        await Send(host, leader, Plan());
        var row = host.Database.SelectAllObjects<DbLfgPosting>()[0];
        ClassicAssert.Greater(row.ExpiresAt, row.StartTime);
        var posting = await GetPlan(host, leader);
        string id = (string)posting["id"], roleId = (string)posting["roles"][0]["id"];
        var denied = await Send(host, other, new { action = "cancel", postingId = id });
        ClassicAssert.IsFalse((bool)denied["success"]);
        var closed = await Send(host, leader, new { action = "cancel", postingId = id });
        ClassicAssert.IsTrue((bool)closed["success"]);
        var board = await Send(host, other, new { action = "list" });
        ClassicAssert.AreEqual(0, board["postings"].Count());
        var applied = await Send(host, other, new { PostingId = id, RoleId = roleId, CharacterId = "other-char" }, "/lfg/request-to-join-role");
        ClassicAssert.IsFalse((bool)applied["success"]);
    }

    [Test]
    public async Task InvalidIdentityRealmLevelAndSchedule_DoNotCreateApplications()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), enemy = AddPlayer(host, "enemy", 2), low = AddPlayer(host, "low", 1, 5);
        var forged = await Send(host, enemy, Plan());
        ClassicAssert.IsFalse((bool)forged["success"]);
        var oversized = await Send(host, leader, Plan(capacity: 8));
        ClassicAssert.IsFalse((bool)oversized["success"]);
        var past = await Send(host, leader, Plan(start: DateTimeOffset.UtcNow.AddDays(-1)));
        ClassicAssert.IsFalse((bool)past["success"]);
        var future = await Send(host, leader, Plan(start: DateTimeOffset.UtcNow.AddDays(22)));
        ClassicAssert.IsFalse((bool)future["success"]);
        ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbLfgPosting>());
        await Send(host, leader, Plan());
        var posting = await GetPlan(host, leader);
        string id = (string)posting["id"], roleId = (string)posting["roles"][0]["id"];
        foreach (var entry in new[] { (enemy, "enemy-char"), (low, "low-char"), (low, "leader-char") })
        {
            var result = await Send(host, entry.Item1, new { action = "apply", postingId = id, roleId, characterId = entry.Item2 });
            ClassicAssert.IsFalse((bool)result["success"], result.ToString());
        }
        ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbLfgJoinRequest>());
    }

    [Test]
    public async Task DiscordActions_RequireCurrentAccountLink_AndShareWebsiteReservations()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        var leader = AddPlayer(host, "leader");
        AddPlayer(host, "applicant");
        var settings = new DBAccountSettings { AccountName = "applicant", DiscordID = "123456789" };
        host.Database.AddObject(settings);
        await Send(host, leader, Plan());
        var posting = await GetPlan(host, leader);
        var apply = new PlannerCommand { action = "apply", postingId = (string)posting["id"], roleId = (string)posting["roles"][0]["id"], characterId = "applicant-char" };
        ClassicAssert.IsFalse(GroupPlannerService.ExecuteForDiscord(999, "applicant", apply).success);
        ClassicAssert.IsTrue(GroupPlannerService.ExecuteForDiscord(123456789, "applicant", apply).success);
        posting = await GetPlan(host, leader);
        ClassicAssert.AreEqual("applicant", (string)posting["requests"][0]["characterName"]);
        settings.DiscordID = "";
        host.Database.SaveObject(settings);
        ClassicAssert.IsFalse(GroupPlannerService.ExecuteForDiscord(123456789, "applicant", new PlannerCommand()).success);
    }

    [Test]
    public async Task MalformedJson_IsRejectedWithoutMutation()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        var token = AddPlayer(host, "leader");
        using var request = host.CreateJsonRequest(HttpMethod.Post, "/lfg/planner", token, "{invalid");
        using var response = await host.Client.SendAsync(request);
        ClassicAssert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbLfgPosting>());
    }

    private static async Task<string> Available(ApiEndpointTestHost host, string token, DateTimeOffset start, string characterId = "", int realm = 1, int activityType = 2)
    {
        var before = (await Send(host, token, new { action = "list" }))["availability"].Select(a => (string)a["id"]).ToHashSet();
        var result = await Send(host, token, new { action = "set-availability", characterId, realm, activityType, startTime = start, endTime = start.AddHours(3) });
        ClassicAssert.IsTrue((bool)result["success"], result.ToString());
        var board = await Send(host, token, new { action = "list" });
        return (string)board["availability"].Single(a => !before.Contains((string)a["id"]))["id"];
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Availability_OfflineInvitationRequiresRecipientConsent_AndReservesSharedRoster(bool anyCharacter)
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), player = AddPlayer(host, "player"), stranger = AddPlayer(host, "stranger"), enemy = AddPlayer(host, "enemy", 2);
        var start = DateTimeOffset.UtcNow.AddDays(2);
        await Send(host, leader, Plan(start: start.AddHours(1)));
        string available = await Available(host, player, start, anyCharacter ? "" : "player-char");
        var posting = await GetPlan(host, leader);
        string id = (string)posting["id"], roleId = (string)posting["roles"][0]["id"];
        var offered = await Send(host, leader, new { action = "offer", availabilityId = available, postingId = id, roleId });
        ClassicAssert.IsTrue((bool)offered["success"], offered.ToString());
        ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbLfgJoinRequest>(), "An invitation cannot reserve a slot before consent.");
        var board = await Send(host, player, new { action = "list" });
        string invitation = (string)board["invitations"][0]["id"];
        ClassicAssert.AreEqual(anyCharacter, (bool)board["availability"][0]["anyCharacter"]);
        ClassicAssert.IsNull(board["availability"][0]["accountName"]);
        ClassicAssert.AreEqual(0, (await Send(host, stranger, new { action = "list" }))["invitations"].Count());
        ClassicAssert.AreEqual(0, (await Send(host, enemy, new { action = "list" }))["availability"].Count());
        foreach (var token in new[] { leader, stranger })
            ClassicAssert.IsFalse((bool)(await Send(host, token, new { action = "accept-offer", invitationId = invitation, characterId = "player-char" }))["success"]);
        ClassicAssert.IsFalse((bool)(await Send(host, player, new { action = "accept-offer", invitationId = invitation, characterId = "leader-char" }))["success"]);
        var accepted = await Send(host, player, new { action = "accept-offer", invitationId = invitation, characterId = "player-char" });
        ClassicAssert.IsTrue((bool)accepted["success"], accepted.ToString());
        posting = await GetPlan(host, leader);
        ClassicAssert.AreEqual(1, (int)posting["roles"][0]["accepted"]);
        ClassicAssert.AreEqual("player", (string)posting["requests"][0]["characterName"]);
        board = await Send(host, player, new { action = "list" });
        ClassicAssert.AreEqual(0, board["availability"].Count());
        ClassicAssert.AreEqual(0, board["invitations"].Count());
        ClassicAssert.IsFalse((bool)(await Send(host, player, new { action = "accept-offer", invitationId = invitation, characterId = "player-char" }))["success"]);
    }

    [Test]
    public async Task Availability_ConcurrentInvitationAcceptanceCannotOverbook()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), one = AddPlayer(host, "one"), two = AddPlayer(host, "two");
        var start = DateTimeOffset.UtcNow.AddDays(1);
        await Send(host, leader, Plan(start: start.AddHours(1)));
        var posting = await GetPlan(host, leader);
        foreach (var token in new[] { one, two })
        {
            string availabilityId = await Available(host, token, start);
            var offer = await Send(host, leader, new { action = "offer", availabilityId, postingId = (string)posting["id"], roleId = (string)posting["roles"][0]["id"] });
            ClassicAssert.IsTrue((bool)offer["success"], offer.ToString());
        }
        string first = (string)(await Send(host, one, new { action = "list" }))["invitations"][0]["id"];
        string second = (string)(await Send(host, two, new { action = "list" }))["invitations"][0]["id"];
        var results = await Task.WhenAll(
            Send(host, one, new { action = "accept-offer", invitationId = first, characterId = "one-char" }),
            Send(host, two, new { action = "accept-offer", invitationId = second, characterId = "two-char" }));
        ClassicAssert.AreEqual(1, results.Count(r => (bool)r["success"]));
        ClassicAssert.AreEqual(1, host.Database.GetObjectCount<DbLfgJoinRequest>());
    }

    [Test]
    public async Task Availability_ValidatesWindowsOwnershipRealmAndLimits()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        var player = AddPlayer(host, "player");
        AddPlayer(host, "other");
        var start = DateTimeOffset.UtcNow.AddDays(1);
        foreach (var invalid in new object[]
        {
            new { action = "set-availability", characterId = "other-char", startTime = start },
            new { action = "set-availability", realm = 2, startTime = start },
            new { action = "set-availability", realm = 1, startTime = start.AddDays(22) },
            new { action = "set-availability", realm = 1, startTime = DateTimeOffset.MaxValue },
            new { action = "set-availability", realm = 1, startTime = start.AddDays(-2) },
            new { action = "set-availability", realm = 1, startTime = start, endTime = start },
            new { action = "set-availability", realm = 1, startTime = start, endTime = start.AddHours(25) },
            new { action = "set-availability", realm = 1, startTime = start, activityType = 9 }
        }) ClassicAssert.IsFalse((bool)(await Send(host, player, invalid))["success"]);
        ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbLfgAvailability>());
        for (int i = 0; i < 5; i++)
            ClassicAssert.IsTrue((bool)(await Send(host, player, new { action = "set-availability", realm = 1, startTime = start.AddDays(i) }))["success"]);
        var saved = host.Database.SelectObjects<DbLfgAvailability>(DB.Column("AccountName").IsEqualTo("player"))[0];
        ClassicAssert.AreEqual(TimeSpan.FromHours(6), saved.EndTime - saved.StartTime);
        ClassicAssert.IsFalse((bool)(await Send(host, player, new { action = "set-availability", realm = 1, startTime = start }))["success"]);
    }

    [Test]
    public async Task Availability_InvitationsCheckMatchesDuplicatesCancellationAndCurrentCharacters()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), player = AddPlayer(host, "player"), other = AddPlayer(host, "other"), enemy = AddPlayer(host, "enemy", 2), low = AddPlayer(host, "low", 1, 5);
        var start = DateTimeOffset.UtcNow.AddDays(1);
        await Send(host, leader, Plan(start: start.AddHours(1)));
        var posting = await GetPlan(host, leader);
        string id = (string)posting["id"], roleId = (string)posting["roles"][0]["id"];
        foreach (var availability in new[]
        {
            await Available(host, player, start, activityType: 1),
            await Available(host, player, start.AddDays(1)),
            await Available(host, enemy, start, realm: 2),
            await Available(host, low, start)
        }) ClassicAssert.IsFalse((bool)(await Send(host, leader, new { action = "offer", availabilityId = availability, postingId = id, roleId }))["success"]);
        string listing = await Available(host, player, start, "player-char");
        var offer = new { action = "offer", availabilityId = listing, postingId = id, roleId };
        ClassicAssert.IsFalse((bool)(await Send(host, other, offer))["success"]);
        ClassicAssert.IsTrue((bool)(await Send(host, leader, offer))["success"]);
        ClassicAssert.IsFalse((bool)(await Send(host, leader, offer))["success"]);
        string invitation = (string)(await Send(host, player, new { action = "list" }))["invitations"][0]["id"];
        // Character changes between invitation and acceptance must be revalidated.
        var character = host.Database.FindObjectByKey<DbCoreCharacter>("player-char");
        character.Level = 5;
        ClassicAssert.IsFalse((bool)(await Send(host, player, new { action = "accept-offer", invitationId = invitation, characterId = "player-char" }))["success"]);
        ClassicAssert.IsFalse((bool)(await Send(host, other, new { action = "cancel-availability", availabilityId = listing }))["success"]);
        ClassicAssert.IsTrue((bool)(await Send(host, player, new { action = "cancel-availability", availabilityId = listing }))["success"]);
        ClassicAssert.AreEqual(0, (await Send(host, leader, new { action = "list" }))["invitations"].Count());
        ClassicAssert.IsFalse((bool)(await Send(host, player, new { action = "accept-offer", invitationId = invitation, characterId = "player-char" }))["success"]);
    }

    [TestCase("leader")]
    [TestCase("player")]
    public async Task Availability_EitherPartyCanCloseInvitation_ButStrangersCannot(string closingAccount)
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), player = AddPlayer(host, "player"), other = AddPlayer(host, "other");
        var start = DateTimeOffset.UtcNow.AddDays(1);
        await Send(host, leader, Plan(start: start.AddHours(1)));
        string listing = await Available(host, player, start);
        var posting = await GetPlan(host, leader);
        await Send(host, leader, new { action = "offer", availabilityId = listing, postingId = (string)posting["id"], roleId = (string)posting["roles"][0]["id"] });
        string invitation = (string)(await Send(host, player, new { action = "list" }))["invitations"][0]["id"];
        var decline = new { action = "decline-offer", invitationId = invitation };
        ClassicAssert.IsFalse((bool)(await Send(host, other, decline))["success"]);
        ClassicAssert.IsTrue((bool)(await Send(host, closingAccount == "leader" ? leader : player, decline))["success"]);
        ClassicAssert.AreEqual(0, (await Send(host, player, new { action = "list" }))["invitations"].Count());
        ClassicAssert.AreEqual(1, (await Send(host, player, new { action = "list" }))["availability"].Count());
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Availability_ExpiredListingOrCancelledGroupCannotBeAccepted(bool cancelGroup)
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        string leader = AddPlayer(host, "leader"), player = AddPlayer(host, "player");
        var start = DateTimeOffset.UtcNow.AddDays(1);
        await Send(host, leader, Plan(start: start.AddHours(1)));
        string listing = await Available(host, player, start);
        var posting = await GetPlan(host, leader);
        await Send(host, leader, new { action = "offer", availabilityId = listing, postingId = (string)posting["id"], roleId = (string)posting["roles"][0]["id"] });
        string invitation = (string)(await Send(host, player, new { action = "list" }))["invitations"][0]["id"];
        if (cancelGroup) await Send(host, leader, new { action = "cancel", postingId = (string)posting["id"] });
        else host.Database.FindObjectByKey<DbLfgAvailability>(listing).EndTime = DateTime.UtcNow.AddSeconds(-1);
        ClassicAssert.AreEqual(0, (await Send(host, player, new { action = "list" }))["invitations"].Count());
        var accept = await Send(host, player, new { action = "accept-offer", invitationId = invitation, characterId = "player-char" });
        ClassicAssert.IsFalse((bool)accept["success"]);
        ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbLfgJoinRequest>());
    }

    [Test]
    public async Task MissingOrInvalidToken_IsRejectedBeforeAnyMutation()
    {
        await using var host = await ApiEndpointTestHost.StartAsync();
        using var response = await host.Client.PostAsync("/lfg/planner", new StringContent(JsonConvert.SerializeObject(Plan()), System.Text.Encoding.UTF8, "application/json"));
        ClassicAssert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        using var request = host.CreateJsonRequest(HttpMethod.Post, "/lfg/planner", "forged", JsonConvert.SerializeObject(Plan()));
        using var invalid = await host.Client.SendAsync(request);
        ClassicAssert.AreEqual(HttpStatusCode.Unauthorized, invalid.StatusCode);
        ClassicAssert.AreEqual(0, host.Database.GetObjectCount<DbLfgPosting>());
    }
}
