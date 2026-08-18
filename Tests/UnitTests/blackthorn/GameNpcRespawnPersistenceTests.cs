using DOL.GS;

namespace Blackthorn.UnitTests;

/// <summary>
/// Covers <see cref="GameNPC.GetRemainingRespawnMs"/>, the pure clock arithmetic behind
/// reboot-persistent respawn timers. A notable NPC killed shortly before a shutdown must stay
/// out of the world for whatever is left of its respawn interval once the server comes back,
/// and that remainder must keep shrinking across any number of reboots because it is always
/// recomputed from the original (never rewritten) death timestamp.
/// </summary>
public sealed class GameNpcRespawnPersistenceTests
{
    private const long DeathSeconds = 1_700_000_000;
    private const long DeathMs = DeathSeconds * 1000;
    private const int IntervalMs = 600_000;

    [Fact]
    [Trait("Category", "Unit")]
    public void GetRemainingRespawnMs_ReturnsZeroWhenNoDeathRecorded()
    {
        Assert.Equal(0, GameNPC.GetRemainingRespawnMs(0, IntervalMs, DeathMs));
        Assert.Equal(0, GameNPC.GetRemainingRespawnMs(-1, IntervalMs, DeathMs));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetRemainingRespawnMs_ReturnsZeroWhenNoRespawnInterval()
    {
        Assert.Equal(0, GameNPC.GetRemainingRespawnMs(DeathSeconds, 0, DeathMs));
        Assert.Equal(0, GameNPC.GetRemainingRespawnMs(DeathSeconds, -1, DeathMs));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetRemainingRespawnMs_ReturnsZeroWhenIntervalFullyElapsed()
    {
        Assert.Equal(0, GameNPC.GetRemainingRespawnMs(DeathSeconds, IntervalMs, DeathMs + IntervalMs));
        Assert.Equal(0, GameNPC.GetRemainingRespawnMs(DeathSeconds, IntervalMs, DeathMs + IntervalMs + 60_000));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetRemainingRespawnMs_ReturnsRemainderWhenPartiallyElapsed()
    {
        Assert.Equal(IntervalMs - 60_000, GameNPC.GetRemainingRespawnMs(DeathSeconds, IntervalMs, DeathMs + 60_000));
        Assert.Equal(1000, GameNPC.GetRemainingRespawnMs(DeathSeconds, IntervalMs, DeathMs + IntervalMs - 1000));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetRemainingRespawnMs_ClampsBogusFutureTimestampToInterval()
    {
        Assert.Equal(IntervalMs, GameNPC.GetRemainingRespawnMs(DeathSeconds, IntervalMs, DeathMs));
        Assert.Equal(IntervalMs, GameNPC.GetRemainingRespawnMs(DeathSeconds, IntervalMs, DeathMs - 86_400_000));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetRemainingRespawnMs_ShrinksAcrossSuccessiveReboots()
    {
        long firstBoot = GameNPC.GetRemainingRespawnMs(DeathSeconds, IntervalMs, DeathMs + 60_000);
        long secondBoot = GameNPC.GetRemainingRespawnMs(DeathSeconds, IntervalMs, DeathMs + 300_000);
        long thirdBoot = GameNPC.GetRemainingRespawnMs(DeathSeconds, IntervalMs, DeathMs + IntervalMs + 1000);

        Assert.True(firstBoot > secondBoot);
        Assert.True(secondBoot > thirdBoot);
        Assert.Equal(IntervalMs - 300_000, secondBoot);
        Assert.Equal(0, thirdBoot);
    }
}
