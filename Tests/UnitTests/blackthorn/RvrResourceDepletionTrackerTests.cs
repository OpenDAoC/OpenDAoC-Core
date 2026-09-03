using DOL.GS.Services;

namespace Blackthorn.UnitTests;

public sealed class RvrResourceDepletionTrackerTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void RecordsOnlyOnceWhileResourceOscillatesBelowRecoveryThreshold()
    {
        bool episodeActive = false;

        Assert.True(RvrResourceDepletionTracker.ShouldRecord(ref episodeActive, 9, 100, true));
        Assert.False(RvrResourceDepletionTracker.ShouldRecord(ref episodeActive, 15, 100, true));
        Assert.False(RvrResourceDepletionTracker.ShouldRecord(ref episodeActive, 9, 100, true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RecordsAgainAfterResourceRecoversToTwentyFivePercent()
    {
        bool episodeActive = false;

        Assert.True(RvrResourceDepletionTracker.ShouldRecord(ref episodeActive, 9, 100, true));
        Assert.False(RvrResourceDepletionTracker.ShouldRecord(ref episodeActive, 25, 100, true));
        Assert.True(RvrResourceDepletionTracker.ShouldRecord(ref episodeActive, 9, 100, true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void DoesNotRecordAtTenPercentOrOutsideRvr()
    {
        bool episodeActive = false;

        Assert.False(RvrResourceDepletionTracker.ShouldRecord(ref episodeActive, 10, 100, true));
        Assert.False(RvrResourceDepletionTracker.ShouldRecord(ref episodeActive, 1, 100, false));
    }
}
