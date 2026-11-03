using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public sealed class AutoBotObjectiveTests
{
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 1, false)]
    [InlineData(1, 1, true)]
    [InlineData(8, 10, false)]
    [InlineData(9, 10, true)]
    [InlineData(10, 11, true)]
    [InlineData(9, 11, false)]
    [InlineData(17, 20, false)]
    [InlineData(18, 20, true)]
    public void RaidRequiresAtLeastNinetyPercentOfBots(int arrived, int participants, bool ready)
        => Assert.Equal(ready, AutoBotObjective.HasQuorum(arrived, participants));
}
