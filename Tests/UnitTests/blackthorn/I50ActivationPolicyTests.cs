using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class I50ActivationPolicyTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void CanActivateI50_BlocksLevel50Characters()
    {
        bool actual = CharacterModeRules.CanActivateI50(50, false, out string reason);

        Assert.False(actual);
        Assert.Equal("Characters who are already level 50 cannot activate i50 mode.", reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanActivateI50_AllowsCharactersBelowLevel50()
    {
        bool actual = CharacterModeRules.CanActivateI50(49, false, out string reason);

        Assert.True(actual);
        Assert.Null(reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanActivateI50_StillBlocksRaceTo50Characters()
    {
        bool actual = CharacterModeRules.CanActivateI50(1, true, out string reason);

        Assert.False(actual);
        Assert.Equal("Race to 50 characters cannot activate i50 mode.", reason);
    }

    [Theory]
    [Trait("Category", "Unit")]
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
}
