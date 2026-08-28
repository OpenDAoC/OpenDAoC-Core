using DOL.GS.Commands;

namespace Blackthorn.UnitTests;

public sealed class MockI50CommandTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("trailblazer", testcommandhandler.I50RewardMockMode.Trailblazer)]
    [InlineData("TRAILBLAZER", testcommandhandler.I50RewardMockMode.Trailblazer)]
    [InlineData("racewinner", testcommandhandler.I50RewardMockMode.RaceWinner)]
    [InlineData("RACEWINNER", testcommandhandler.I50RewardMockMode.RaceWinner)]
    [InlineData("none", testcommandhandler.I50RewardMockMode.None)]
    public void TryParseMockI50Mode_RecognizesSupportedOptions(
        string option,
        testcommandhandler.I50RewardMockMode expected)
    {
        bool parsed = testcommandhandler.TryParseMockI50Mode(option, out testcommandhandler.I50RewardMockMode actual);

        Assert.True(parsed);
        Assert.Equal(expected, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TryParseMockI50Mode_RejectsUnknownOption()
    {
        bool parsed = testcommandhandler.TryParseMockI50Mode("winner", out _);

        Assert.False(parsed);
    }
}
