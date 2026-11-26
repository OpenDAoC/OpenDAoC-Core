using DOL.GS.Mentorship;
using Xunit;

namespace Blackthorn.UnitTests;

public sealed class MentorshipPolicyTests
{
    private static readonly MentorshipSettings S = new();

    [Theory]
    [InlineData(9, 0)]
    [InlineData(10, 250)]
    [InlineData(25, 625)]
    [InlineData(40, 1000)]
    [InlineData(49, 1000)]
    public void GapRate_RunsFrom250AtMinimumTo1PlatAtFullGap(int gap, double expected)
    {
        Assert.Equal(expected, MentorshipPolicy.GapRate(gap, S), 3);
    }

    [Fact]
    public void FullRate_MaxGapRankAndStanding_Is2Plat()
    {
        Assert.Equal(2000, MentorshipPolicy.FullRate(40, realmRank: 11, standingRank: 8, S), 3);
        Assert.Equal(2000, MentorshipPolicy.FullRate(40, realmRank: 13, standingRank: 8, S), 3);
    }

    [Fact]
    public void FullRate_SmallGap_RankAndStandingAddLittle()
    {
        // Maxed realm rank and standing at the minimum gap only double 250g.
        Assert.Equal(500, MentorshipPolicy.FullRate(10, 11, 8, S), 3);
        // Zyfrig's example: 31 held at 20, RR2, standing 2.
        Assert.InRange(MentorshipPolicy.FullRate(11, 2, 2, S), 305, 315);
    }

    [Theory]
    [InlineData(0, 1)]   // RR1L0
    [InlineData(9, 1)]   // RR1L9
    [InlineData(10, 2)]  // RR2L0
    [InlineData(19, 2)]
    [InlineData(43, 5)]  // RR5L3
    [InlineData(100, 11)]
    public void RealmRank_FromRealmLevel(int realmLevel, int rank)
    {
        Assert.Equal(rank, MentorshipPolicy.RealmRank(realmLevel));
    }

    [Fact]
    public void GroupFactor_PayPerMentorFallsWhileGroupTotalRises()
    {
        double previousEach = double.MaxValue, previousTotal = 0;
        for (int n = 1; n <= 7; n++)
        {
            double each = MentorshipPolicy.GroupFactor(n, S);
            double total = each * n;
            Assert.True(each < previousEach, $"each mentor's share should fall at {n}");
            Assert.True(total > previousTotal, $"group total should rise at {n}");
            previousEach = each;
            previousTotal = total;
        }

        Assert.Equal(1, MentorshipPolicy.GroupFactor(1, S), 6);
        Assert.Equal(0.5, MentorshipPolicy.GroupFactor(4, S), 6);
    }

    [Fact]
    public void GroupFactor_ExponentOne_SplitsOneMentorsPay()
    {
        MentorshipSettings split = new() { GroupExponent = 1 };
        Assert.Equal(1.0 / 7, MentorshipPolicy.GroupFactor(7, split), 6);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(599, 1)]
    [InlineData(600, 0.5)]
    [InlineData(1199, 0.5)]
    [InlineData(1200, 0)]
    public void PairFactor_TapersThenStops(int minutes, double factor)
    {
        Assert.Equal(factor, MentorshipPolicy.PairFactor(minutes, S), 6);
    }

    [Fact]
    public void DailyCap_OffWhenZero()
    {
        Assert.True(MentorshipPolicy.DailyCapReached(240, S));
        Assert.False(MentorshipPolicy.DailyCapReached(239, S));
        Assert.False(MentorshipPolicy.DailyCapReached(10_000, new MentorshipSettings { DailyCapMinutes = 0 }));
    }

    [Theory]
    [InlineData(20, 50, 20, true)]
    [InlineData(22, 50, 20, true)]
    [InlineData(23, 50, 20, false)]  // mentor not scaled to this mentee
    [InlineData(10, 50, 40, false)]  // mentor only dropped to 40 next to a level 10
    [InlineData(50, 50, 49, false)]  // mentee is not lower level
    public void MenteeLevelFits_MentorScaledToMentee(int mentee, int mentorReal, int mentorDown, bool fits)
    {
        Assert.Equal(fits, MentorshipPolicy.MenteeLevelFits(mentee, mentorReal, mentorDown, S));
    }

    [Fact]
    public void Engagement_LastsTheActivityGrace()
    {
        long now = 10_000_000;
        Assert.True(MentorshipPolicy.IsEngaged(now, now - 7 * 60_000, S));
        Assert.False(MentorshipPolicy.IsEngaged(now, now - 8 * 60_000, S));
        Assert.False(MentorshipPolicy.IsEngaged(now, 0, S));
    }

    [Fact]
    public void Away_AfterIdleGrace()
    {
        long now = 10_000_000;
        Assert.False(MentorshipPolicy.IsAway(now, now - 4 * 60_000, S));
        Assert.True(MentorshipPolicy.IsAway(now, now - 5 * 60_000, S));
    }

    [Fact]
    public void Travel_NeedsBothCreditsAndStopsAtTheCap()
    {
        long now = 100_000_000;
        long credit = now + 60_000;
        long recent = now - 10 * 60_000;
        long stale = now - 16 * 60_000;

        Assert.True(MentorshipPolicy.TravelCounts(now, credit, credit, recent, recent, S));
        Assert.False(MentorshipPolicy.TravelCounts(now, credit, now - 1, recent, recent, S));
        Assert.False(MentorshipPolicy.TravelCounts(now, credit, credit, stale, recent, S));
        Assert.False(MentorshipPolicy.TravelCounts(now, credit, credit, 0, recent, S));
    }

    [Fact]
    public void CopperPerMinute_2PlatPerHour()
    {
        // 2000 gold an hour is 33.33 gold, 333,333 copper, a minute.
        Assert.Equal(2000 * 10_000 / 60.0, MentorshipPolicy.CopperPerMinute(2000), 6);
    }
}
