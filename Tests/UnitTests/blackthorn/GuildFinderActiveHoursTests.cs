using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class GuildFinderActiveHoursTests
{
    [Fact]
    public void StoredHoursAreDistinctSortedAndInRange()
    {
        Assert.Equal("1,18,19,23", GuildFinderApi.NormalizeActiveHours(new[] { 23, 18, 19, 18, 1, -1, 24, 99 }));
        Assert.Equal(string.Empty, GuildFinderApi.NormalizeActiveHours(null));
    }

    [Fact]
    public void HoursRoundTripThroughTheStoredForm()
    {
        string stored = GuildFinderApi.NormalizeActiveHours(new[] { 22, 23, 0, 1 });

        Assert.Equal(new[] { 0, 1, 22, 23 }, GuildFinderApi.ParseActiveHours(stored));
    }

    [Fact]
    public void BadStoredHoursAreIgnoredAndMissingMeansEmpty()
    {
        Assert.Equal(new[] { 5, 7 }, GuildFinderApi.ParseActiveHours("7, x, 5,,30"));
        Assert.Empty(GuildFinderApi.ParseActiveHours(null));
        Assert.Empty(GuildFinderApi.ParseActiveHours(string.Empty));
    }

    [Fact]
    public void DaysKeepOnlyKnownNamesInDisplayOrder()
    {
        string stored = GuildFinderApi.NormalizeActiveDays(new[] { "weekends", "Funday", " Weekdays ", null });

        Assert.Equal("Weekdays,Weekends", stored);
        Assert.Equal(new[] { "Weekdays", "Weekends" }, GuildFinderApi.ParseActiveDays(stored));
        Assert.Empty(GuildFinderApi.ParseActiveDays(null));
    }
}
