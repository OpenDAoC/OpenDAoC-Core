using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class BotQuestTests
{
    [Theory]
    [InlineData(null, "http://127.0.0.1:15044/", "http://127.0.0.1:15044/")]
    [InlineData("http://127.0.0.1:15111/", "http://127.0.0.1:15044/", "http://127.0.0.1:15111/")]
    [InlineData(null, null, "http://127.0.0.1:5000/")]
    [InlineData(null, "http://example.com/", "http://127.0.0.1:5000/")]
    public void QuestApiAddressFollowsLocalHostUnlessOverridden(string configured, string endpoint, string expected)
        => Assert.Equal(new Uri(expected), BotQuestClient.ResolveAddress(configured, endpoint));

    [Fact]
    public void QuestApiAddressCanBeExplicitlyDisabled()
        => Assert.Null(BotQuestClient.ResolveAddress("off", "http://127.0.0.1:15044/"));

    [Fact]
    public void ASelectedBestXpQuestTakesPriorityOverAnOptionalTrial()
    {
        ActivityPlanner planner = new();
        PartySnapshot state = Healthy();
        state.TrialWanted = true;
        Assert.Equal(BotActivity.Questing, planner.Update(state));
        planner.Set(BotActivity.Hunting, "already hunting");
        Assert.Equal(BotActivity.Questing, planner.Update(state));
    }

    private static PartySnapshot Healthy() => new()
    {
        Level = 10, LevelAtLastTown = 10, Size = 1,
        LowestHealthPercent = 100, LowestManaPercent = 100, HasQuest = true
    };

    [Fact]
    public void QuestingRestsVisitsTownAndReturnsToQuest()
    {
        ActivityPlanner planner = new();
        PartySnapshot state = Healthy();
        Assert.Equal(BotActivity.Questing, planner.Update(state));
        state.LowestHealthPercent = 20;
        Assert.Equal(BotActivity.Resting, planner.Update(state));
        state.LowestHealthPercent = 100;
        Assert.Equal(BotActivity.Questing, planner.Update(state));
        state.Level = 15;
        Assert.Equal(BotActivity.Questing, planner.Update(state));
        state.EconomyVisitWanted = true;
        Assert.Equal(BotActivity.TravellingToTown, planner.Update(state));
        state.ArrivedInTown = true;
        Assert.Equal(BotActivity.InTown, planner.Update(state));
        state.LevelAtLastTown = 15;
        state.TownErrandsDone = true;
        Assert.Equal(BotActivity.Questing, planner.Update(state));
        state.HasQuest = false;
        Assert.Equal(BotActivity.Idle, planner.Update(state));
    }

    [Fact]
    public void CombatAndDeathInterruptQuestPlans()
    {
        ActivityPlanner planner = new();
        PartySnapshot state = Healthy();
        planner.Update(state);
        state.HasQuest = false;
        state.InCombat = true;
        Assert.Equal(BotActivity.Questing, planner.Update(state));
        state.AllDead = true;
        Assert.Equal(BotActivity.Dead, planner.Update(state));
        state.AllDead = false;
        state.InCombat = false;
        Assert.Equal(BotActivity.Idle, planner.Update(state));
    }

    [Theory]
    [InlineData("quests/catalog")]
    [InlineData("quests/get")]
    public async Task QuestHttpUsesPerPlayerAuthenticationAndReadsLauncherMarkers(string route)
    {
        using HttpClient http = new(new Handler(request =>
        {
            Assert.Equal("http://127.0.0.1:5000/" + route, request.RequestUri!.AbsoluteUri);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("bot-session", Assert.Single(request.Headers.GetValues("BT")));
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"success":true,"quests":[{"ID":123,"Name":"Help the village","ActiveStepIds":[91],
                     "Markers":[{"type":"QuestStepGoal","questStepId":91,"zoneId":1,"x":10,"y":20,"objectId":"rat"},
                     {"type":"QuestAccept","zoneId":1,"x":5,"y":6,"objectId":"giver"}]}]}
                    """)
            };
        }));
        using BotQuestClient client = new(http, new Uri("http://127.0.0.1:5000/"));
        var response = await client.SendAsync(route, "bot-session", null, CancellationToken.None);
        Assert.True(response.Success);
        var quest = Assert.Single(response.Quests);
        Assert.Equal(123, quest.ID);
        Assert.Equal(91, Assert.Single(quest.ActiveStepIds));
        Assert.Equal(route == "quests/catalog" ? 1 : 2, quest.Markers.Count);
        Assert.Contains(quest.Markers, marker => marker.objectId == (route == "quests/catalog" ? "giver" : "rat"));
    }

    [Theory]
    [InlineData("quests/catalog")]
    [InlineData("quests/get")]
    public async Task QuestPollsAskForVersionedRepliesAndReadUnchanged(string route)
    {
        bool journal = route == "quests/get";
        using HttpClient http = new(new Handler(request =>
        {
            Assert.Equal(journal, request.Headers.Contains("BT-Quest-Version"));
            Assert.Equal(!journal, request.Headers.Contains("BT-Catalog-Version"));
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(journal
                    ? """{"success":true,"unchanged":true,"questStateVersion":7}"""
                    : """{"success":true,"unchanged":true,"catalogVersion":"7.0.3.1.20.20.0.0"}""")
            };
        }));
        using BotQuestClient client = new(http, new Uri("http://127.0.0.1:5000/"));
        var response = await client.SendAsync(route, "bot-session", null, CancellationToken.None);
        Assert.True(response.Success);
        Assert.True(response.Unchanged);
        Assert.Equal(journal ? 7 : null, response.QuestStateVersion);
        Assert.Equal(journal ? null : "7.0.3.1.20.20.0.0", response.CatalogVersion);
        Assert.Empty(response.Quests);
    }

    [Fact]
    public async Task ApiFailureAndCancellationDoNotBecomeSuccessfulEmptyCatalogs()
    {
        using HttpClient http = new(new Handler(_ => new(HttpStatusCode.TooManyRequests)));
        using BotQuestClient client = new(http, new Uri("http://127.0.0.1:5000/"));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync("quests/catalog", "token", null, CancellationToken.None));
        using CancellationTokenSource stop = new();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SendAsync("quests/get", "token", null, stop.Token));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(send(request));
    }
}
