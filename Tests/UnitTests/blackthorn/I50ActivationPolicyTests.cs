using DOL.Database;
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

    [Fact]
    [Trait("Category", "Unit")]
    public void Trailblazer_With300kRealmPoints_AddsFullRR6Reward()
    {
        const long existingRealmPoints = 300_000;
        long rr6Reward = CharacterModeRules.GetI50RealmPointReward(false, true);

        Assert.Equal(1_310_625, existingRealmPoints + rr6Reward);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RaceWinner_With600kRealmPoints_AddsFullRR7Reward()
    {
        const long existingRealmPoints = 600_000;
        long rr7Reward = CharacterModeRules.GetI50RealmPointReward(true, false);

        Assert.Equal(2_355_250, existingRealmPoints + rr7Reward);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExistingRealmPointsAtOrAboveReward_StillAddsFullReward()
    {
        long rr6Reward = CharacterModeRules.GetI50RealmPointReward(false, true);
        long existingRealmPoints = rr6Reward + 100_000;

        Assert.Equal(2_121_250, existingRealmPoints + rr6Reward);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("Trailblazer", true)]
    [InlineData("trailblazer", true)]
    [InlineData("TRAILBLAZER", true)]
    [InlineData("race_winner", false)]
    public void HasAccountCustomParam_MatchesEntitlementCaseInsensitively(string keyName, bool expected)
    {
        DbAccountXCustomParam[] customParams = [new("account", keyName, "1")];

        bool actual = CharacterModeRules.HasAccountCustomParam(
            customParams,
            CharacterModeRules.I50TrailblazerParamKey);

        Assert.Equal(expected, actual);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HasAccountCustomParam_HandlesMissingParameters()
    {
        Assert.False(CharacterModeRules.HasAccountCustomParam(null, CharacterModeRules.I50TrailblazerParamKey));
        Assert.False(CharacterModeRules.HasAccountCustomParam([], CharacterModeRules.I50TrailblazerParamKey));
    }
}
