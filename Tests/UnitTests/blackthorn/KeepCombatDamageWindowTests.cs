using DOL.GS.Keeps;
using System.Collections.Concurrent;

namespace Blackthorn.UnitTests;

public sealed class KeepCombatDamageWindowTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void AddDamage_DoesNotMeetThresholdUntilAccumulatedDamageReachesPercent()
    {
        var window = new KeepCombatDamageWindow();
        var target = new object();

        Assert.False(window.AddDamage(target, targetMaxHealth: 10000, damageAmount: 100, currentTick: 0, thresholdPercent: 2, windowMinutes: 2));
        Assert.True(window.AddDamage(target, targetMaxHealth: 10000, damageAmount: 100, currentTick: 60_000, thresholdPercent: 2, windowMinutes: 2));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AddDamage_DropsDamageOutsideRollingWindow()
    {
        var window = new KeepCombatDamageWindow();
        var target = new object();

        Assert.False(window.AddDamage(target, targetMaxHealth: 10000, damageAmount: 100, currentTick: 0, thresholdPercent: 2, windowMinutes: 2));
        Assert.False(window.AddDamage(target, targetMaxHealth: 10000, damageAmount: 99, currentTick: 121_000, thresholdPercent: 2, windowMinutes: 2));
        Assert.True(window.AddDamage(target, targetMaxHealth: 10000, damageAmount: 101, currentTick: 122_000, thresholdPercent: 2, windowMinutes: 2));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AddDamage_TracksTargetsIndependently()
    {
        var window = new KeepCombatDamageWindow();
        var firstTarget = new object();
        var secondTarget = new object();

        Assert.False(window.AddDamage(firstTarget, targetMaxHealth: 10000, damageAmount: 150, currentTick: 0, thresholdPercent: 2, windowMinutes: 2));
        Assert.False(window.AddDamage(secondTarget, targetMaxHealth: 10000, damageAmount: 50, currentTick: 0, thresholdPercent: 2, windowMinutes: 2));
        Assert.True(window.AddDamage(firstTarget, targetMaxHealth: 10000, damageAmount: 50, currentTick: 1_000, thresholdPercent: 2, windowMinutes: 2));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 2)]
    [InlineData(2, 0)]
    public void AddDamage_NonPositiveConfigurationUsesLegacyPerHitRefresh(int thresholdPercent, int windowMinutes)
    {
        var window = new KeepCombatDamageWindow();

        Assert.True(window.AddDamage(new object(), targetMaxHealth: 10000, damageAmount: 1, currentTick: 0, thresholdPercent, windowMinutes));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AddDamage_AllowsConcurrentAttacksAndClears()
    {
        var window = new KeepCombatDamageWindow();
        var target = new object();
        var exceptions = new ConcurrentQueue<Exception>();

        Parallel.For(0, 100_000, iteration =>
        {
            try
            {
                if (iteration % 1_000 == 0)
                    window.Clear();
                else
                    window.AddDamage(target, targetMaxHealth: 100_000, damageAmount: 1, currentTick: iteration, thresholdPercent: 2, windowMinutes: 2);
            }
            catch (Exception exception)
            {
                exceptions.Enqueue(exception);
            }
        });

        Assert.Empty(exceptions);
    }
}
