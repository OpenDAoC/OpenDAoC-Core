using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public class BotCorpseDiggingTests
{
    [Theory]
    [InlineData(BotActivity.Hunting, true)]
    [InlineData(BotActivity.Resting, true)]
    [InlineData(BotActivity.Questing, true)]
    [InlineData(BotActivity.TravellingToSpot, true)]
    [InlineData(BotActivity.Wandering, true)]
    [InlineData(BotActivity.InTown, false)]
    [InlineData(BotActivity.InTrial, false)]
    [InlineData(BotActivity.Dead, false)]
    public void DigsInTheFieldButNotInTownOrTrials(BotActivity activity, bool digs)
    {
        Assert.Equal(digs, BotParty.ActivityAllowsDigging(activity));
        Assert.Equal(digs, BotParty.MayClaim(activity, false, false, true, 100, false));
    }

    [Fact]
    public void ClaimsOnlyANewSpeciesCloseByOneAtATime()
    {
        Assert.True(BotParty.MayClaim(BotActivity.Hunting, false, false, true, BotParty.DigClaimRadius, false));
        Assert.False(BotParty.MayClaim(BotActivity.Hunting, false, false, true, BotParty.DigClaimRadius + 1, false));
        Assert.False(BotParty.MayClaim(BotActivity.Hunting, false, false, true, 100, discovered: true));
        Assert.False(BotParty.MayClaim(BotActivity.Hunting, false, alreadyDigging: true, true, 100, false));
        Assert.False(BotParty.MayClaim(BotActivity.Hunting, paused: true, false, true, 100, false));
        Assert.False(BotParty.MayClaim(BotActivity.Hunting, false, false, alive: false, 100, false));
    }

    [Fact]
    public void KeepsGoingWhileTheBodyIsCloseAndTimeRemains()
    {
        Assert.Null(BotParty.WhyGiveUp(1_000, -1, true, true, true, 400, false, BotActivity.Hunting));
        // Still waiting for a fight to end, but within the time allowed.
        Assert.Null(BotParty.WhyGiveUp(BotParty.DigGiveUpMilliseconds, -1, true, true, true, 0, false, BotActivity.Resting));
    }

    [Fact]
    public void GivesUpRatherThanStallTheParty()
    {
        Assert.Equal("took too long", BotParty.WhyGiveUp(BotParty.DigGiveUpMilliseconds + 1, -1, true, true, true, 0, false, BotActivity.Hunting));
        Assert.Equal("leader moved on", BotParty.WhyGiveUp(1_000, -1, true, true, true, BotParty.DigLeashRadius + 1, false, BotActivity.Hunting));
        Assert.StartsWith("party moved on", BotParty.WhyGiveUp(1_000, -1, true, true, true, 0, false, BotActivity.InTown));
        Assert.Equal("body gone", BotParty.WhyGiveUp(1_000, -1, false, true, true, 0, false, BotActivity.Hunting));
        Assert.Equal("body gone", BotParty.WhyGiveUp(1_000, -1, true, true, sameRegion: false, 0, false, BotActivity.Hunting));
        Assert.Equal("died", BotParty.WhyGiveUp(1_000, -1, true, alive: false, true, 0, false, BotActivity.Hunting));
        Assert.Equal("party paused", BotParty.WhyGiveUp(1_000, -1, true, true, true, 0, paused: true, BotActivity.Hunting));
    }

    [Fact]
    public void AStartedDigIsSeenThroughUnlessItNeverFinishes()
    {
        // Once kneeling, the dig is finished even if the leader walks off or the body sinks for others.
        Assert.Null(BotParty.WhyGiveUp(20_000, 1_000, false, true, true, BotParty.DigLeashRadius * 2, false, BotActivity.InTown));
        Assert.Equal("dig never finished", BotParty.WhyGiveUp(20_000, BotParty.DigFinishMilliseconds + 1, true, true, true, 0, false, BotActivity.Hunting));
    }

    [Fact]
    public void DiscoveryRemarksNameTheSpecies()
    {
        for (int i = -1; i < 6; i++)
            Assert.Contains("forest bear", BotParty.DiscoveryRemark("forest bear", i));
    }
}
