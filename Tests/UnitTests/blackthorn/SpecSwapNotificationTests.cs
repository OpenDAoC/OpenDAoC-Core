using System.Text.Json;
using DOL.GS.API.Realtime;

namespace Blackthorn.UnitTests;

public sealed class SpecSwapNotificationTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void RepeatedTransitionsHaveDistinctIdsButRedeliveryKeepsTheOriginalId()
    {
        var first = new SpecSwapUpdateMessage
        {
            CharacterName = "Hero", PreviousSpecSwapId = 1, NewSpecSwapId = 2
        };
        var later = new SpecSwapUpdateMessage
        {
            CharacterName = "Hero", PreviousSpecSwapId = 1, NewSpecSwapId = 2
        };

        Assert.False(string.IsNullOrWhiteSpace(first.SwapId));
        Assert.NotEqual(first.SwapId, later.SwapId);
        var redelivered = JsonSerializer.Deserialize<SpecSwapUpdateMessage>(JsonSerializer.Serialize(first));
        Assert.Equal(first.SwapId, redelivered!.SwapId);
        Assert.Equal(first.PreviousSpecSwapId, redelivered.PreviousSpecSwapId);
        Assert.Equal(first.NewSpecSwapId, redelivered.NewSpecSwapId);
    }
}
