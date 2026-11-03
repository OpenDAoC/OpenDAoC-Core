using System.Threading.Tasks;
using DOL.GS.Services;

namespace Blackthorn.UnitTests;

/// <summary>
/// Exercises the local heuristic gate in <see cref="BugReportQualityService"/>.
/// When no OpenAI key is configured (the default in unit tests, since
/// <c>GameServer.Instance</c> is null), <see cref="BugReportQualityService.ValidateAsync"/>
/// falls back to <c>BuildHeuristicResult</c>, which is the offline safety net that decides
/// whether a player's bug report is complete enough to submit. This logic must stay stable
/// because it is the only quality gate when the LLM is unavailable.
/// </summary>
public sealed class BugReportQualityServiceTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public async Task ValidateAsync_UsesLocalFallbackWhenLlmNotConfigured()
    {
        BugReportQualityResult result = await BugReportQualityService.ValidateAsync(new BugReportQualityRequest());

        // Empty request: title too short, description too short, and no repro/context clue.
        Assert.False(result.hasEnoughInfo);
        Assert.Contains("checked locally", result.feedback);
        Assert.Equal(3, result.missingInfo.Count);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ValidateAsync_HandlesNullRequest()
    {
        BugReportQualityResult result = await BugReportQualityService.ValidateAsync(null);

        Assert.False(result.hasEnoughInfo);
        Assert.NotEmpty(result.missingInfo);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ValidateAsync_FlagsShortTitleEvenWithGoodDescription()
    {
        BugReportQualityResult result = await BugReportQualityService.ValidateAsync(new BugReportQualityRequest
        {
            title = "Bug",
            description = "When I zone into Thidranki the client crashes every single time without warning.",
            screenshotCount = 1
        });

        Assert.False(result.hasEnoughInfo);
        Assert.Single(result.missingInfo);
        Assert.Contains(result.missingInfo, m => m.Contains("title"));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ValidateAsync_BlocksReportWithNoReproductionOrContextClue()
    {
        BugReportQualityResult result = await BugReportQualityService.ValidateAsync(new BugReportQualityRequest
        {
            title = "Something is broken",
            description = "My game feels wrong and broken in a way I cannot describe very well at all.",
            screenshotCount = 0
        });

        Assert.False(result.hasEnoughInfo);
        Assert.Single(result.missingInfo);
        Assert.Contains(result.missingInfo, m => m.Contains("reproduction step or context clue"));
        // No expected-behavior hint, no context hint, and no screenshot -> all three suggestions.
        Assert.Equal(3, result.suggestions.Count);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ValidateAsync_AcceptsReportWithReproductionAndContext()
    {
        BugReportQualityResult result = await BugReportQualityService.ValidateAsync(new BugReportQualityRequest
        {
            title = "Fireball deals no damage",
            description = "When I cast Fireball on a mob in Camelot Hills it should deal damage but nothing happens.",
            screenshotCount = 1
        });

        Assert.True(result.hasEnoughInfo);
        Assert.Empty(result.missingInfo);
        Assert.Contains("enough information", result.feedback);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ValidateAsync_ContextClueAloneSatisfiesTheGate()
    {
        // No reproduction hint, but the "npc" context clue alone should clear the missing-info gate.
        BugReportQualityResult result = await BugReportQualityService.ValidateAsync(new BugReportQualityRequest
        {
            title = "Merchant will not trade",
            description = "The merchant npc in town refuses to sell me anything at all today, very odd.",
            screenshotCount = 2
        });

        Assert.True(result.hasEnoughInfo);
        Assert.Empty(result.missingInfo);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ValidateAsync_CapsSuggestionsForAcceptedReports()
    {
        // Accepted (repro present) but missing context, expected behavior, and a screenshot:
        // three suggestions are generated, and accepted reports trim the list to at most two.
        BugReportQualityResult result = await BugReportQualityService.ValidateAsync(new BugReportQualityRequest
        {
            title = "Login button freezes the game",
            description = "When I press the login button twice quickly the whole thing freezes up.",
            screenshotCount = 0
        });

        Assert.True(result.hasEnoughInfo);
        Assert.True(result.suggestions.Count <= 2);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public async Task ValidateAsync_SuggestsScreenshotWhenNoneAttached()
    {
        BugReportQualityResult result = await BugReportQualityService.ValidateAsync(new BugReportQualityRequest
        {
            title = "Quest turn-in gives no reward",
            description = "When I hand in the quest to the npc I should get a reward but the item never arrives.",
            screenshotCount = 0
        });

        Assert.True(result.hasEnoughInfo);
        Assert.Contains(result.suggestions, s => s.Contains("screenshot"));
    }
}
