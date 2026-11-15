using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class KeepReforgeStatOptionsTests
{
    private static KeepReforgeValidationResult Validate(eProperty property, params KeepReforgeStatLine[] requested) =>
        KeepReforgeService.ValidateStats(
            (int)eObjectType.Axe, false, 60, 50,
            new[] {
                new KeepReforgeStatLine { property = (int)eProperty.Strength, value = 30 },
                new KeepReforgeStatLine { property = (int)property, value = 2 },
            }, requested);

    [Theory]
    [InlineData(eProperty.AllSkills)]
    [InlineData(eProperty.AllMagicSkills)]
    [InlineData(eProperty.AllMeleeWeaponSkills)]
    [InlineData(eProperty.AllArcherySkills)]
    public void RestrictedSkillBonuses_CanBeKeptReducedOrRemovedButNotRaised(eProperty property)
    {
        // Generic AllSkills also has the existing per-line cap of 1.
        int cap = property == eProperty.AllSkills ? 1 : 2;
        for (int value = 0; value <= cap; value++)
        {
            var result = Validate(property,
                new KeepReforgeStatLine { property = (int)eProperty.Strength, value = 30 },
                new KeepReforgeStatLine { property = (int)property, value = value });
            Assert.True(result.success, result.error);
        }
        var raised = Validate(property, new KeepReforgeStatLine { property = (int)property, value = 3 });
        Assert.False(raised.success);
        Assert.Contains("original value", raised.error);
        var duplicate = Validate(property,
            new KeepReforgeStatLine { property = (int)property, value = 2 },
            new KeepReforgeStatLine { property = (int)property, value = 1 });
        Assert.False(duplicate.success);
        Assert.Contains("original value", duplicate.error);
    }

    [Theory]
    [InlineData(eProperty.AllSkills)]
    [InlineData(eProperty.AllMagicSkills)]
    [InlineData(eProperty.AllMeleeWeaponSkills)]
    [InlineData(eProperty.AllArcherySkills)]
    public void RestrictedSkillBonuses_CannotBeNewlyAdded(eProperty property)
    {
        var result = KeepReforgeService.ValidateStats((int)eObjectType.Axe, false, 60, 50,
            new[] { new KeepReforgeStatLine { property = (int)eProperty.Strength, value = 30 } },
            new[] { new KeepReforgeStatLine { property = (int)property, value = 1 } });
        Assert.False(result.success);
        Assert.Contains("original item", result.error);
    }

    [Fact]
    public void AllDualWieldingSkills_RetainsItsSeparateRules()
    {
        var result = Validate(eProperty.Strength,
            new KeepReforgeStatLine { property = (int)eProperty.AllDualWieldingSkills, value = 3 });
        Assert.True(result.success, result.error);
    }
}
