using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class I50ActivationPolicyTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1, 2026, 8, 24, false)]
    [InlineData(2, 2026, 8, 24, true)]
    [InlineData(49, 2026, 8, 24, true)]
    [InlineData(49, 2026, 8, 25, false)]
    [InlineData(49, 2026, 8, 26, false)]
    [InlineData(50, 2026, 8, 24, false)]
    public void ShouldShowI50RewardWarning_UsesLevelAndCreationDate(
        int level,
        int year,
        int month,
        int day,
        bool expected)
    {
        bool actual = CharacterModeRules.ShouldShowI50RewardWarning(level, new DateTime(year, month, day));

        Assert.Equal(expected, actual);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(false, false, 40)]
    [InlineData(false, true, 50)]
    [InlineData(true, false, 60)]
    [InlineData(true, true, 60)]
    public void GetI50RealmLevel_UsesHighestAccountEntitlement(
        bool isRaceWinner,
        bool isTrailblazer,
        int expected)
    {
        Assert.Equal(expected, CharacterModeRules.GetI50RealmLevel(isRaceWinner, isTrailblazer));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 100, 100)]
    [InlineData(25, 100, 75)]
    [InlineData(100, 100, 0)]
    [InlineData(125, 100, 0)]
    public void GetI50RealmPointGrant_OnlyReturnsMissingRealmPoints(
        long currentRealmPoints,
        long targetRealmPoints,
        long expected)
    {
        Assert.Equal(expected, CharacterModeRules.GetI50RealmPointGrant(currentRealmPoints, targetRealmPoints));
    }
}
