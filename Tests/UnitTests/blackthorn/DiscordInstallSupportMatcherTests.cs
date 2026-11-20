namespace Blackthorn.UnitTests;

public sealed class DiscordInstallSupportMatcherTests
{
    [Theory]
    [InlineData("I have an install problem")]
    [InlineData("The launcher gives an error when I start the game")]
    [InlineData("Das Spiel startet nicht")]
    [InlineData("I get a black screen on startup")]
    [InlineData("I forgot my password")]
    [InlineData("I cannot log in to my account")]
    [InlineData("I did not receive the verification code")]
    public void InstallOrStartupProblemsAreMatched(string message)
    {
        Assert.True(DOL.GS.DiscordNotificationBotService.IsInstallSupportRequest(message));
    }

    [Theory]
    [InlineData("Installation completed successfully")]
    [InlineData("The game starts now, thanks!")]
    [InlineData("What is the best class for RvR?")]
    [InlineData("I found an error in the quest text")]
    public void UnrelatedMessagesAreIgnored(string message)
    {
        Assert.False(DOL.GS.DiscordNotificationBotService.IsInstallSupportRequest(message));
    }
}
