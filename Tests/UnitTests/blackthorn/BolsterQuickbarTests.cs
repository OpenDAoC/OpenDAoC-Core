using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class BolsterQuickbarTests
{
    [Theory]
    [InlineData(10, 10, 35, 35)] // single-specced level 10 lists level 35 styles
    [InlineData(7, 10, 35, 24)]
    [InlineData(1, 20, 35, 1)]
    [InlineData(15, 20, 35, 26)]
    [InlineData(20, 30, 50, 33)]
    [InlineData(30, 35, 35, 30)] // at the bolster level nothing is projected
    [InlineData(0, 20, 35, 0)]
    public void ProjectsSpecLikeBolsteredSpecLevels(int spec, int level, int bolster, int expected)
    {
        Assert.Equal(expected, BolsterSkills.ProjectSpecLevel(spec, level, bolster));
    }

    [Theory]
    [InlineData(29, 21, 35, 18)] // Amethyst Slash: Slash 18 projects to 30
    [InlineData(30, 21, 35, 18)]
    [InlineData(31, 21, 35, 19)]
    [InlineData(5, 21, 35, 3)]
    [InlineData(1, 21, 35, 1)]
    [InlineData(35, 10, 35, 10)]
    [InlineData(20, 20, 35, 12)]
    [InlineData(20, 35, 35, 20)] // no bolster lift: unchanged
    public void TrainerRequirementIsTheLowestSpecThatProjectsToIt(int requirement, int level, int bolster, int expected)
    {
        int needed = BolsterSkills.GetRequirementForProjection(requirement, level, bolster);
        Assert.Equal(expected, needed);
        Assert.True(BolsterSkills.ProjectSpecLevel(needed, level, bolster) >= requirement);
        if (needed > 1)
            Assert.True(BolsterSkills.ProjectSpecLevel(needed - 1, level, bolster) < requirement);
    }

    [Theory]
    [InlineData(1, false, 0)]
    [InlineData(3, false, 0)]
    [InlineData(4, true, 35)]
    [InlineData(6, true, 35)]
    [InlineData(7, true, 50)]
    [InlineData(9, true, 50)]
    [InlineData(10, false, 0)]
    public void SlotsMapToTheirBolster(int slot, bool bolster, int level)
    {
        Assert.Equal(bolster, BolsterQuickbarService.IsBolsterSlot(slot));
        Assert.Equal(level, BolsterQuickbarService.GetBolsterLevelOfSlot(slot));
    }

    [Fact]
    public void QuickbarSessionChecksTheLoadedSlot()
    {
        var now = DateTime.UtcNow;
        var session = new LiveSpecSwapSession(1, 4, 1, 4, true, now);
        Assert.True(session.IsInFlight(now));
        Assert.Equal("aborted", session.Commit(now, 2, () => throw new Exception("Must not activate")));
        Assert.False(session.IsInFlight(now));
    }

    [Fact]
    public void SpecSessionKeepsSpecIdsApartFromSlots()
    {
        var now = DateTime.UtcNow;
        var session = new LiveSpecSwapSession(1, 2, 4, 5, false, now);
        Assert.Equal("committed", session.Commit(now, 1, () => null));
        Assert.Equal((4, 5), (session.PreviousSlot, session.TargetSlot));
        Assert.True(session.IsInFlight(now.AddSeconds(60)));
        Assert.False(session.IsInFlight(now.AddSeconds(120)));
    }
}
