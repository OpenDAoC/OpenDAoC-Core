using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class I50ActivationPolicyTests
{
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
