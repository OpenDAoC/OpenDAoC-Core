using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class DownLevelActivationPolicyTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void GetCombatLockoutMilliseconds_InitialActivation_RequiresTwoMinutesOutOfCombat()
    {
        int lockout = DownLevelActivationPolicy.GetCombatLockoutMilliseconds(hasActiveDownlevel: false);

        Assert.Equal(2 * 60 * 1000, lockout);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GetCombatLockoutMilliseconds_ActiveDownlevelAdjustment_RequiresThirtySecondsOutOfCombat()
    {
        int lockout = DownLevelActivationPolicy.GetCombatLockoutMilliseconds(hasActiveDownlevel: true);

        Assert.Equal(30 * 1000, lockout);
    }
}
