using System.Numerics;
using DOL.GS.Bots;

namespace Blackthorn.Bots.Tests;

public class BotTravelProgressTests
{
    [Fact]
    public void SidewaysAndBackwardTravelDoNotTriggerARecall()
    {
        var progress = new BotTravelProgress();
        for (int now = 0; now <= 120_000; now += 500)
            Assert.False(progress.Observe(new Vector3(0, now / 10, 0), now));
    }

    [Fact]
    public void OnlyAFullMinuteOfContinuouslyStationaryTravelTriggersRecovery()
    {
        var progress = new BotTravelProgress();
        for (int now = 0; now < 60_000; now += 500)
            Assert.False(progress.Observe(new Vector3(now % 2, 0, 0), now));
        Assert.True(progress.Observe(Vector3.Zero, 60_000));
    }

    [Fact]
    public void CombatOrWaitingInterruptionsRestartTheStationaryTimer()
    {
        var progress = new BotTravelProgress();
        for (int now = 0; now <= 50_000; now += 500) Assert.False(progress.Observe(Vector3.Zero, now));
        for (int now = 80_000; now <= 130_000; now += 500) Assert.False(progress.Observe(Vector3.Zero, now));
        progress.Reset();
        Assert.False(progress.Observe(Vector3.Zero, 140_000));
    }
}
