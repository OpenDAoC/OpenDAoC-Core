using DOL.GS.SalvageCalc;

namespace Blackthorn.UnitTests;

public sealed class SalvageCalculatorTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void FindHighestAffordableTier_PrefersOriginalTierWhenOneItemFits()
    {
        int affordableTier = SalvageCalculator.FindHighestAffordableTier(
            startingTier: 9,
            cap: 35700,
            tierUnitPrices: SalvageCalculator.MetalBarCost);

        Assert.Equal(9, affordableTier);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FindHighestAffordableTier_DowngradesOnlyWhenCurrentTierCannotFitSingleItem()
    {
        int affordableTier = SalvageCalculator.FindHighestAffordableTier(
            startingTier: 2,
            cap: 500,
            tierUnitPrices: SalvageCalculator.MetalBarCost);

        Assert.Equal(1, affordableTier);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ClampYieldCountToValueCap_ReducesCountAtChosenTier()
    {
        int clamped = SalvageCalculator.ClampYieldCountToValueCap(5, SalvageCalculator.MetalBarCost[9], 35700);

        Assert.Equal(3, clamped);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void SkillPenaltyStyleFlooring_ShouldPreserveOneWhenFractionalResultIsPositive()
    {
        float penalizedAmount = 1 * (1 - 1.86f * 0.3f);
        int floored = (int)Math.Floor(penalizedAmount);
        int preserved = penalizedAmount > 0 ? Math.Max(floored, 1) : Math.Max(floored, 0);

        Assert.Equal(1, preserved);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(12, 58, 504, 8)]
    [InlineData(12, 58, 696, 12)]
    [InlineData(12, 58, 0, 12)]
    public void ClampYieldCountToValueCap_UsesSingleCap(int desiredCount, long materialUnitPrice, long cap, long expected)
    {
        int clamped = SalvageCalculator.ClampYieldCountToValueCap(desiredCount, materialUnitPrice, cap);

        Assert.Equal(expected, clamped);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ClampYieldCountToValueCap_UsesMostRestrictiveCapAcrossInputs()
    {
        int clamped = SalvageCalculator.ClampYieldCountToValueCap(12, 58, 1000, 504, 800);

        Assert.Equal(8, clamped);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 58, 504, 0)]
    [InlineData(12, 0, 504, 12)]
    [InlineData(12, 58, -1, 12)]
    public void ClampYieldCountToValueCap_LeavesNonActionableInputsAlone(int desiredCount, long materialUnitPrice, long cap, int expected)
    {
        int clamped = SalvageCalculator.ClampYieldCountToValueCap(desiredCount, materialUnitPrice, cap);

        Assert.Equal(expected, clamped);
    }
}
