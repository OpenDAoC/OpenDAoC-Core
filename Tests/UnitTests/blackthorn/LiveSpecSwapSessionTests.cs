using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class LiveSpecSwapSessionTests
{
    [Fact]
    public void PreparationAndAbortNeverActivateTheBuild()
    {
        var session = new LiveSpecSwapSession(1, 2, DateTime.UtcNow);
        int activations = 0;
        Assert.Equal("prepared", session.Status);
        session.Abort("Save failed");
        Assert.Equal("aborted", session.Commit(DateTime.UtcNow, 1, () => { activations++; return null; }));
        Assert.Equal(0, activations);
    }

    [Fact]
    public void LostAcknowledgementsDoNotRepeatActivation()
    {
        var now = DateTime.UtcNow;
        var session = new LiveSpecSwapSession(2, 1, now);
        int activations = 0;
        string Activate() { activations++; return null; }
        Assert.Equal("committed", session.Commit(now, 2, Activate));
        Assert.Equal("committed", session.Commit(now.AddMinutes(1), 1, Activate));
        Assert.Equal("committed", session.Abort("late failure"));
        session.Complete();
        session.Complete();
        Assert.Equal("complete", session.Commit(now, 1, Activate));
        Assert.Equal(1, activations);
    }

    [Theory]
    [InlineData(31, 1)]
    [InlineData(0, 3)]
    public void ExpiredOrChangedCharacterRejectsPreparedSwap(int seconds, int current)
    {
        var now = DateTime.UtcNow;
        var session = new LiveSpecSwapSession(1, 2, now);
        Assert.Equal("aborted", session.Commit(now.AddSeconds(seconds), current,
            () => throw new Exception("Must not activate")));
    }

    [Fact]
    public void RevalidationFailureLeavesSwapAborted()
    {
        var session = new LiveSpecSwapSession(1, 2, DateTime.UtcNow);
        Assert.Equal("aborted", session.Commit(DateTime.UtcNow, 1, () => "You entered combat"));
        Assert.Equal("You entered combat", session.Error);
        session.Complete();
        Assert.Equal("aborted", session.Status);
    }
}
