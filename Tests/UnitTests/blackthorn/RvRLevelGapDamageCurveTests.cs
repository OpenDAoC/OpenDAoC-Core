using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RvRLevelGapDamageCurveTests
{
    private static readonly RvRLevelGapDamageCurve Curve = new(
        MinimumLevel: 36,
        MaximumLevel: 50,
        MaximumPhysicalOutgoingMultiplier: 1.98,
        MinimumPhysicalIncomingMultiplier: 0.43,
        MaximumMagicOutgoingMultiplier: 1.98,
        MinimumMagicIncomingMultiplier: 0.43,
        UnscaledLevelGap: 1,
        Exponent: 0.75);

    [Theory]
    [InlineData(50, 50, 1.0, 1.0)]
    [InlineData(36, 36, 1.0, 1.0)]
    [InlineData(36, 50, 1.98, 1.98)]
    [InlineData(50, 36, 0.43, 0.43)]
    [InlineData(40, 50, 1.7437901856830007, 1.7437901856830007)]
    [InlineData(50, 40, 0.5673873409802955, 0.5673873409802955)]
    [InlineData(45, 50, 1.4048680956918458, 1.4048680956918458)]
    [InlineData(50, 49, 1.0, 1.0)]
    public void Calculate_UsesLevelGapCurve(
        byte attackerLevel,
        byte targetLevel,
        double expectedPhysical,
        double expectedMagic)
    {
        RvRLevelGapDamageMultipliers result = Curve.Calculate(attackerLevel, targetLevel);

        Assert.Equal(expectedPhysical, result.Physical, precision: 10);
        Assert.Equal(expectedMagic, result.Magic, precision: 10);
    }

    [Theory]
    [InlineData(35, 50)]
    [InlineData(50, 35)]
    [InlineData(36, 51)]
    public void Calculate_LeavesOutOfBandLevelsUnchanged(byte attackerLevel, byte targetLevel)
    {
        Assert.Equal(RvRLevelGapDamageMultipliers.Unchanged, Curve.Calculate(attackerLevel, targetLevel));
    }

    [Fact]
    public void Calculate_CanTunePhysicalAndMagicIndependently()
    {
        var curve = new RvRLevelGapDamageCurve(36, 50, 1.8, 0.5, 1.4, 0.8, 0, 1.0);

        RvRLevelGapDamageMultipliers lowerAttacker = curve.Calculate(36, 50);
        RvRLevelGapDamageMultipliers higherAttacker = curve.Calculate(50, 36);

        Assert.Equal(1.8, lowerAttacker.Physical);
        Assert.Equal(1.4, lowerAttacker.Magic);
        Assert.Equal(0.5, higherAttacker.Physical);
        Assert.Equal(0.8, higherAttacker.Magic);
    }
}
