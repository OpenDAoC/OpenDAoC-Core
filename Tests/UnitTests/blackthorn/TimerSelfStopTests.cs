using DOL.GS;

namespace Blackthorn.UnitTests;

// /salvage <bag-bag> salvaged one item and stopped: Salvage.Proceed stopped its own timer, started the
// next item's timer and returned 1. Rescheduling the stopped timer re-added it (cancelling the pending
// removal), so it fired again, stopped the next item's timer and failed on the item already salvaged.
[Collection("Director performance")]
public sealed class TimerSelfStopTests
{
    // Draining the store needs the game loop's worker pool, so mark the timer as running in the store
    // by hand, the way the store does once it has processed the pending add.
    private static ECSGameTimer Running(ECSGameTimer timer)
    {
        timer.Start(60_000);
        Assert.True(timer.ServiceObjectId.TryConsumeAction(ServiceObjectId.PendingAction.Add));
        timer.ServiceObjectId.Value = 0;
        return timer;
    }

    private static void Forget(ECSGameTimer? timer) => timer?.ServiceObjectId.Unset();

    [Fact]
    public void TimerStoppedByItsOwnCallbackStaysStoppedWhateverItReturns()
    {
        ECSGameTimer? next = null;
        ECSGameTimer timer = Running(new ECSGameTimer(null!, t =>
        {
            t.Stop();
            next = new ECSGameTimer(null!, _ => 0);
            next.Start(60_000);
            return 1;
        }));

        try
        {
            timer.Tick();

            Assert.False(timer.IsAlive);
            Assert.Equal(ServiceObjectId.PendingAction.Remove, timer.ServiceObjectId.PeekAction());
            Assert.NotNull(next);
            Assert.True(next!.IsAlive);
        }
        finally
        {
            Forget(timer);
            Forget(next);
        }
    }

    [Fact]
    public void TimerReturningAnIntervalKeepsRunning()
    {
        ECSGameTimer timer = Running(new ECSGameTimer(null!, _ => 500));
        long before = timer.NextTick;

        try
        {
            timer.Tick();

            Assert.True(timer.IsAlive);
            Assert.NotEqual(ServiceObjectId.PendingAction.Remove, timer.ServiceObjectId.PeekAction());
            Assert.Equal(before + 500, timer.NextTick);
        }
        finally
        {
            Forget(timer);
        }
    }
}
