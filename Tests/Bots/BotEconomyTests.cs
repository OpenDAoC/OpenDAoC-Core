using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS;
using DOL.GS.Bots;
using Newtonsoft.Json.Linq;

namespace Blackthorn.Bots.Tests;

public class BotEconomyTests
{
    [Fact]
    public void FirstVisitsAreStaggeredAcrossTheFirstMinute()
    {
        var delays = new System.Collections.Generic.HashSet<long>();
        for (int i = 0; i < 100; i++)
        {
            string id = "economy-start-" + i;
            long delay = BotEconomyPolicy.FirstVisitDelay(id);
            Assert.InRange(delay, 10_000, 60_000);
            Assert.Equal(delay, BotEconomyPolicy.FirstVisitDelay(id));
            delays.Add(delay);
        }
        Assert.True(delays.Count > 90);
    }

    [Theory]
    [InlineData(0, 5, 0)]
    [InlineData(100, 5, 0)]
    [InlineData(150, 5, 50)]
    [InlineData(1000, 5, 500)]
    [InlineData(1500, 50, 500)]
    public void PurchasesKeepAReserveAndCannotSpendAnEntirePurse(long money, int level, long expected)
        => Assert.Equal(expected, BotEconomyPolicy.Budget(money, level));

    [Fact]
    public void StableIdentitiesDistributeProfessionsAndCrafterRoles()
    {
        int crafters = 0;
        var professions = new System.Collections.Generic.HashSet<eCraftingSkill>();
        for (int i = 0; i < 100; i++)
        {
            string id = "persisted-character-" + i;
            if (BotEconomyPolicy.RoleFor(id) == BotEconomyRole.Crafter) crafters++;
            professions.Add(BotEconomyPolicy.ProfessionFor(id));
            Assert.Equal(BotEconomyPolicy.Identity(id), BotEconomyPolicy.Identity(new string(id.ToCharArray())));
        }
        Assert.InRange(crafters, 10, 30);
        Assert.Equal(6, professions.Count);
    }

    [Theory]
    [InlineData("sword", "sword", true)]
    [InlineData("SWORD#crafted-unique", "sword", true)]
    [InlineData("swordfish", "sword", false)]
    [InlineData(null, "sword", false)]
    [InlineData("sword", null, false)]
    [InlineData("", "", true)]
    [InlineData("#unique", "", true)]
    [InlineData("anything", "", false)]
    [InlineData("sword#", "sword", true)]
    [InlineData("swordfish#unique", "sword", false)]
    [InlineData("sword#unique", "sword#unique", true)]
    [InlineData("ÆGIS#unique", "ægis", true)]
    [InlineData("Σ#unique", "ς", true)]
    [InlineData("𐐀#unique", "𐐨", true)]
    public void CraftedUniqueItemsMatchOnlyTheirExactRecipe(string actual, string recipe, bool expected)
        => Assert.Equal(expected, BotEconomyPolicy.MatchesId(actual, recipe));

    [Fact]
    public void FeesAreIncludedWithoutIntegerOverflow()
    {
        Assert.Equal(110, BotEconomyPolicy.PriceWithFee(100, 10));
        Assert.True(BotEconomyPolicy.PriceWithFee(int.MaxValue, 100) > int.MaxValue);
        Assert.Equal(long.MaxValue, BotEconomyPolicy.PriceWithFee(0, 0));
    }

    [Fact]
    public void MaintenanceCanInterruptAQuestAndResumeItsJournal()
    {
        ActivityPlanner planner = new();
        PartySnapshot state = new() { Size = 1, Level = 5, LevelAtLastTown = 5,
            LowestHealthPercent = 100, LowestManaPercent = 100, HasQuest = true };
        Assert.Equal(BotActivity.Questing, planner.Update(state));
        state.EconomyVisitWanted = true;
        Assert.Equal(BotActivity.TravellingToTown, planner.Update(state));
        state.ArrivedInTown = true;
        Assert.Equal(BotActivity.InTown, planner.Update(state));
        state.EconomyVisitWanted = false; state.TownErrandsDone = true;
        Assert.Equal(BotActivity.Questing, planner.Update(state));
    }

    [Theory]
    [InlineData("craft-queue")]
    [InlineData("market/buy")]
    [InlineData("enhance/request/accept")]
    public async Task EconomyMutationsUseAuthenticatedHttpWithoutAutomaticRetries(string path)
    {
        int calls = 0;
        using HttpClient http = new(new Handler(async request =>
        {
            calls++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("bot-token", Assert.Single(request.Headers.GetValues("BT")));
            Assert.Equal("value", JObject.Parse(await request.Content!.ReadAsStringAsync()).Value<string>("key"));
            return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        }));
        using BotQuestClient client = new(http, new Uri("http://127.0.0.1:15044/"));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.SendJsonAsync(path, "bot-token", new { key = "value" }, CancellationToken.None));
        Assert.Equal(1, calls);
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
